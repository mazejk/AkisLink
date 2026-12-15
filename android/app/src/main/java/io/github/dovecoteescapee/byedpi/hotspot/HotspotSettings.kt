package io.github.dovecoteescapee.byedpi.hotspot

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

data class SavedAndroidProfile(val name: String, val config: HotspotConfig, val transportMode: Int)

class HotspotSettings(context: Context) {
    private val prefs = context.getSharedPreferences("hotspot", Context.MODE_PRIVATE)
    val name: String get() = prefs.getString("name", "DIRECT-FC-FCarriers")!!
    val password: String get() = prefs.getString("password", null) ?: HotspotConfig.generateEasyPassword()
        .also { prefs.edit().putString("password", it).apply() }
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
    val stabilityBoost: Boolean get() = prefs.getBoolean("stabilityBoost", true)
    val blockAds: Boolean get() = prefs.getBoolean("blockAds", false)
    var allowAutomation: Boolean
        get() = prefs.getBoolean("allowAutomation", false)
        set(value) { prefs.edit().putBoolean("allowAutomation", value).apply() }
    var simpleMode: Boolean
        get() = prefs.getBoolean("simpleMode", true)
        set(value) { prefs.edit().putBoolean("simpleMode", value).apply() }
    var setupCompleted: Boolean
        get() = prefs.getBoolean("setupCompleted", false)
        set(value) { prefs.edit().putBoolean("setupCompleted", value).apply() }
    var language: String
        get() = prefs.getString("language", "en")!!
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
        upstream, httpProxy, minBatteryPercent, dataLimitMb, idleTimeoutMinutes, stabilityBoost, blockAds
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
        idleTimeoutMinutes: Int = this.idleTimeoutMinutes,
        stabilityBoost: Boolean = this.stabilityBoost,
        blockAds: Boolean = this.blockAds
    ) {
        HotspotConfig(
            name, password, band, strategy, bypass, customArgs,
            upstream, httpProxy, minBatteryPercent, dataLimitMb, idleTimeoutMinutes, stabilityBoost, blockAds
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
            .putBoolean("stabilityBoost", stabilityBoost)
            .putBoolean("blockAds", blockAds)
            .apply()
    }

    fun save(config: HotspotConfig) = save(
        config.name, config.password, config.band, config.strategy, config.bypass, config.customArgs,
        config.upstream, config.httpProxy, config.minBatteryPercent, config.dataLimitMb, config.idleTimeoutMinutes, config.stabilityBoost, config.blockAds
    )

    fun saveBlockAdsOnly(enabled: Boolean) {
        prefs.edit().putBoolean("blockAds", enabled).apply()
    }

    fun saveBypassOnly(strategy: Int, bypass: Boolean, customArgs: String = this.customArgs) {
        save(name, password, band, strategy, bypass, customArgs)
    }

    fun listProfiles(): List<SavedAndroidProfile> {
        val raw = prefs.getString("savedProfiles", null) ?: return emptyList()
        return runCatching {
            val arr = JSONArray(raw)
            val list = ArrayList<SavedAndroidProfile>(arr.length())
            for (i in 0 until arr.length()) {
                val obj = arr.optJSONObject(i) ?: continue
                val pName = obj.optString("name", "").trim()
                if (pName.isEmpty()) continue
                val cfg = configFromJson(obj.optJSONObject("config") ?: continue, password)
                val tMode = obj.optInt("transportMode", 0).coerceIn(0, 2)
                list.add(SavedAndroidProfile(pName, cfg, tMode))
            }
            list
        }.getOrDefault(emptyList())
    }

    fun saveProfile(profileName: String, cfg: HotspotConfig = config, tMode: Int = transportMode) {
        val clean = profileName.trim().take(32)
        require(clean.isNotEmpty()) { "PROFILE_NAME" }
        cfg.validate()
        val current = listProfiles().filterNot { it.name.equals(clean, ignoreCase = true) }.toMutableList()
        current.add(0, SavedAndroidProfile(clean, cfg, tMode.coerceIn(0, 2)))
        val trimmed = current.take(15)
        val arr = JSONArray()
        for (p in trimmed) {
            arr.put(JSONObject().apply {
                put("name", p.name)
                put("transportMode", p.transportMode)
                put("config", configToJson(p.config, includePassword = false))
            })
        }
        prefs.edit().putString("savedProfiles", arr.toString()).apply()
    }

    fun deleteProfile(profileName: String) {
        val remaining = listProfiles().filterNot { it.name.equals(profileName.trim(), ignoreCase = true) }
        val arr = JSONArray()
        for (p in remaining) {
            arr.put(JSONObject().apply {
                put("name", p.name)
                put("transportMode", p.transportMode)
                put("config", configToJson(p.config, includePassword = false))
            })
        }
        prefs.edit().putString("savedProfiles", arr.toString()).apply()
    }

    fun exportJson(includePassword: Boolean = false): String = JSONObject().apply {
        put("format", "fcarriers-android-v1")
        put("transportMode", transportMode)
        put("simpleMode", simpleMode)
        put("config", configToJson(config, includePassword))
    }.toString(2)

    fun importJson(raw: String) {
        val root = JSONObject(raw.trim())
        val cfgObj = root.optJSONObject("config") ?: root
        val cfg = configFromJson(cfgObj, password)
        cfg.validate()
        save(cfg)
        if (root.has("transportMode")) transportMode = root.optInt("transportMode", 0).coerceIn(0, 2)
        if (root.has("simpleMode")) simpleMode = root.optBoolean("simpleMode", simpleMode)
    }

    fun resetAllToDefaults() {
        val keepLang = language
        val freshPassword = HotspotConfig.generateEasyPassword()
        prefs.edit().clear()
            .putString("language", keepLang)
            .putString("password", freshPassword)
            .putBoolean("setupCompleted", true)
            .putBoolean("simpleMode", true)
            .putBoolean("stabilityBoost", true)
            .apply()
    }

    companion object {
        fun configToJson(cfg: HotspotConfig, includePassword: Boolean): JSONObject = JSONObject().apply {
            put("name", cfg.name)
            if (includePassword) put("password", cfg.password)
            put("band", cfg.band)
            put("strategy", cfg.strategy)
            put("bypass", cfg.bypass)
            put("customArgs", cfg.customArgs)
            put("upstream", cfg.upstream)
            put("httpProxy", cfg.httpProxy)
            put("minBatteryPercent", cfg.minBatteryPercent)
            put("dataLimitMb", cfg.dataLimitMb)
            put("idleTimeoutMinutes", cfg.idleTimeoutMinutes)
            put("stabilityBoost", cfg.stabilityBoost)
            put("blockAds", cfg.blockAds)
        }

        fun configFromJson(obj: JSONObject, fallbackPassword: String): HotspotConfig = HotspotConfig(
            name = obj.optString("name", "DIRECT-FC-FCarriers"),
            password = obj.optString("password", "").ifEmpty { fallbackPassword },
            band = obj.optInt("band", 0).coerceIn(0, 2),
            strategy = obj.optInt("strategy", HotspotConfig.STRATEGY_DIRECT).coerceIn(0, HotspotConfig.MAX_STRATEGY),
            bypass = obj.optBoolean("bypass", false),
            customArgs = obj.optString("customArgs", ""),
            upstream = obj.optInt("upstream", HotspotConfig.UPSTREAM_CELLULAR).coerceIn(0, HotspotConfig.MAX_UPSTREAM),
            httpProxy = obj.optBoolean("httpProxy", true),
            minBatteryPercent = obj.optInt("minBatteryPercent", 0).coerceIn(0, 50),
            dataLimitMb = obj.optInt("dataLimitMb", 0).coerceIn(0, 1048576),
            idleTimeoutMinutes = obj.optInt("idleTimeoutMinutes", 0).coerceIn(0, 720),
            stabilityBoost = obj.optBoolean("stabilityBoost", true),
            blockAds = obj.optBoolean("blockAds", false)
        )
    }
}
