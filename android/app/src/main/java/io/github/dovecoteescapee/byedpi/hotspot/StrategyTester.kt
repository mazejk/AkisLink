package io.github.dovecoteescapee.byedpi.hotspot

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import io.github.dovecoteescapee.byedpi.core.ByeDpiProxy
import io.github.dovecoteescapee.byedpi.core.ByeDpiProxyCmdPreferences
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.BufferedReader
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.IOException
import java.io.InputStreamReader
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import javax.net.ssl.SNIHostName
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory
import kotlin.coroutines.resume

data class StrategyCandidate(
    val strategy: Int,
    val bypass: Boolean,
    val labelEn: String,
    val labelTr: String
)

data class StrategyProbeResult(
    val strategy: Int,
    val bypass: Boolean,
    val label: String,
    val passed: Boolean,
    val latencyMs: Long,
    val detail: String
)

object StrategyTester {
    val defaultTargets = arrayOf("discord.com", "roblox.com", "www.cloudflare.com")

    val candidates = listOf(
        StrategyCandidate(HotspotConfig.STRATEGY_DIRECT, false, "Direct (no bypass)", "Doğrudan (engel aşma kapalı)"),
        StrategyCandidate(HotspotConfig.STRATEGY_SMART_AUTO_OOB, true, "Smart Auto OOB", "Akıllı Otomatik OOB"),
        StrategyCandidate(HotspotConfig.STRATEGY_OOB, true, "OOB split", "OOB bölme"),
        StrategyCandidate(9, true, "Reverse OOB split", "Ters OOB bölme"),
        StrategyCandidate(0, true, "Disorder", "Sıra bozma"),
        StrategyCandidate(1, true, "Split", "Bölme"),
        StrategyCandidate(11, true, "TLS record split", "TLS kaydı bölme"),
        StrategyCandidate(5, true, "SNI split", "SNI bölme"),
        StrategyCandidate(10, true, "Fake packet (TTL 8)", "Sahte paket (TTL 8)")
    )

    private val hostRegex = Regex("^[a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(\\.[a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)+$")

    fun sanitizeTargetHost(raw: String): String {
        val cleaned = raw.trim()
            .removePrefix("https://")
            .removePrefix("http://")
            .substringBefore('/')
            .substringBefore(':')
            .lowercase()
        require(cleaned.length in 3..253 && hostRegex.matches(cleaned)) { "HOST" }
        return cleaned
    }

    fun pickRecommended(results: List<StrategyProbeResult>): StrategyProbeResult? {
        val passing = results.filter { it.passed }
        if (passing.isEmpty()) return null
        // Prefer Direct if it works cleanly; otherwise prefer Smart Auto OOB / OOB within a small latency margin, else fastest.
        passing.firstOrNull { !it.bypass }?.let { direct ->
            return direct
        }
        val fastestMs = passing.minOf { it.latencyMs }
        val preferredOrder = listOf(HotspotConfig.STRATEGY_SMART_AUTO_OOB, HotspotConfig.STRATEGY_OOB)
        for (preferred in preferredOrder) {
            val match = passing.firstOrNull { it.strategy == preferred && it.latencyMs <= fastestMs + 250L }
            if (match != null) return match
        }
        return passing.minByOrNull { it.latencyMs }
    }

    suspend fun runSuite(
        context: Context,
        rawHost: String,
        language: String,
        onProgress: (index: Int, total: Int, label: String) -> Unit
    ): List<StrategyProbeResult> = withContext(Dispatchers.IO) {
        val host = sanitizeTargetHost(rawHost)
        val cm = context.getSystemService(ConnectivityManager::class.java)
            ?: throw IOException("ConnectivityManager unavailable")
        val (network, callback) = acquireCellularNetwork(cm)
        try {
            val results = mutableListOf<StrategyProbeResult>()
            candidates.forEachIndexed { idx, candidate ->
                val label = if (language == "tr") candidate.labelTr else candidate.labelEn
                withContext(Dispatchers.Main) { onProgress(idx + 1, candidates.size, label) }
                results += probeCandidate(network.networkHandle, host, candidate, label)
            }
            results
        } finally {
            runCatching { cm.unregisterNetworkCallback(callback) }
        }
    }

