package io.github.dovecoteescapee.byedpi.hotspot

import java.util.Locale

data class HotspotConfig(val name: String, val password: String, val band: Int,
                         val strategy: Int, val bypass: Boolean) {
    companion object {
        const val PRESET_DEFAULT = 0
        const val PRESET_OOB = 1
        const val PRESET_SMART_AUTO = 2
        const val PRESET_CUSTOM = 3

        const val STRATEGY_DIRECT = 2
        const val STRATEGY_OOB = 8
        const val STRATEGY_SMART_AUTO_OOB = 13
        const val STRATEGY_OOB_UDP_FAKE = 14
        const val MAX_STRATEGY = 14

        const val DEFAULT_MAX_CONNECTIONS = 2048
        const val DEFAULT_BUFFER_SIZE = 65536

        fun strategyFlags(strategy: Int, bypass: Boolean): Array<String> {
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
                else -> emptyArray()
            }
        }

        fun buildEngineArgs(address: String, port: Int, strategy: Int, bypass: Boolean): Array<String> =
            arrayOf(
                "ciadpi",
                "--ip", address,
                "--port", "$port",
                "--max-conn", "$DEFAULT_MAX_CONNECTIONS",
                "--buf-size", "$DEFAULT_BUFFER_SIZE"
            ) + strategyFlags(strategy, bypass)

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
        require(name.matches(Regex("DIRECT-(?:AL|SW)-[A-Za-z0-9 _-]{1,22}"))) { "NAME" }
        require(password.length in 8..63 && password.all { it.code in 32..126 }) { "PASSWORD" }
        require(band in 0..2 && strategy in 0..MAX_STRATEGY) { "OPTIONS" }
    }

    // Never include the password in logs, reports or exception messages.
    override fun toString() = "HotspotConfig(band=$band, strategy=$strategy, bypass=$bypass)"
}

enum class SessionPhase { STOPPED, WAIT_MOBILE, CREATE_HOTSPOT, START_FORWARDER, READY, STOPPING, FAILED }
data class SessionState(val phase: SessionPhase = SessionPhase.STOPPED,
                        val error: String = "", val technical: String = "")
