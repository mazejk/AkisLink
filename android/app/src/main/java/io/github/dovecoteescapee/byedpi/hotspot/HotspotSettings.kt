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
    var language: String
        get() = prefs.getString("language", if (Locale.getDefault().language == "tr") "tr" else "en")!!
        set(value) { prefs.edit().putString("language", if (value == "tr") "tr" else "en").apply() }
    var theme: Int
        get() = prefs.getInt("theme", 0).coerceIn(0, 2)
        set(value) { prefs.edit().putInt("theme", value.coerceIn(0, 2)).apply() }
    var usbMode: Boolean
        get() = prefs.getBoolean("usbMode", false)
        set(value) { prefs.edit().putBoolean("usbMode", value).apply() }
    val config: HotspotConfig get() = HotspotConfig(name, password, band, strategy, bypass, customArgs)
    fun save(name: String, password: String, band: Int, strategy: Int, bypass: Boolean, customArgs: String = "") {
        HotspotConfig(name, password, band, strategy, bypass, customArgs).validate()
        prefs.edit()
            .putString("name", name)
            .putString("password", password)
            .putInt("band", band)
            .putInt("strategy", strategy)
            .putBoolean("bypass", bypass)
            .putString("customArgs", customArgs.trim())
            .apply()
    }
    fun save(config: HotspotConfig) = save(config.name, config.password, config.band, config.strategy, config.bypass, config.customArgs)
}
