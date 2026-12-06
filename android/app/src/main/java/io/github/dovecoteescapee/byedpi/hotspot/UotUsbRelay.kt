package io.github.dovecoteescapee.byedpi.hotspot

import android.net.Network
import android.util.Log
import java.io.ByteArrayOutputStream
import java.io.Closeable
import java.io.DataInputStream
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.Inet6Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference

/**
 * Pure-Kotlin implementation of SagerNet sing-uot (UDP-over-TCP) v1 & v2 wire framing.
 * Matches github.com/sagernet/sing/common/uot (protocol.go, conn.go) and metadata/socksaddr.go.
 */
object UotCodec {
    const val MAGIC_V2 = "sp.v2.udp-over-tcp.arpa"
    const val MAGIC_V1 = "sp.udp-over-tcp.arpa"

    // SocksaddrSerializer (used in UoT v2 initial Request)
    const val SOCKS_ATYP_IPV4 = 0x01
    const val SOCKS_ATYP_FQDN = 0x03
    const val SOCKS_ATYP_IPV6 = 0x04

    // UoT AddrParser (used in packet headers when isConnect == false or in v1)
    const val UOT_ATYP_IPV4 = 0x00
    const val UOT_ATYP_IPV6 = 0x01
    const val UOT_ATYP_FQDN = 0x02

    data class Endpoint(val host: String, val rawIp: ByteArray?, val port: Int) {
        val isEmpty: Boolean get() = host.isEmpty() && rawIp == null
    }

    data class V2Request(val isConnect: Boolean, val destination: Endpoint)

    data class PacketFrame(val destination: Endpoint?, val payload: ByteArray)

    fun readSocksAddrPort(input: DataInputStream): Endpoint {
        val atyp = input.readUnsignedByte()
        return when (atyp) {
            SOCKS_ATYP_IPV4 -> {
                val ip = ByteArray(4)
                input.readFully(ip)
                val port = input.readUnsignedShort()
                Endpoint(InetAddress.getByAddress(ip).hostAddress ?: "", ip, port)
            }
            SOCKS_ATYP_IPV6 -> {
                val ip = ByteArray(16)
                input.readFully(ip)
                val port = input.readUnsignedShort()
                Endpoint(InetAddress.getByAddress(ip).hostAddress ?: "", ip, port)
            }
            SOCKS_ATYP_FQDN -> {
                val len = input.readUnsignedByte()
                val raw = ByteArray(len)
                input.readFully(raw)
                val port = input.readUnsignedShort()
                Endpoint(String(raw, Charsets.US_ASCII), null, port)
            }
            0x00 -> Endpoint("", null, 0)
            else -> throw IOException("Unsupported SOCKS address type: $atyp")
        }
    }

    fun writeSocksAddrPort(out: OutputStream, endpoint: Endpoint) {
        val raw = endpoint.rawIp
        if (raw != null && raw.size == 4) {
            out.write(SOCKS_ATYP_IPV4)
            out.write(raw)
        } else if (raw != null && raw.size == 16) {
            out.write(SOCKS_ATYP_IPV6)
            out.write(raw)
        } else {
            val fqdn = endpoint.host.toByteArray(Charsets.US_ASCII)
            require(fqdn.size <= 255) { "FQDN too long" }
            out.write(SOCKS_ATYP_FQDN)
            out.write(fqdn.size)
            out.write(fqdn)
        }
        out.write((endpoint.port ushr 8) and 0xFF)
        out.write(endpoint.port and 0xFF)
    }

    fun readV2Request(input: DataInputStream): V2Request {
        val isConnect = input.readUnsignedByte() != 0
        val destination = readSocksAddrPort(input)
        return V2Request(isConnect, destination)
    }

    fun writeV2Request(out: OutputStream, request: V2Request) {
        out.write(if (request.isConnect) 1 else 0)
        writeSocksAddrPort(out, request.destination)
    }

