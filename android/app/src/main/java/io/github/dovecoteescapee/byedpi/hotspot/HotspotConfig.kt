package io.github.dovecoteescapee.byedpi.hotspot

import io.github.dovecoteescapee.byedpi.utility.shellSplit
import java.security.SecureRandom
import java.util.Locale

data class HotspotConfig(
    val name: String,
    val password: String,
    val band: Int,
    val strategy: Int,
    val bypass: Boolean,
    val customArgs: String = "",
    val upstream: Int = UPSTREAM_CELLULAR,
    val httpProxy: Boolean = true,
    val minBatteryPercent: Int = 0,
    val dataLimitMb: Int = 0,
    val idleTimeoutMinutes: Int = 0,
    val stabilityBoost: Boolean = true,
    val blockAds: Boolean = false
) {
    companion object {
        const val PRESET_DEFAULT = 0
        const val PRESET_OOB = 1
        const val PRESET_SMART_AUTO = 2
        const val PRESET_CUSTOM = 3

        const val UPSTREAM_CELLULAR = 0
        const val UPSTREAM_WIFI = 1
        const val UPSTREAM_SYSTEM_VPN = 2
        const val MAX_UPSTREAM = 2

        const val HTTP_PROXY_PORT = 8080

        const val STRATEGY_DIRECT = 2
        const val STRATEGY_OOB = 8
        const val STRATEGY_SMART_AUTO_OOB = 13
        const val STRATEGY_OOB_UDP_FAKE = 14
        const val STRATEGY_CUSTOM_CLI = 15
        const val MAX_STRATEGY = 15

        const val DEFAULT_MAX_CONNECTIONS = 2048
        const val DEFAULT_BUFFER_SIZE = 65536
        const val DEFAULT_PASSWORD_LENGTH = 8
        private const val EASY_PASSWORD_CHARS = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789"
        private const val MAX_CUSTOM_ARGS_LENGTH = 256

        fun generateEasyPassword(length: Int = DEFAULT_PASSWORD_LENGTH): String {
            val safeLen = length.coerceIn(8, 12)
            val rng = SecureRandom()
            val out = CharArray(safeLen)
            for (i in 0 until safeLen) {
                out[i] = EASY_PASSWORD_CHARS[rng.nextInt(EASY_PASSWORD_CHARS.length)]
            }
            return String(out)
        }

        private val forbiddenLongFlags = setOf("--ip", "--port", "--protect-path", "--help", "--version")
        private val forbiddenShortFlags = setOf('i', 'p', 'P', 'h', 'v')
        private val noArgShortFlags = setOf('N', 'X', 'U', 'F', 'S', 'W', 'Y')

        fun parseAndValidateCustomArgs(raw: String): List<String> {
            val trimmed = raw.trim()
            require(trimmed.length <= MAX_CUSTOM_ARGS_LENGTH) { "CUSTOM_ARGS" }
            require(trimmed.none { it.code < 32 || it.code == 127 }) { "CUSTOM_ARGS" }
            if (trimmed.isEmpty()) return emptyList()
            val tokens = shellSplit(trimmed)
            require(tokens.isNotEmpty() && tokens.first().startsWith("-")) { "CUSTOM_ARGS" }
            for (token in tokens) {
                if (token.startsWith("--")) {
                    val flagName = token.substringBefore('=')
                    require(flagName != "--" && flagName.length >= 3) { "CUSTOM_ARGS" }
                    // Reject exact forbidden flags as well as getopt_long unambiguous/ambiguous prefixes (e.g. --pro, --por, --hel).
                    require(forbiddenLongFlags.none { it.startsWith(flagName) }) { "CUSTOM_ARGS" }
                } else if (token.startsWith("-") && token.length >= 2) {
                    // Walk combined short-flag clusters the same way getopt does (e.g. -NP/tmp, -Xi0.0.0.0).
                    var idx = 1
                    while (idx < token.length) {
                        val ch = token[idx]
                        require(ch !in forbiddenShortFlags) { "CUSTOM_ARGS" }
                        if (ch !in noArgShortFlags) break
                        idx++
                    }
                }
            }
            return tokens
        }

        fun strategyFlags(strategy: Int, bypass: Boolean, customArgs: String = ""): Array<String> {
            val effective = if (bypass) strategy else STRATEGY_DIRECT
            return when (effective) {
                0 -> arrayOf("--disorder", "1")
                1 -> arrayOf("--split", "1")
                3 -> arrayOf("--disorder", "1", "--tlsrec", "1+s")
                4 -> arrayOf("--split", "1", "--tlsrec", "1+s")
                5 -> arrayOf("--split", "2+s")
                6 -> arrayOf("--disorder", "2+s")
                7 -> arrayOf("--fake", "-1", "--ttl", "3")
                8 -> arrayOf("--oob", "1")
                9 -> arrayOf("--disoob", "1")
                10 -> arrayOf("--fake", "-1", "--ttl", "8")
                11 -> arrayOf("--tlsrec", "1+s")
                12 -> arrayOf("--split", "1", "--split", "2+s")
                STRATEGY_SMART_AUTO_OOB -> arrayOf("--auto", "torst,redirect,ssl_err", "--oob", "1")
                STRATEGY_OOB_UDP_FAKE -> arrayOf("--oob", "1", "--udp-fake", "3")
                STRATEGY_CUSTOM_CLI -> parseAndValidateCustomArgs(customArgs).toTypedArray()
                else -> emptyArray()
            }
        }

        fun buildEngineArgs(
            address: String,
            port: Int,
            strategy: Int,
            bypass: Boolean,
            customArgs: String = ""
        ): Array<String> =
            arrayOf(
                "ciadpi",
                "--ip", address,
                "--port", "$port",
                "--max-conn", "$DEFAULT_MAX_CONNECTIONS",
                "--buf-size", "$DEFAULT_BUFFER_SIZE"
            ) + strategyFlags(strategy, bypass, customArgs)

        fun formatBytes(bytes: Long): String {
            val safe = bytes.coerceAtLeast(0L)
            return when {
                safe < 1024L -> "$safe B"
                safe < 1024L * 1024L -> String.format(Locale.US, "%.1f KB", safe / 1024.0)
                safe < 1024L * 1024L * 1024L -> String.format(Locale.US, "%.1f MB", safe / (1024.0 * 1024.0))
                else -> String.format(Locale.US, "%.2f GB", safe / (1024.0 * 1024.0 * 1024.0))
            }
        }
    }

    val preset: Int get() = when {
        !bypass || strategy == STRATEGY_DIRECT -> PRESET_DEFAULT
        bypass && strategy == STRATEGY_OOB -> PRESET_OOB
        bypass && strategy == STRATEGY_SMART_AUTO_OOB -> PRESET_SMART_AUTO
        else -> PRESET_CUSTOM
    }

    fun validate() {
        require(name.matches(Regex("DIRECT-(?:FC|AL|SW)-[A-Za-z0-9 _-]{1,22}"))) { "NAME" }
        require(password.length in 8..63 && password.all { it.code in 32..126 }) { "PASSWORD" }
        require(band in 0..2 && strategy in 0..MAX_STRATEGY) { "OPTIONS" }
        require(upstream in 0..MAX_UPSTREAM) { "OPTIONS" }
        require(minBatteryPercent in 0..50) { "OPTIONS" }
        require(dataLimitMb in 0..1048576) { "OPTIONS" }
        require(idleTimeoutMinutes in 0..720) { "OPTIONS" }
        if (bypass && strategy == STRATEGY_CUSTOM_CLI) {
            val parsed = parseAndValidateCustomArgs(customArgs)
            require(parsed.isNotEmpty()) { "CUSTOM_ARGS" }
        } else if (customArgs.isNotBlank()) {
            parseAndValidateCustomArgs(customArgs)
        }
    }

    // Never include the password in logs, reports or exception messages.
    override fun toString() = "HotspotConfig(band=$band, strategy=$strategy, bypass=$bypass, upstream=$upstream, httpProxy=$httpProxy, minBattery=$minBatteryPercent, dataLimitMb=$dataLimitMb, idleMin=$idleTimeoutMinutes, stability=$stabilityBoost, blockAds=$blockAds)"
}

enum class SessionPhase { STOPPED, WAIT_MOBILE, CREATE_HOTSPOT, START_FORWARDER, READY, STOPPING, FAILED }
data class SessionState(val phase: SessionPhase = SessionPhase.STOPPED,
                        val error: String = "", val technical: String = "")
