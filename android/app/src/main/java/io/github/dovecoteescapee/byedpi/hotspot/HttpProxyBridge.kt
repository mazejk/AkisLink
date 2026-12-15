package io.github.dovecoteescapee.byedpi.hotspot

import android.util.Log
import java.io.ByteArrayOutputStream
import java.io.Closeable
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
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.TimeUnit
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
        // Reject single-integer, 2/3-part shorthand, octal, and hex IPv4 encodings (e.g. 2130706433, 127.1, 127.0.1, 0177.0.0.1, 0x7f000001)
        if (h.all { it in '0'..'9' }) return true
        if (h.startsWith("0x") && h.substring(2).all { it in '0'..'9' || it in 'a'..'f' }) return true
        val dots = h.split('.')
        if (dots.size in 2..4 && dots.all { it.isNotEmpty() && (it.startsWith("0x") || it.all { c -> c in '0'..'9' }) }) {
            if (dots.size < 4) return true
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
        val trimmed = rawUri.trim()
        if (!trimmed.startsWith("http://", ignoreCase = true)) return null
        val rest = trimmed.substring(7)
        if (rest.isEmpty() || rest.any { it.code < 33 || it.code == 127 }) return null
        val slashIdx = rest.indexOf('/')
        val queryIdx = rest.indexOf('?')
        val splitIdx = when {
            slashIdx >= 0 && queryIdx >= 0 -> minOf(slashIdx, queryIdx)
            slashIdx >= 0 -> slashIdx
            queryIdx >= 0 -> queryIdx
            else -> rest.length
        }
        val authority = rest.substring(0, splitIdx)
        if (authority.isEmpty() || authority.contains('@')) return null
        val host: String
        val port: Int
        if (authority.startsWith("[")) {
            val close = authority.indexOf(']')
            if (close < 2) return null
            host = authority.substring(1, close)
            port = when {
                close + 1 == authority.length -> 80
                authority[close + 1] == ':' -> authority.substring(close + 2).toIntOrNull() ?: return null
                else -> return null
            }
        } else {
            val colon = authority.lastIndexOf(':')
            if (colon == 0 || (colon > 0 && colon != authority.indexOf(':'))) return null
            if (colon > 0) {
                host = authority.substring(0, colon)
                port = authority.substring(colon + 1).toIntOrNull() ?: return null
            } else {
                host = authority
                port = 80
            }
        }
        if (host.isEmpty() || port !in 1..65535 || isForbiddenTargetHost(host)) return null
        val suffix = rest.substring(splitIdx).substringBefore('#')
        val originPath = when {
            suffix.isEmpty() -> "/"
            suffix.startsWith("?") -> "/$suffix"
            else -> suffix
        }
        return HttpRequestTarget(host, port, originPath)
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

    fun isSetupPortalPath(target: String, listenHost: String, listenPort: Int): Boolean {
        val t = target.trim()
        if (t == "/" || t.equals("/index.html", ignoreCase = true)) return true
        val prefix = "http://$listenHost:$listenPort"
        if (t.startsWith(prefix, ignoreCase = true)) {
            val suffix = t.substring(prefix.length)
            return suffix.isEmpty() || suffix == "/" || suffix.equals("/index.html", ignoreCase = true)
        }
        return false
    }

    fun isAppleProfilePath(target: String, listenHost: String, listenPort: Int): Boolean {
        val t = target.trim()
        if (t.equals("/fcarriers.mobileconfig", ignoreCase = true) || t.equals("/akislink.mobileconfig", ignoreCase = true)) return true
        val prefix = "http://$listenHost:$listenPort"
        if (t.startsWith(prefix, ignoreCase = true)) {
            val suffix = t.substring(prefix.length)
            return suffix.equals("/fcarriers.mobileconfig", ignoreCase = true) || suffix.equals("/akislink.mobileconfig", ignoreCase = true)
        }
        return false
    }

    fun xmlEscape(raw: String): String = raw
        .replace("&", "&amp;")
        .replace("<", "&lt;")
        .replace(">", "&gt;")
        .replace("\"", "&quot;")
        .replace("'", "&apos;")

    fun buildSetupHtml(httpHost: String, httpPort: Int, socksHost: String, socksPort: Int): String {
        val pac = "http://$httpHost:$httpPort/proxy.pac"
        val httpAddr = "$httpHost:$httpPort"
        val socksAddr = "$socksHost:$socksPort"
        return """<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>FCarriers Setup</title>
<style>
body{font-family:-apple-system,Segoe UI,Roboto,sans-serif;background:#101722;color:#edf4ff;margin:0;padding:24px;line-height:1.5}
.wrap{max-width:600px;margin:0 auto}.card{background:#192333;border:1px solid #2a3b50;border-radius:14px;padding:18px;margin-bottom:14px}
h1{margin:0 0 6px;font-size:24px;color:#31bde6}h2{margin:0 0 8px;font-size:17px}
code{display:block;background:#111c2c;border:1px solid #2a3b50;border-radius:8px;padding:10px;margin:8px 0;font-size:14px;word-break:break-all}
.btn{display:inline-block;background:#1277c7;color:#fff;text-decoration:none;padding:10px 16px;border-radius:9px;font-weight:600;margin-top:6px}
.muted{color:#abc0d8;font-size:13px}
</style></head><body><div class="wrap">
<div class="card"><h1>FCarriers</h1><div class="muted">Zero-app internet sharing active on this phone.</div></div>
<div class="card"><h2>Auto-Proxy (PAC) — iPhone, iPad, Mac, Windows</h2>
<code>$pac</code>
<a class="btn" href="/fcarriers.mobileconfig">Download iPhone / Mac Profile (.mobileconfig)</a>
<div class="muted">Or paste the PAC URL above into Wi-Fi → Configure Proxy → Automatic.</div></div>
<div class="card"><h2>Manual Proxy — PlayStation, Xbox, Nintendo Switch, Smart TV</h2>
<div class="muted">HTTP / HTTPS Proxy</div><code>$httpAddr</code>
<div class="muted">SOCKS5 Proxy (Full TCP + UDP)</div><code>$socksAddr</code></div>
</div></body></html>"""
    }

    fun buildAppleMobileConfig(httpHost: String, httpPort: Int): String {
        val pacUrl = xmlEscape("http://$httpHost:$httpPort/proxy.pac")
        return """<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>PayloadContent</key><array><dict>
    <key>PayloadType</key><string>com.apple.proxy.http.global</string>
    <key>PayloadVersion</key><integer>1</integer>
    <key>PayloadIdentifier</key><string>app.akislink.proxy.global</string>
    <key>PayloadUUID</key><string>7A4E5B88-8F34-4D62-9F5A-6C4E8A31B201</string>
    <key>PayloadDisplayName</key><string>FCarriers Auto-Proxy</string>
    <key>ProxyType</key><string>Auto</string>
    <key>ProxyAutoConfigURLString</key><string>$pacUrl</string>
    <key>ProxyCaptiveLoginAllowed</key><true/>
  </dict></array>
  <key>PayloadDisplayName</key><string>FCarriers Hotspot Proxy</string>
  <key>PayloadIdentifier</key><string>app.akislink.profile</string>
  <key>PayloadRemovalDisallowed</key><false/>
  <key>PayloadType</key><string>Configuration</string>
  <key>PayloadUUID</key><string>4C1A9D20-2E11-4F7A-9B3E-91D54C0B7E42</string>
  <key>PayloadVersion</key><integer>1</integer>
</dict></plist>
"""
    }

    fun buildPacScript(httpHost: String, httpPort: Int, socksHost: String, socksPort: Int): String =
        """function FindProxyForURL(url, host) {
  if (isPlainHostName(host) || shExpMatch(host, "*.local")) {
    return "DIRECT";
  }
  if (/^\d{1,3}(\.\d{1,3}){3}${'$'}/.test(host) && (
      isInNet(host, "127.0.0.0", "255.0.0.0") ||
      isInNet(host, "10.0.0.0", "255.0.0.0") ||
      isInNet(host, "172.16.0.0", "255.240.0.0") ||
      isInNet(host, "192.168.0.0", "255.255.0.0") ||
      isInNet(host, "169.254.0.0", "255.255.0.0"))) {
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
    private val socksPort: Int,
    private val blockAdsProvider: () -> Boolean = { false },
    private val onAdBlocked: () -> Unit = {}
) {
    private val running = AtomicBoolean(false)
    private val executor: ExecutorService = Executors.newCachedThreadPool()
    private val activeSockets = ConcurrentHashMap.newKeySet<Closeable>()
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
        val snapshot = activeSockets.toList()
        activeSockets.clear()
        for (sock in snapshot) {
            runCatching { sock.close() }
        }
        executor.shutdownNow()
    }

    private fun acceptLoop(ss: ServerSocket) {
        while (running.get()) {
            val client = try {
                ss.accept()
            } catch (_: IOException) {
                break
            }
            try {
                executor.execute { handleClient(client) }
            } catch (_: RejectedExecutionException) {
                runCatching { client.close() }
            }
        }
    }

    private fun handleClient(client: Socket) {
        activeSockets.add(client)
        try {
            client.tcpNoDelay = true
            runCatching { client.receiveBufferSize = 262144; client.sendBufferSize = 262144 }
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

            if ((method == "GET" || method == "HEAD") && HttpProxyProtocol.isSetupPortalPath(target, listenHost, listenPort)) {
                val html = HttpProxyProtocol.buildSetupHtml(listenHost, listenPort, socksHost, socksPort)
                val bodyBytes = html.toByteArray(Charsets.UTF_8)
                val respHeaders = "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: text/html; charset=utf-8\r\n" +
                    "Cache-Control: no-store\r\n" +
                    "Content-Length: ${bodyBytes.size}\r\n" +
                    "Connection: close\r\n\r\n"
                output.write(respHeaders.toByteArray(Charsets.US_ASCII))
                if (method == "GET") output.write(bodyBytes)
                output.flush()
                return
            }

            if ((method == "GET" || method == "HEAD") && HttpProxyProtocol.isAppleProfilePath(target, listenHost, listenPort)) {
                val profile = HttpProxyProtocol.buildAppleMobileConfig(listenHost, listenPort)
                val bodyBytes = profile.toByteArray(Charsets.UTF_8)
                val respHeaders = "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: application/x-apple-aspen-config\r\n" +
                    "Content-Disposition: attachment; filename=\"fcarriers.mobileconfig\"\r\n" +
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
                if (blockAdsProvider() && AdBlockFilter.isBlocked(parsed.host)) {
                    onAdBlocked()
                    writeSimpleResponse(output, 403, "Forbidden", "Blocked by FCarriers Ad Blocker")
                    return
                }
                val upstream = try {
                    openSocks5Tunnel(parsed.host, parsed.port)
                } catch (_: IOException) {
                    writeSimpleResponse(output, 502, "Bad Gateway", "Upstream SOCKS5 connection failed")
                    return
                }
                upstream.use { remote ->
                    activeSockets.add(remote)
                    try {
                        client.soTimeout = 0
                        remote.soTimeout = 0
                        output.write("HTTP/1.1 200 Connection Established\r\n\r\n".toByteArray(Charsets.US_ASCII))
                        output.flush()
                        relayBidirectional(client, input, output, remote)
                    } finally {
                        activeSockets.remove(remote)
                    }
                }
                return
            }

            val parsedHttp = HttpProxyProtocol.parseHttpAbsoluteUri(target)
            if (parsedHttp == null) {
                writeSimpleResponse(output, 400, "Bad Request", "FCarriers HTTP proxy ready. PAC URL: http://$listenHost:$listenPort/proxy.pac")
                return
            }
            if (blockAdsProvider() && AdBlockFilter.isBlocked(parsedHttp.host)) {
                onAdBlocked()
                writeSimpleResponse(output, 403, "Forbidden", "Blocked by FCarriers Ad Blocker")
                return
            }

            val upstream = try {
                openSocks5Tunnel(parsedHttp.host, parsedHttp.port)
            } catch (_: IOException) {
                writeSimpleResponse(output, 502, "Bad Gateway", "Upstream SOCKS5 connection failed")
                return
            }
            upstream.use { remote ->
                activeSockets.add(remote)
                try {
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
                } finally {
                    activeSockets.remove(remote)
                }
            }
        } catch (_: IOException) {
            // Normal disconnect or shutdown
        } catch (e: Exception) {
            Log.d("AkisLinkHttpProxy", "Client ended: ${e.javaClass.simpleName}")
        } finally {
            activeSockets.remove(client)
            runCatching { client.close() }
        }
    }

    private fun openSocks5Tunnel(host: String, port: Int): Socket {
        val sock = Socket()
        try {
            sock.tcpNoDelay = true
            runCatching { sock.receiveBufferSize = 262144; sock.sendBufferSize = 262144 }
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
        val t1 = try {
            executor.submit {
                pump(clientIn, remoteOut)
                runCatching { remote.shutdownOutput() }
            }
        } catch (_: RejectedExecutionException) {
            return
        }
        try {
            pump(remoteIn, clientOut)
            runCatching { client.shutdownOutput() }
            runCatching { t1.get(5, TimeUnit.SECONDS) }
        } finally {
            t1.cancel(true)
        }
    }

    private fun pump(src: InputStream, dst: OutputStream) {
        val buf = ByteArray(65536)
        try {
            while (running.get()) {
                val n = src.read(buf)
                if (n <= 0) break
                dst.write(buf, 0, n)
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