    fun readUotAddrPort(input: DataInputStream): Endpoint {
        val atyp = input.readUnsignedByte()
        return when (atyp) {
            UOT_ATYP_IPV4 -> {
                val ip = ByteArray(4)
                input.readFully(ip)
                val port = input.readUnsignedShort()
                Endpoint(InetAddress.getByAddress(ip).hostAddress ?: "", ip, port)
            }
            UOT_ATYP_IPV6 -> {
                val ip = ByteArray(16)
                input.readFully(ip)
                val port = input.readUnsignedShort()
                Endpoint(InetAddress.getByAddress(ip).hostAddress ?: "", ip, port)
            }
            UOT_ATYP_FQDN -> {
                val len = input.readUnsignedByte()
                val raw = ByteArray(len)
                input.readFully(raw)
                val port = input.readUnsignedShort()
                Endpoint(String(raw, Charsets.US_ASCII), null, port)
            }
            else -> throw IOException("Unsupported UoT address family: $atyp")
        }
    }

    fun writeUotAddrPort(out: OutputStream, address: InetAddress, port: Int) {
        val bytes = address.address
        when (bytes.size) {
            4 -> {
                out.write(UOT_ATYP_IPV4)
                out.write(bytes)
            }
            16 -> {
                out.write(UOT_ATYP_IPV6)
                out.write(bytes)
            }
            else -> throw IOException("Unexpected IP address length: ${bytes.size}")
        }
        out.write((port ushr 8) and 0xFF)
        out.write(port and 0xFF)
    }

    fun readPacketFrame(input: DataInputStream, isConnect: Boolean): PacketFrame {
        val dest = if (isConnect) null else readUotAddrPort(input)
        val length = input.readUnsignedShort()
        val payload = ByteArray(length)
        if (length > 0) input.readFully(payload)
        return PacketFrame(dest, payload)
    }

    fun encodePacketFrame(isConnect: Boolean, sourceAddr: InetAddress?, sourcePort: Int, payload: ByteArray, length: Int): ByteArray {
        val out = ByteArrayOutputStream(length + 24)
        if (!isConnect) {
            val addr = sourceAddr ?: throw IOException("Missing source address for unconnected UoT packet")
            writeUotAddrPort(out, addr, sourcePort)
        }
        out.write((length ushr 8) and 0xFF)
        out.write(length and 0xFF)
        out.write(payload, 0, length)
        return out.toByteArray()
    }

    /**
     * Zero-allocation frame encoder for hot UDP -> TCP loops. Writes directly into [dst]
     * (which must be at least [length] + 21 bytes) and returns the total number of bytes written.
     */
    fun encodePacketFrameInto(
        dst: ByteArray,
        isConnect: Boolean,
        sourceAddr: InetAddress?,
        sourcePort: Int,
        payload: ByteArray,
        length: Int
    ): Int {
        var pos = 0
        if (!isConnect) {
            val addr = sourceAddr ?: throw IOException("Missing source address for unconnected UoT packet")
            val ipBytes = addr.address
            when (ipBytes.size) {
                4 -> {
                    dst[pos++] = UOT_ATYP_IPV4.toByte()
                    System.arraycopy(ipBytes, 0, dst, pos, 4)
                    pos += 4
                }
                16 -> {
                    dst[pos++] = UOT_ATYP_IPV6.toByte()
                    System.arraycopy(ipBytes, 0, dst, pos, 16)
                    pos += 16
                }
                else -> throw IOException("Unexpected IP address length: ${ipBytes.size}")
            }
            dst[pos++] = ((sourcePort ushr 8) and 0xFF).toByte()
            dst[pos++] = (sourcePort and 0xFF).toByte()
        }
        dst[pos++] = ((length ushr 8) and 0xFF).toByte()
        dst[pos++] = (length and 0xFF).toByte()
        if (length > 0) {
            System.arraycopy(payload, 0, dst, pos, length)
            pos += length
        }
        return pos
    }
}