    private suspend fun acquireCellularNetwork(
        cm: ConnectivityManager
    ): Pair<Network, ConnectivityManager.NetworkCallback> = suspendCancellableCoroutine { cont ->
        val request = NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_CELLULAR)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
            .build()
        val cb = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                if (cont.isActive) cont.resume(network to this)
            }
            override fun onUnavailable() {
                if (cont.isActive) {
                    runCatching { cm.unregisterNetworkCallback(this) }
                    cont.cancel(IOException("MOBILE_UNAVAILABLE"))
                }
            }
        }
        cont.invokeOnCancellation { runCatching { cm.unregisterNetworkCallback(cb) } }
        cm.requestNetwork(request, cb, 10000)
    }

    private suspend fun probeCandidate(
        networkHandle: Long,
        host: String,
        candidate: StrategyCandidate,
        label: String
    ): StrategyProbeResult = withContext(Dispatchers.IO) {
        ByeDpiProxy.engineLock.withLock {
            if (HotspotService.isActive) {
                throw IOException("HOTSPOT_ACTIVE")
            }
            val port = ServerSocket(0).use { it.localPort }
            val engine = ByeDpiProxy()
            var worker: Job? = null
            try {
                engine.setUseDefaultRoute(false)
                engine.setMobileNetwork(networkHandle)
                val args = HotspotConfig.buildEngineArgs("127.0.0.1", port, candidate.strategy, candidate.bypass)
                if (!engine.prepareProxy(ByeDpiProxyCmdPreferences(args))) {
                    return@withLock StrategyProbeResult(candidate.strategy, candidate.bypass, label, false, 0L, "Socket failed")
                }
                worker = launch(Dispatchers.IO) { engine.runPreparedProxy() }
                delay(80)
                val startNs = System.nanoTime()
                val statusLine = probeHttpsOverSocks5("127.0.0.1", port, host)
                val elapsedMs = ((System.nanoTime() - startNs) / 1_000_000L).coerceAtLeast(1L)
                StrategyProbeResult(candidate.strategy, candidate.bypass, label, true, elapsedMs, statusLine)
            } catch (ce: CancellationException) {
                throw ce
            } catch (e: Exception) {
                StrategyProbeResult(candidate.strategy, candidate.bypass, label, false, 0L, e.javaClass.simpleName)
            } finally {
                withContext(NonCancellable) {
                    runCatching { engine.stopProxy() }
                    withTimeoutOrNull(1500L) { worker?.join() }
                    engine.setUseDefaultRoute(false)
                    engine.setMobileNetwork(0)
                }
            }
        }
    }

    private fun probeHttpsOverSocks5(proxyHost: String, proxyPort: Int, targetHost: String): String {
        val hostBytes = targetHost.toByteArray(Charsets.US_ASCII)
        Socket().use { raw ->
            raw.connect(InetSocketAddress(proxyHost, proxyPort), 4000)
            raw.soTimeout = 5000
            val out = raw.getOutputStream()
            val input = DataInputStream(raw.getInputStream())

            // SOCKS5 greeting: version 5, 1 auth method, NO AUTH (0)
            out.write(byteArrayOf(5, 1, 0))
            out.flush()
            val greeting = ByteArray(2)
            input.readFully(greeting)
            if (greeting[0].toInt() != 5 || greeting[1].toInt() != 0) {
                throw IOException("SOCKS5 greeting rejected")
            }

            // SOCKS5 CONNECT with remote DNS (ATYP = 0x03 domain name)
            val req = ByteArrayOutputStream()
            req.write(byteArrayOf(5, 1, 0, 3, hostBytes.size.toByte()))
            req.write(hostBytes)
            req.write(byteArrayOf(((443 shr 8) and 0xFF).toByte(), (443 and 0xFF).toByte()))
            out.write(req.toByteArray())
            out.flush()

            val header = ByteArray(4)
            input.readFully(header)
            if (header[0].toInt() != 5 || header[1].toInt() != 0) {
                throw IOException("SOCKS5 connect code ${header[1].toInt() and 0xFF}")
            }
            when (header[3].toInt() and 0xFF) {
                1 -> input.readFully(ByteArray(4 + 2))
                4 -> input.readFully(ByteArray(16 + 2))
                3 -> {
                    val len = input.readUnsignedByte()
                    input.readFully(ByteArray(len + 2))
                }
                else -> throw IOException("Unknown SOCKS5 ATYP")
            }

            // Verified TLS handshake with SNI + HTTPS hostname verification
            val factory = SSLSocketFactory.getDefault() as SSLSocketFactory
            val ssl = factory.createSocket(raw, targetHost, 443, true) as SSLSocket
            ssl.use { tls ->
                tls.soTimeout = 5000
                val params = tls.sslParameters
                params.endpointIdentificationAlgorithm = "HTTPS"
                params.serverNames = listOf(SNIHostName(targetHost))
                tls.sslParameters = params
                tls.startHandshake()

                val tlsOut = tls.outputStream
                tlsOut.write("HEAD / HTTP/1.1\r\nHost: $targetHost\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII))
                tlsOut.flush()
                val reader = BufferedReader(InputStreamReader(tls.inputStream, Charsets.US_ASCII))
                val statusLine = reader.readLine() ?: throw IOException("Empty HTTP reply")
                if (!statusLine.startsWith("HTTP/")) throw IOException("Unexpected reply")
                return statusLine.take(32)
            }
        }
    }
}
