package io.github.dovecoteescapee.byedpi.hotspot

import android.content.Context
import java.util.Locale
import java.util.UUID

class HotspotSettings(context: Context) {
    private val prefs = context.getSharedPreferences("hotspot", Context.MODE_PRIVATE)
    val name: String get() = prefs.getString("name", "DIRECT-AL-AkisLink")!!
    val password: String get() = prefs.getString("password", null) ?: UUID.randomUUID()
        .toString().replace("-", "").take(16).also { prefs.edit().putString("password", it).apply() }
    val band: Int get() = prefs.getInt("band", 0).coerceIn(0, 2)
    val strategy: Int get() = prefs.getInt("strategy", HotspotConfig.STRATEGY_DIRECT)
        .coerceIn(0, HotspotConfig.MAX_STRATEGY)
    val bypass: Boolean get() = prefs.getBoolean("bypass", false)
    val customArgs: String get() = prefs.getString("customArgs", "") ?: ""
    val upstream: Int get() = prefs.getInt("upstream", HotspotConfig.UPSTREAM_CELLULAR)
        .coerceIn(0, HotspotConfig.MAX_UPSTREAM)
    val httpProxy: Boolean get() = prefs.getBoolean("httpProxy", true)
    val minBatteryPercent: Int get() = prefs.getInt("minBatteryPercent", 0).coerceIn(0, 50)
    val dataLimitMb: Int get() = prefs.getInt("dataLimitMb", 0).coerceIn(0, 1048576)
    val idleTimeoutMinutes: Int get() = prefs.getInt("idleTimeoutMinutes", 0).coerceIn(0, 720)
    var allowAutomation: Boolean
        get() = prefs.getBoolean("allowAutomation", false)
        set(value) { prefs.edit().putBoolean("allowAutomation", value).apply() }
    var language: String
        get() = prefs.getString("language", if (Locale.getDefault().language == "tr") "tr" else "en")!!
        set(value) { prefs.edit().putString("language", if (value == "tr") "tr" else "en").apply() }
    var theme: Int
        get() = prefs.getInt("theme", 0).coerceIn(0, 2)
        set(value) { prefs.edit().putInt("theme", value.coerceIn(0, 2)).apply() }
    var transportMode: Int
        get() = prefs.getInt("transportMode", if (prefs.getBoolean("usbMode", false)) 1 else 0).coerceIn(0, 2)
        set(value) {
            val clean = value.coerceIn(0, 2)
            prefs.edit().putInt("transportMode", clean).putBoolean("usbMode", clean == 1).apply()
        }
    var usbMode: Boolean
        get() = transportMode == 1
        set(value) { transportMode = if (value) 1 else 0 }
    val config: HotspotConfig get() = HotspotConfig(
        name, password, band, strategy, bypass, customArgs,
        upstream, httpProxy, minBatteryPercent, dataLimitMb, idleTimeoutMinutes
    )
    fun save(
        name: String,
        password: String,
        band: Int,
        strategy: Int,
        bypass: Boolean,
        customArgs: String = "",
        upstream: Int = this.upstream,
        httpProxy: Boolean = this.httpProxy,
        minBatteryPercent: Int = this.minBatteryPercent,
        dataLimitMb: Int = this.dataLimitMb,
        idleTimeoutMinutes: Int = this.idleTimeoutMinutes
    ) {
        HotspotConfig(
            name, password, band, strategy, bypass, customArgs,
            upstream, httpProxy, minBatteryPercent, dataLimitMb, idleTimeoutMinutes
        ).validate()
        prefs.edit()
            .putString("name", name)
            .putString("password", password)
            .putInt("band", band)
            .putInt("strategy", strategy)
            .putBoolean("bypass", bypass)
            .putString("customArgs", customArgs.trim())
            .putInt("upstream", upstream)
            .putBoolean("httpProxy", httpProxy)
            .putInt("minBatteryPercent", minBatteryPercent)
            .putInt("dataLimitMb", dataLimitMb)
            .putInt("idleTimeoutMinutes", idleTimeoutMinutes)
            .apply()
    }
    fun save(config: HotspotConfig) = save(
        config.name, config.password, config.band, config.strategy, config.bypass, config.customArgs,
        config.upstream, config.httpProxy, config.minBatteryPercent, config.dataLimitMb, config.idleTimeoutMinutes
    )
}
