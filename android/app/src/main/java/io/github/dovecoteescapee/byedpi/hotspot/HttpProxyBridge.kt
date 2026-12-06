package io.github.dovecoteescapee.byedpi.hotspot

import android.util.Log
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.Inet4Address
import java.net.Inet6Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.URI
import java.util.Locale
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Pure-Kotlin HTTP/HTTPS proxy + PAC parser helpers, unit-testable on JVM.
 */
object HttpProxyProtocol {
    data class ConnectTarget(val host: String, val port: Int)
    data class HttpRequestTarget(val host: String, val port: Int, val originPath: String)

    fun isForbiddenTargetHost(host: String): Boolean {
        val h = host.trim().lowercase(Locale.US).removePrefix("[").removeSuffix("]")
        if (h.isEmpty() || h == "localhost" || h.endsWith(".localhost")) return true
        if (h == "::1" || h == "0.0.0.0" || h == "::" || h.startsWith("127.") || h.startsWith("0.")) return true
        if (h.startsWith("::ffff:127.") || h.startsWith("::ffff:7f")) return true
        // Reject single-integer / octal / hex IPv4 shorthand encodings (e.g. 2130706433, 0177.0.0.1, 0x7f000001)
        if (h.all { it in '0'..'9' }) return true
        if (h.startsWith("0x") && h.substring(2).all { it in '0'..'9' || it in 'a'..'f' }) return true
        val dots = h.split('.')
        if (dots.size == 4 && dots.all { it.isNotEmpty() && (it.startsWith("0x") || it.all { c -> c in '0'..'9' }) }) {
            if (dots.any { it.startsWith("0x") || (it.length > 1 && it.startsWith("0")) }) return true
        }
        return false
    }

    fun parseConnectTarget(authority: String): ConnectTarget? {
        val trimmed = authority.trim()
        if (trimmed.isEmpty() || trimmed.any { it.code < 33 || it == '/' || it == '@' }) return null
        val host: String
        val portStr: String
        if (trimmed.startsWith("[")) {
            val close = trimmed.indexOf(']')
            if (close < 2 || close + 2 > trimmed.length || trimmed[close + 1] != ':') return null
            host = trimmed.substring(1, close)
            portStr = trimmed.substring(close + 2)
        } else {
            val colon = trimmed.lastIndexOf(':')
            if (colon <= 0 || colon != trimmed.indexOf(':')) return null
            host = trimmed.substring(0, colon)
            portStr = trimmed.substring(colon + 1)
        }
        val port = portStr.toIntOrNull() ?: return null
        if (port !in 1..65535 || isForbiddenTargetHost(host)) return null
        return ConnectTarget(host, port)
    }

    fun parseHttpAbsoluteUri(rawUri: String): HttpRequestTarget? {
        val uri = runCatching { URI(rawUri.trim()) }.getOrNull() ?: return null
        if (!uri.scheme.equals("http", ignoreCase = true)) return null
        val rawHost = uri.host ?: return null
        val host = rawHost.removePrefix("[").removeSuffix("]")
        if (isForbiddenTargetHost(host)) return null
        val port = if (uri.port > 0) uri.port else 80
        if (port !in 1..65535) return null
        val path = uri.rawPath.takeUnless { it.isNullOrEmpty() } ?: "/"
        val query = uri.rawQuery?.let { "?$it" } ?: ""
        return HttpRequestTarget(host, port, path + query)
    }

    fun isPacPath(target: String, listenHost: String, listenPort: Int): Boolean {
        val t = target.trim()
        if (t.equals("/proxy.pac", ignoreCase = true) || t.equals("/wpad.dat", ignoreCase = true)) return true
        val prefix = "http://$listenHost:$listenPort"
        if (t.startsWith(prefix, ignoreCase = true)) {
            val suffix = t.substring(prefix.length)
            return suffix.equals("/proxy.pac", ignoreCase = true) || suffix.equals("/wpad.dat", ignoreCase = true)
        }
        return false
    }

    fun buildPacScript(httpHost: String, httpPort: Int, socksHost: String, socksPort: Int): String =
        """function FindProxyForURL(url, host) {
  if (isPlainHostName(host) ||
      shExpMatch(host, "*.local") ||
      isInNet(host, "127.0.0.0", "255.0.0.0") ||
      isInNet(host, "10.0.0.0", "255.0.0.0") ||
      isInNet(host, "172.16.0.0", "255.240.0.0") ||
      isInNet(host, "192.168.0.0", "255.255.0.0") ||
      isInNet(host, "169.254.0.0", "255.255.0.0")) {
    return "DIRECT";
  }
  return "PROXY $httpHost:$httpPort; SOCKS5 $socksHost:$socksPort; DIRECT";
}
"""
}

/**
 * Lightweight HTTP/HTTPS CONNECT proxy & PAC auto-config server (port 8080) that tunnels every
 * connection through AkisLink's local SOCKS5 forwarder (ByeDPI + active upstream).
 * Enables zero-client sharing to iPhones, iPads, Macs, PlayStation, Xbox, Nintendo Switch, and Smart TVs.
 */