/**
 * Localhost SOCKS5 front-end for USB cable sharing (`adb forward tcp:1080 tcp:1080`).
 * - Intercepts sing-box UDP-over-TCP magic addresses (`sp.v2.udp-over-tcp.arpa` / `sp.udp-over-tcp.arpa`)
 *   and relays UDP datagrams over Android's active cellular Network.
 * - Forwards all regular TCP SOCKS5 connections transparently to local ByeDpiProxy so every DPI bypass
 *   strategy works identically over USB.
 */
class UotUsbRelay(
    private val listenPort: Int,
    private val backendHost: String,
    private val backendPort: Int,
    initialNetwork: Network?,
    private val useDefaultRoute: Boolean = false
) {
    private val running = AtomicBoolean(false)
    private val mobileNetwork = AtomicReference<Network?>(initialNetwork)
    private val executor: ExecutorService = Executors.newCachedThreadPool()
    private data class CachedDns(val address: InetAddress, val expiresAtMs: Long)
    private val dnsCache = ConcurrentHashMap<String, CachedDns>()
    private val activeSockets = ConcurrentHashMap.newKeySet<Closeable>()
    @Volatile private var server: ServerSocket? = null

    fun updateMobileNetwork(network: Network?) {
        mobileNetwork.set(network)
        dnsCache.clear()
    }

    fun start() {
        val ss = ServerSocket()
        ss.reuseAddress = true
        ss.bind(InetSocketAddress("127.0.0.1", listenPort), 128)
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
            val rawIn = client.getInputStream()
            val rawOut = client.getOutputStream()
            val input = DataInputStream(rawIn)

            // 1. SOCKS5 method negotiation
            val ver = input.readUnsignedByte()
            if (ver != 5) return
            val nMethods = input.readUnsignedByte()
            val methods = ByteArray(nMethods)
            input.readFully(methods)
            if (methods.none { it.toInt() == 0 }) {
                rawOut.write(byteArrayOf(5, 0xFF.toByte()))
                rawOut.flush()
                return
            }
            rawOut.write(byteArrayOf(5, 0))
            rawOut.flush()

            // 2. Read SOCKS5 command header while capturing raw bytes to replay to ByeDPI for normal TCP.
            val reqCapture = ByteArrayOutputStream(64)
            val reqVer = input.readUnsignedByte(); reqCapture.write(reqVer)
            val cmd = input.readUnsignedByte(); reqCapture.write(cmd)
            val rsv = input.readUnsignedByte(); reqCapture.write(rsv)
            val atyp = input.readUnsignedByte(); reqCapture.write(atyp)

            var fqdn: String? = null
            when (atyp) {
                UotCodec.SOCKS_ATYP_IPV4 -> {
                    val b = ByteArray(4); input.readFully(b); reqCapture.write(b)
                }
                UotCodec.SOCKS_ATYP_IPV6 -> {
                    val b = ByteArray(16); input.readFully(b); reqCapture.write(b)
                }
                UotCodec.SOCKS_ATYP_FQDN -> {
                    val len = input.readUnsignedByte(); reqCapture.write(len)
                    val b = ByteArray(len); input.readFully(b); reqCapture.write(b)
                    fqdn = String(b, Charsets.US_ASCII)
                }
                else -> {
                    sendSocksReply(rawOut, 0x08) // Address type not supported
                    return
                }
            }
            val portBytes = ByteArray(2)
            input.readFully(portBytes)
            reqCapture.write(portBytes)

            // 3. Intercept sing-uot v2 / v1 magic domain requests
            if (cmd == 0x01 && (fqdn.equals(UotCodec.MAGIC_V2, ignoreCase = true) ||
                        fqdn.equals(UotCodec.MAGIC_V1, ignoreCase = true))) {
                val isV2 = fqdn.equals(UotCodec.MAGIC_V2, ignoreCase = true)
                handleUotSession(client, input, rawOut, isV2)
                return
            }

            // 4. Regular TCP (or standard SOCKS5) -> forward transparently to local ByeDpiProxy
            forwardToByeDpi(client, rawIn, rawOut, reqCapture.toByteArray())
        } catch (_: EOFException) {
            // Normal client close
        } catch (e: Exception) {
            Log.d("AkisLinkUot", "USB client session ended: ${e.javaClass.simpleName}")
        } finally {
            activeSockets.remove(client)
            runCatching { client.close() }
        }
    }

    private fun handleUotSession(client: Socket, input: DataInputStream, out: OutputStream, isV2: Boolean) {
        val net = mobileNetwork.get()
        if (!useDefaultRoute && net == null) {
            sendSocksReply(out, 0x03) // Network unreachable
            return
        }
        sendSocksReply(out, 0x00)

        val request = if (isV2) {
            UotCodec.readV2Request(input)
        } else {
            UotCodec.V2Request(isConnect = false, destination = UotCodec.Endpoint("", null, 0))
        }

        val fixedRemote = if (request.isConnect) resolveEndpoint(net, request.destination) else null
        if (request.isConnect && fixedRemote == null) {
            return
        }

        val udp = DatagramSocket()
        activeSockets.add(udp)
        try {
            runCatching { udp.receiveBufferSize = 1048576; udp.sendBufferSize = 1048576 }
            var boundNet = net
            if (!useDefaultRoute && boundNet != null) {
                boundNet.bindSocket(udp)
            }
            if (fixedRemote != null) {
                udp.connect(fixedRemote)
            }

            val writeLock = Any()
            val closed = AtomicBoolean(false)

            // Zero-allocation UDP -> TCP reader task
            val recvFuture = try {
                executor.submit {
                    val buf = ByteArray(65535)
                    val frameBuf = ByteArray(65560)
                    val packet = DatagramPacket(buf, buf.size)
                    try {
                        while (!closed.get() && running.get()) {
                            packet.length = buf.size
                            udp.receive(packet)
                            val srcAddr = packet.address ?: fixedRemote?.address
                            val srcPort = if (packet.port > 0) packet.port else (fixedRemote?.port ?: 0)
                            val frameLen = UotCodec.encodePacketFrameInto(
                                frameBuf,
                                request.isConnect,
                                normalizeIp(srcAddr),
                                srcPort,
                                packet.data,
                                packet.length
                            )
                            synchronized(writeLock) {
                                out.write(frameBuf, 0, frameLen)
                            }
                        }
                    } catch (_: IOException) {
                        // Socket closed on shutdown
                    } finally {
                        closed.set(true)
                        runCatching { client.close() }
                    }
                }
            } catch (_: RejectedExecutionException) {
                return
            }

            // TCP -> UDP writer loop on current thread
            try {
                while (!closed.get() && running.get()) {
                    val frame = UotCodec.readPacketFrame(input, request.isConnect)
                    if (request.isConnect) {
                        val dg = DatagramPacket(frame.payload, frame.payload.size)
                        udp.send(dg)
                    } else {
                        val destEp = frame.destination ?: continue
                        val activeNet = mobileNetwork.get() ?: boundNet
                        if (!useDefaultRoute && activeNet != null && activeNet != boundNet) {
                            if (runCatching { activeNet.bindSocket(udp) }.isSuccess) {
                                boundNet = activeNet
                            }
                        }
                        val target = resolveEndpoint(activeNet, destEp) ?: continue
                        val dg = DatagramPacket(frame.payload, frame.payload.size, target)
                        try {
                            udp.send(dg)
                        } catch (_: IOException) {
                            // Unreachable peer or transient route error: skip this datagram without killing multi-destination session.
                        }
                    }
                }
            } finally {
                closed.set(true)
                runCatching { udp.close() }
                recvFuture.cancel(true)
            }
        } finally {
            activeSockets.remove(udp)
            runCatching { udp.close() }
        }
    }

    private fun resolveEndpoint(network: Network?, endpoint: UotCodec.Endpoint): InetSocketAddress? {
        if (endpoint.port <= 0 || endpoint.port > 65535) return null
        val raw = endpoint.rawIp
        if (raw != null) {
            return InetSocketAddress(InetAddress.getByAddress(raw), endpoint.port)
        }
        if (endpoint.host.isEmpty()) return null
        val now = System.currentTimeMillis()
        val cached = dnsCache[endpoint.host]
        if (cached != null && cached.expiresAtMs > now) {
            return InetSocketAddress(cached.address, endpoint.port)
        }
        val resolved = if (useDefaultRoute || network == null) {
            if (!useDefaultRoute) return null
            runCatching { InetAddress.getAllByName(endpoint.host) }.getOrNull()
        } else {
            runCatching { network.getAllByName(endpoint.host) }.getOrNull()
        } ?: return null
        val chosen = resolved.firstOrNull { it is Inet4Address } ?: resolved.firstOrNull() ?: return null
        if (dnsCache.size > 256) dnsCache.clear()
        dnsCache[endpoint.host] = CachedDns(chosen, now + 60_000L)
        return InetSocketAddress(chosen, endpoint.port)
    }

    private fun normalizeIp(address: InetAddress?): InetAddress? {
        if (address is Inet6Address) {
            val b = address.address
            // Unmap IPv4-mapped IPv6 (::ffff:a.b.c.d) to plain IPv4 so sing-box matches IPv4 flows cleanly.
            if (b.size == 16 && b.slice(0..9).all { it == 0.toByte() } &&
                b[10] == 0xFF.toByte() && b[11] == 0xFF.toByte()) {
                return InetAddress.getByAddress(b.copyOfRange(12, 16))
            }
        }
        return address
    }

    private fun forwardToByeDpi(client: Socket, clientIn: InputStream, clientOut: OutputStream, rawRequest: ByteArray) {
        val backend = Socket()
        activeSockets.add(backend)
        try {
            backend.tcpNoDelay = true
            backend.connect(InetSocketAddress(backendHost, backendPort), 4000)
            val bIn = DataInputStream(backend.getInputStream())
            val bOut = backend.getOutputStream()

            // Complete SOCKS5 greeting with local ByeDPI
            bOut.write(byteArrayOf(5, 1, 0))
            bOut.flush()
            val greet = ByteArray(2)
            bIn.readFully(greet)
            if (greet[0].toInt() != 5 || greet[1].toInt() != 0) {
                sendSocksReply(clientOut, 0x01)
                return
            }

            // Replay exact original SOCKS5 request to ByeDPI
            bOut.write(rawRequest)
            bOut.flush()

            val pump = try {
                executor.submit {
                    copyStream(bIn, clientOut)
                    runCatching { client.shutdownOutput() }
                }
            } catch (_: RejectedExecutionException) {
                return
            }
            try {
                copyStream(clientIn, bOut)
                runCatching { backend.shutdownOutput() }
                runCatching { pump.get(5, TimeUnit.SECONDS) }
            } finally {
                pump.cancel(true)
            }
        } finally {
            activeSockets.remove(backend)
            runCatching { backend.close() }
        }
    }

    private fun copyStream(src: InputStream, dst: OutputStream) {
        val buffer = ByteArray(65536)
        try {
            while (true) {
                val n = src.read(buffer)
                if (n <= 0) break
                dst.write(buffer, 0, n)
                dst.flush()
            }
        } catch (_: IOException) {
            // Normal close
        }
    }

    private fun sendSocksReply(out: OutputStream, status: Int) {
        out.write(byteArrayOf(5, status.toByte(), 0, 1, 0, 0, 0, 0, 0, 0))
        out.flush()
    }
}
