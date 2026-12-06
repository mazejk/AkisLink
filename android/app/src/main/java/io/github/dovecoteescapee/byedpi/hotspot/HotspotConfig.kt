package io.github.dovecoteescapee.byedpi.hotspot

data class HotspotConfig(val name: String, val password: String, val band: Int,
                         val strategy: Int, val bypass: Boolean) {
    val preset: Int get() = when {
        !bypass || strategy == 2 -> 0
        bypass && strategy == 8 -> 1
        else -> 2
    }
    fun validate() {
        require(name.matches(Regex("DIRECT-(?:AL|SW)-[A-Za-z0-9 _-]{1,22}"))) { "NAME" }
        require(password.length in 8..63 && password.all { it.code in 32..126 }) { "PASSWORD" }
        require(band in 0..2 && strategy in 0..12) { "OPTIONS" }
    }
    // Never include the password in logs, reports or exception messages.
    override fun toString() = "HotspotConfig(band=$band, strategy=$strategy, bypass=$bypass)"
}

enum class SessionPhase { STOPPED, WAIT_MOBILE, CREATE_HOTSPOT, START_FORWARDER, READY, STOPPING, FAILED }
data class SessionState(val phase: SessionPhase = SessionPhase.STOPPED,
                        val error: String = "", val technical: String = "")