class HttpProxyBridge(
    private val listenHost: String,
    private val listenPort: Int,
    private val socksHost: String,
    private val socksPort: Int
) {
    private val running = AtomicBoolean(false)
    private val executor: ExecutorService = Executors.newCachedThreadPool()
    @Volatile private var server: ServerSocket? = null

    fun start() {
        val ss = ServerSocket()
        ss.reuseAddress = true
        ss.bind(InetSocketAddress(listenHost, listenPort), 128)
        server = ss
        running.set(true)
        executor.execute { acceptLoop(ss) }
    }

    fun stop() {
        running.set(false)
        runCatching { server?.close() }
        server = null
        executor.shutdownNow()
    }

    private fun acceptLoop(ss: ServerSocket) {
        while (running.get()) {
            val client = try {
                ss.accept()
            } catch (_: IOException) {
                break
            }
            executor.execute { handleClient(client) }
        }
    }

    private fun handleClient(client: Socket) {
        try {
            client.tcpNoDelay = true
            client.soTimeout = 15000
            val input = client.getInputStream()
            val output = client.getOutputStream()

            val requestLine = readLineCrlf(input, 4096) ?: return
            val parts = requestLine.split(' ')
            if (parts.size < 3) {
                writeSimpleResponse(output, 400, "Bad Request", "Malformed HTTP request line")
                return
            }
            val method = parts[0].uppercase(Locale.US)
            val target = parts[1]
            val version = parts[2]

            val headers = ArrayList<String>(16)
            var totalHeaderBytes = 0
            while (true) {
                val line = readLineCrlf(input, 4096) ?: return
                if (line.isEmpty()) break
                totalHeaderBytes += line.length
                if (headers.size >= 64 || totalHeaderBytes > 16384) {
                    writeSimpleResponse(output, 431, "Request Header Fields Too Large", "Headers too large")
                    return
                }
                headers.add(line)
            }

            if ((method == "GET" || method == "HEAD") && HttpProxyProtocol.isPacPath(target, listenHost, listenPort)) {
                val pac = HttpProxyProtocol.buildPacScript(listenHost, listenPort, socksHost, socksPort)
                val bodyBytes = pac.toByteArray(Charsets.UTF_8)
                val respHeaders = "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: application/x-ns-proxy-autoconfig\r\n" +
                    "Cache-Control: no-store\r\n" +
                    "Content-Length: ${bodyBytes.size}\r\n" +
                    "Connection: close\r\n\r\n"
                output.write(respHeaders.toByteArray(Charsets.US_ASCII))
                if (method == "GET") output.write(bodyBytes)
                output.flush()
                return
            }

            if (method == "CONNECT") {
                val parsed = HttpProxyProtocol.parseConnectTarget(target)
                if (parsed == null) {
                    writeSimpleResponse(output, 403, "Forbidden", "Disallowed or invalid CONNECT target")
                    return
                }
                val upstream = try {
                    openSocks5Tunnel(parsed.host, parsed.port)
                } catch (_: IOException) {
                    writeSimpleResponse(output, 502, "Bad Gateway", "Upstream SOCKS5 connection failed")
                    return
                }
                upstream.use { remote ->
                    client.soTimeout = 0
                    remote.soTimeout = 0
                    output.write("HTTP/1.1 200 Connection Established\r\n\r\n".toByteArray(Charsets.US_ASCII))
                    output.flush()
                    relayBidirectional(client, input, output, remote)
                }
                return
            }

            val parsedHttp = HttpProxyProtocol.parseHttpAbsoluteUri(target)
            if (parsedHttp == null) {
                writeSimpleResponse(output, 400, "Bad Request", "AkisLink HTTP proxy ready. PAC URL: http://$listenHost:$listenPort/proxy.pac")
                return
            }

            val upstream = try {
                openSocks5Tunnel(parsedHttp.host, parsedHttp.port)
            } catch (_: IOException) {
                writeSimpleResponse(output, 502, "Bad Gateway", "Upstream SOCKS5 connection failed")
                return
            }
            upstream.use { remote ->
                client.soTimeout = 0
                remote.soTimeout = 0
                val remoteOut = remote.getOutputStream()
                val reqBuilder = StringBuilder(256)
                reqBuilder.append(method).append(' ').append(parsedHttp.originPath).append(' ').append(version).append("\r\n")
                var hasHost = false
                for (h in headers) {
                    val lower = h.lowercase(Locale.US)
                    if (lower.startsWith("proxy-connection:") || lower.startsWith("proxy-authorization:") || lower.startsWith("connection:")) {
                        continue
                    }
                    if (lower.startsWith("host:")) hasHost = true
                    reqBuilder.append(h).append("\r\n")
                }
                if (!hasHost) {
                    val hostHeader = if (parsedHttp.port == 80) parsedHttp.host else "${parsedHttp.host}:${parsedHttp.port}"
                    reqBuilder.append("Host: ").append(hostHeader).append("\r\n")
                }
                reqBuilder.append("Connection: close\r\n\r\n")
                remoteOut.write(reqBuilder.toString().toByteArray(Charsets.ISO_8859_1))
                remoteOut.flush()
                relayBidirectional(client, input, output, remote)
            }
        } catch (_: IOException) {
            // Normal disconnect or shutdown
        } catch (e: Exception) {
            Log.d("AkisLinkHttpProxy", "Client ended: ${e.javaClass.simpleName}")
        } finally {
            runCatching { client.close() }
        }
    }

    private fun openSocks5Tunnel(host: String, port: Int): Socket {
        val sock = Socket()
        try {
            sock.tcpNoDelay = true
            sock.soTimeout = 10000
            sock.connect(InetSocketAddress(socksHost, socksPort), 4000)
            val sIn = DataInputStream(sock.getInputStream())
            val sOut = sock.getOutputStream()

            // SOCKS5 greeting (no auth)
            sOut.write(byteArrayOf(0x05, 0x01, 0x00))
            sOut.flush()
            val ver = sIn.readUnsignedByte()
            val method = sIn.readUnsignedByte()
            if (ver != 5 || method != 0) throw IOException("SOCKS5 handshake rejected")

            val req = ByteArrayOutputStream(64)
            req.write(0x05) // VER
            req.write(0x01) // CMD=CONNECT
            req.write(0x00) // RSV

            val literalIp = parseLiteralIp(host)
            if (literalIp != null && (literalIp.isLoopbackAddress || literalIp.isAnyLocalAddress)) {
                throw IOException("Loopback target rejected")
            }
            if (literalIp is Inet4Address) {
                req.write(0x01)
                req.write(literalIp.address)
            } else if (literalIp is Inet6Address) {
                req.write(0x04)
                req.write(literalIp.address)
            } else {
                val hostBytes = host.toByteArray(Charsets.US_ASCII)
                if (hostBytes.size > 255) throw IOException("Host too long")
                req.write(0x03)
                req.write(hostBytes.size)
                req.write(hostBytes)
            }
            req.write((port ushr 8) and 0xFF)
            req.write(port and 0xFF)
            sOut.write(req.toByteArray())
            sOut.flush()

            val repVer = sIn.readUnsignedByte()
            val repCode = sIn.readUnsignedByte()
            sIn.readUnsignedByte() // RSV
            val repAtyp = sIn.readUnsignedByte()
            val skipLen = when (repAtyp) {
                0x01 -> 4
                0x04 -> 16
                0x03 -> sIn.readUnsignedByte()
                else -> throw IOException("Invalid SOCKS5 reply ATYP $repAtyp")
            }
            val discard = ByteArray(skipLen + 2)
            sIn.readFully(discard)
            if (repVer != 5 || repCode != 0) throw IOException("SOCKS5 CONNECT failed with code $repCode")
            return sock
        } catch (e: Exception) {
            runCatching { sock.close() }
            throw e
        }
    }

    private fun parseLiteralIp(host: String): InetAddress? {
        val isIpv4 = host.all { it in '0'..'9' || it == '.' } && host.count { it == '.' } == 3
        val isIpv6 = host.contains(':')
        if (!isIpv4 && !isIpv6) return null
        return runCatching { InetAddress.getByName(host) }.getOrNull()
    }

    private fun relayBidirectional(client: Socket, clientIn: InputStream, clientOut: OutputStream, remote: Socket) {
        val remoteIn = remote.getInputStream()
        val remoteOut = remote.getOutputStream()
        val t1 = executor.submit {
            pump(clientIn, remoteOut)
            runCatching { remote.shutdownOutput() }
        }
        try {
            pump(remoteIn, clientOut)
            runCatching { client.shutdownOutput() }
            runCatching { t1.get() }
        } finally {
            t1.cancel(true)
        }
    }

    private fun pump(src: InputStream, dst: OutputStream) {
        val buf = ByteArray(32768)
        try {
            while (running.get()) {
                val n = src.read(buf)
                if (n <= 0) break
                dst.write(buf, 0, n)
                dst.flush()
            }
        } catch (_: IOException) {
        }
    }

    private fun readLineCrlf(input: InputStream, maxLen: Int): String? {
        val out = ByteArrayOutputStream(128)
        var prev = -1
        while (out.size() < maxLen) {
            val b = input.read()
            if (b < 0) return if (out.size() == 0) null else out.toString("ISO-8859-1")
            if (b == '\n'.code) {
                val raw = out.toByteArray()
                val len = if (raw.isNotEmpty() && prev == '\r'.code) raw.size - 1 else raw.size
                return String(raw, 0, len, Charsets.ISO_8859_1)
            }
            out.write(b)
            prev = b
        }
        throw IOException("HTTP line exceeded $maxLen bytes")
    }

    private fun writeSimpleResponse(output: OutputStream, statusCode: Int, reason: String, body: String) {
        val bytes = body.toByteArray(Charsets.UTF_8)
        val resp = "HTTP/1.1 $statusCode $reason\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n" +
            "Content-Length: ${bytes.size}\r\n" +
            "Connection: close\r\n\r\n"
        output.write(resp.toByteArray(Charsets.US_ASCII))
        output.write(bytes)
        output.flush()
    }
}
