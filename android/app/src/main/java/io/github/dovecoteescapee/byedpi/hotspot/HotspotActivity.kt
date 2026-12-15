package io.github.dovecoteescapee.byedpi.hotspot

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.*
import android.content.pm.PackageManager
import android.content.pm.ShortcutInfo
import android.content.pm.ShortcutManager
import android.content.res.ColorStateList
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.Icon
import android.graphics.drawable.RippleDrawable
import android.os.*
import android.provider.Settings
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.widget.*
import io.github.dovecoteescapee.byedpi.BuildConfig
import io.github.dovecoteescapee.byedpi.R
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import org.json.JSONObject

class HotspotActivity : Activity() {
    companion object {
        val profiles = arrayOf(
            "Disorder", "Split", "Direct", "Disorder + TLS split", "Split + TLS split",
            "SNI split", "SNI disorder", "Fake packet (TTL 3)", "OOB split", "Reverse OOB split",
            "Fake packet (TTL 8)", "TLS record split", "Multiple splits",
            "Smart Auto OOB", "OOB + UDP fake", "Custom CLI flags"
        )
        private val batteryGuardValues = intArrayOf(0, 15, 20, 25)
        private val dataLimitValues = intArrayOf(0, 1024, 2048, 5120, 10240)
        private val idleTimeoutValues = intArrayOf(0, 15, 30, 60)
        private const val ACTION_SHORTCUT_TOGGLE = "io.github.dovecoteescapee.byedpi.SHORTCUT_TOGGLE"
        private const val ACTION_SHORTCUT_QR = "io.github.dovecoteescapee.byedpi.SHORTCUT_QR"
    }
    private lateinit var settings: HotspotSettings
    private lateinit var status: TextView
    private lateinit var details: TextView
    private lateinit var stats: TextView
    private lateinit var batteryWarning: TextView
    private lateinit var batteryFixBtn: Button
    private lateinit var pending: TextView
    private lateinit var error: TextView
    private lateinit var diagnostics: TextView
    private lateinit var action: Button
    private lateinit var applyPresetBtn: Button
    private lateinit var name: EditText
    private lateinit var password: EditText
    private lateinit var preset: Spinner
    private lateinit var band: Spinner
    private lateinit var strategy: Spinner
    private lateinit var customArgsLabel: TextView
    private lateinit var customArgs: EditText
    private lateinit var bypass: Switch
    private lateinit var mode: Spinner
    private lateinit var upstreamSpinner: Spinner
    private lateinit var httpProxySwitch: Switch
    private lateinit var batteryGuardSpinner: Spinner
    private lateinit var dataLimitSpinner: Spinner
    private lateinit var idleTimeoutSpinner: Spinner
    private lateinit var stabilityBoostSwitch: Switch
    private lateinit var blockAdsSwitch: Switch
    private lateinit var scroll: ScrollView
    private val uiScope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var page = 0
    private var advancedVisible = false
    private var testingStrategies = false
    private var strategyProgressDialog: AlertDialog? = null
    private var draftPrefix = "DIRECT-FC-"
    private var draftName = ""
    private var draftPassword = ""
    private var draftBand = 0
    private var draftStrategy = HotspotConfig.STRATEGY_DIRECT
    private var draftBypass = false
    private var draftCustomArgs = ""
    private var draftMode = 0
    private var draftUpstream = HotspotConfig.UPSTREAM_CELLULAR
    private var draftHttpProxy = true
    private var draftMinBattery = 0
    private var draftDataLimitMb = 0
    private var draftIdleMinutes = 0
    private var draftStabilityBoost = true
    private var draftBlockAds = false
    private var isDarkTheme = false
    private var foregroundColor = Color.BLACK
    private var mutedColor = Color.GRAY
    private var cardColor = Color.WHITE
    private var fieldColor = Color.rgb(238, 243, 250)
    private var borderColor = Color.rgb(215, 226, 238)
    private var accentColor = Color.rgb(18, 119, 199)
    private var cyanAccentColor = Color.rgb(49, 189, 230)
    private var lastDiagnosticsText = ""
    private val handler = Handler(Looper.getMainLooper())
    private fun t(en: String, tr: String) = HotspotText.text(settings.language, en, tr)
    private fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()
    private val refresh = object : Runnable {
        override fun run() { updateStatus(); handler.postDelayed(this, 1000) }
    }
    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        settings = HotspotSettings(this)
        loadSaved()
        page = state?.getInt("page", 0) ?: 0
        if (state != null) {
            draftName = state.getString("draftName", draftName)
            draftPassword = state.getString("draftPassword", draftPassword)
            draftBand = state.getInt("draftBand", draftBand)
            draftStrategy = state.getInt("draftStrategy", draftStrategy)
            draftBypass = state.getBoolean("draftBypass", draftBypass)
            draftCustomArgs = state.getString("draftCustomArgs", draftCustomArgs)
            draftMode = state.getInt("draftMode", draftMode)
            draftUpstream = state.getInt("draftUpstream", draftUpstream)
            draftHttpProxy = state.getBoolean("draftHttpProxy", draftHttpProxy)
            draftMinBattery = state.getInt("draftMinBattery", draftMinBattery)
            draftDataLimitMb = state.getInt("draftDataLimitMb", draftDataLimitMb)
            draftIdleMinutes = state.getInt("draftIdleMinutes", draftIdleMinutes)
            draftStabilityBoost = state.getBoolean("draftStabilityBoost", draftStabilityBoost)
            draftBlockAds = state.getBoolean("draftBlockAds", draftBlockAds)
        }
        publishDynamicShortcuts()
        buildScreen()
        if (state == null && !settings.setupCompleted && !(BuildConfig.DEBUG && intent.getBooleanExtra("test_start", false))) {
            handler.post { showSetupWizardStep(0) }
        }
        if (state == null) {
            when (intent?.action) {
                ACTION_SHORTCUT_TOGGLE -> handler.post {
                    if (HotspotService.isActive) startService(Intent(this, HotspotService::class.java).setAction("STOP"))
                    else startSharing()
                }
                ACTION_SHORTCUT_QR -> handler.post { showWifiQrDialog() }
            }
        }
        if (state == null && BuildConfig.DEBUG && intent.getBooleanExtra("test_start", false)) {
            draftMode = if (intent.getBooleanExtra("usb", false)) 1
                else if (intent.getBooleanExtra("usb_rndis", false)) 2
                else if (intent.getBooleanExtra("borrow_group", false)) 3
                else 0
            draftStrategy = intent.getIntExtra("strategy", HotspotConfig.STRATEGY_DIRECT).coerceIn(0, HotspotConfig.MAX_STRATEGY)
            draftBypass = draftStrategy != HotspotConfig.STRATEGY_DIRECT
            buildScreen(); handler.post { startSharing() }
        }
    }
    private fun loadSaved() {
        val saved = settings.config
        draftPrefix = when {
            saved.name.startsWith("DIRECT-AL-") -> "DIRECT-AL-"
            saved.name.startsWith("DIRECT-SW-") -> "DIRECT-SW-"
            else -> "DIRECT-FC-"
        }
        draftName = saved.name.removePrefix("DIRECT-FC-").removePrefix("DIRECT-AL-").removePrefix("DIRECT-SW-"); draftPassword = saved.password
        draftBand = saved.band; draftStrategy = saved.strategy; draftBypass = saved.bypass; draftCustomArgs = saved.customArgs
        draftMode = settings.transportMode
        draftUpstream = saved.upstream; draftHttpProxy = saved.httpProxy
        draftMinBattery = saved.minBatteryPercent; draftDataLimitMb = saved.dataLimitMb
        draftIdleMinutes = saved.idleTimeoutMinutes; draftStabilityBoost = saved.stabilityBoost
        draftBlockAds = saved.blockAds
    }
    private fun captureDraft() {
        if (!::name.isInitialized) return
        draftName = name.text.toString(); draftPassword = password.text.toString()
        draftBand = band.selectedItemPosition; draftStrategy = strategy.selectedItemPosition
        draftBypass = bypass.isChecked; draftCustomArgs = customArgs.text.toString()
        draftMode = mode.selectedItemPosition
        draftUpstream = upstreamSpinner.selectedItemPosition
        draftHttpProxy = httpProxySwitch.isChecked
        draftMinBattery = batteryGuardValues.getOrElse(batteryGuardSpinner.selectedItemPosition) { 0 }
        draftDataLimitMb = dataLimitValues.getOrElse(dataLimitSpinner.selectedItemPosition) { 0 }
        draftIdleMinutes = idleTimeoutValues.getOrElse(idleTimeoutSpinner.selectedItemPosition) { 0 }
        draftStabilityBoost = stabilityBoostSwitch.isChecked
        if (::blockAdsSwitch.isInitialized) draftBlockAds = blockAdsSwitch.isChecked
    }
    private fun draft() = HotspotConfig(
        "$draftPrefix${name.text.toString().trim()}",
        password.text.toString(),
        band.selectedItemPosition,
        strategy.selectedItemPosition,
        bypass.isChecked,
        customArgs.text.toString().trim(),
        upstreamSpinner.selectedItemPosition,
        httpProxySwitch.isChecked,
        batteryGuardValues.getOrElse(batteryGuardSpinner.selectedItemPosition) { 0 },
        dataLimitValues.getOrElse(dataLimitSpinner.selectedItemPosition) { 0 },
        idleTimeoutValues.getOrElse(idleTimeoutSpinner.selectedItemPosition) { 0 },
        stabilityBoostSwitch.isChecked,
        if (::blockAdsSwitch.isInitialized) blockAdsSwitch.isChecked else draftBlockAds
    )
    private fun publishDynamicShortcuts() {
        runCatching {
            val sm = getSystemService(ShortcutManager::class.java) ?: return
            val toggleShortcut = ShortcutInfo.Builder(this, "toggle_sharing")
                .setShortLabel(t("Toggle sharing", "Paylaşımı değiştir"))
                .setLongLabel(t("Start or stop FCarriers sharing", "FCarriers paylaşımını başlat/durdur"))
                .setIcon(Icon.createWithResource(this, R.drawable.ic_notification))
                .setIntent(Intent(this, HotspotActivity::class.java).setAction(ACTION_SHORTCUT_TOGGLE))
                .build()
            val qrShortcut = ShortcutInfo.Builder(this, "show_qr")
                .setShortLabel(t("Wi-Fi QR code", "Wi-Fi QR kodu"))
                .setLongLabel(t("Show FCarriers Wi-Fi QR code", "FCarriers Wi-Fi QR kodunu göster"))
                .setIcon(Icon.createWithResource(this, R.drawable.ic_notification))
                .setIntent(Intent(this, HotspotActivity::class.java).setAction(ACTION_SHORTCUT_QR))
                .build()
            sm.dynamicShortcuts = listOf(toggleShortcut, qrShortcut)
        }
    }
    private fun pillDrawable(fill: Int, stroke: Int, radiusDp: Int = 11, strokeDp: Int = 1): android.graphics.drawable.Drawable {
        val base = GradientDrawable().apply {
            setColor(fill)
            cornerRadius = dp(radiusDp).toFloat()
            if (strokeDp > 0) setStroke(dp(strokeDp).coerceAtLeast(1), stroke)
        }
        val rippleColor = if (isDarkTheme) Color.argb(45, 255, 255, 255) else Color.argb(30, 18, 119, 199)
        return RippleDrawable(ColorStateList.valueOf(rippleColor), base, null)
    }
    private fun label(parent: LinearLayout, value: String, size: Float = 15f, muted: Boolean = false): TextView = TextView(this).apply {
        text = value; textSize = size; setTextColor(if (muted) mutedColor else foregroundColor); setPadding(0, dp(5), 0, dp(5)); parent.addView(this)
    }
    private fun button(parent: LinearLayout, value: String, primary: Boolean = false, selected: Boolean = false, click: () -> Unit): Button = Button(this).apply {
        text = value; isAllCaps = false; textSize = 14f
        val fill = when {
            primary -> accentColor
            selected -> if (isDarkTheme) Color.rgb(24, 52, 78) else Color.rgb(225, 241, 254)
            else -> fieldColor
        }
        val stroke = when {
            primary -> accentColor
            selected -> cyanAccentColor
            else -> borderColor
        }
        setTextColor(if (primary) Color.WHITE else foregroundColor)
        background = pillDrawable(fill, stroke, 11, if (selected) 2 else 1)
        stateListAnimator = null
        setPadding(dp(14), dp(10), dp(14), dp(10))
        val lp = LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(4); bottomMargin = dp(4); leftMargin = dp(3); rightMargin = dp(3) }
        parent.addView(this, lp)
        setOnClickListener { click() }
    }
    private fun spinner(parent: LinearLayout, values: Array<String>, selected: Int = 0) = Spinner(this).apply {
        adapter = object : ArrayAdapter<String>(this@HotspotActivity, android.R.layout.simple_spinner_dropdown_item, values) {
            override fun getView(position: Int, convertView: View?, parent: android.view.ViewGroup): View =
                super.getView(position, convertView, parent).apply { (this as TextView).setTextColor(foregroundColor) }
            override fun getDropDownView(position: Int, convertView: View?, parent: android.view.ViewGroup): View =
                super.getDropDownView(position, convertView, parent).apply { (this as TextView).setTextColor(foregroundColor); setBackgroundColor(cardColor) }
        }
        background = GradientDrawable().apply {
            setColor(fieldColor); cornerRadius = dp(10).toFloat(); setStroke(dp(1).coerceAtLeast(1), borderColor)
        }
        setPadding(dp(10), dp(4), dp(10), dp(4))
        setSelection(selected)
        parent.addView(this, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(2); bottomMargin = dp(6) })
    }
    private fun card(parent: LinearLayout): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(14), dp(16), dp(14))
        background = GradientDrawable().apply {
            setColor(cardColor); cornerRadius = dp(16).toFloat(); setStroke(dp(1).coerceAtLeast(1), borderColor)
        }
        parent.addView(this, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(14) })
    }
    private fun edit(parent: LinearLayout, value: String, secret: Boolean = false) = EditText(this).apply {
        setSingleLine(); setText(value); setTextColor(foregroundColor); setHintTextColor(mutedColor)
        background = GradientDrawable().apply {
            setColor(fieldColor); cornerRadius = dp(10).toFloat(); setStroke(dp(1).coerceAtLeast(1), borderColor)
        }
        setPadding(dp(12), dp(10), dp(12), dp(10))
        inputType = InputType.TYPE_CLASS_TEXT or if (secret) InputType.TYPE_TEXT_VARIATION_PASSWORD else InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
        if (secret) { transformationMethod = android.text.method.PasswordTransformationMethod.getInstance(); importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO }
        parent.addView(this, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(2); bottomMargin = dp(6) })
    }
    private fun choosePreset(which: Int) {
        when (which) {
            HotspotConfig.PRESET_DEFAULT -> {
                draftStrategy = HotspotConfig.STRATEGY_DIRECT
                draftBypass = false
            }
            HotspotConfig.PRESET_OOB -> {
                draftStrategy = HotspotConfig.STRATEGY_OOB
                draftBypass = true
            }
            HotspotConfig.PRESET_SMART_AUTO -> {
                draftStrategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB
                draftBypass = true
            }
            else -> return
        }
        strategy.setSelection(draftStrategy); bypass.isChecked = draftBypass
        updateCustomArgsVisibility()
        updateStatus()
    }
    private fun updateCustomArgsVisibility() {
        val visible = strategy.selectedItemPosition == HotspotConfig.STRATEGY_CUSTOM_CLI
        val modeVis = if (visible) View.VISIBLE else View.GONE
        customArgsLabel.visibility = modeVis
        customArgs.visibility = modeVis
    }
    private fun isBatteryOptimized(): Boolean {
        val pm = getSystemService(PowerManager::class.java) ?: return false
        return !pm.isIgnoringBatteryOptimizations(packageName)
    }
    private fun showWifiQrDialog() {
        val ssid = if (HotspotService.isActive) HotspotService.hotspotName else settings.name
        val pass = if (HotspotService.isActive) HotspotService.hotspotPassword.ifEmpty { settings.password } else settings.password
        val payload = HotspotQr.wifiPayload(ssid, pass)
        val bitmap = HotspotQr.renderBitmap(payload, dp(240).coerceAtLeast(420))
        if (bitmap == null) {
            toast(t("Could not generate QR code.", "QR kodu oluşturulamadı."))
            return
        }
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_HORIZONTAL
            setPadding(dp(20), dp(16), dp(20), dp(8))
        }
        box.addView(ImageView(this).apply {
            setImageBitmap(bitmap)
            contentDescription = t("Wi-Fi QR code", "Wi-Fi QR kodu")
        }, LinearLayout.LayoutParams(dp(240), dp(240)))
        box.addView(TextView(this).apply {
            text = "$ssid\n" + t(
                "Scan from another device's camera to join this Wi-Fi network. This QR code contains your Wi-Fi password.",
                "Bu Wi-Fi ağına katılmak için diğer cihazın kamerasıyla tarayın. Bu QR kodu Wi-Fi parolanızı içerir."
            )
            textSize = 13f
            setPadding(0, dp(12), 0, 0)
        })
        AlertDialog.Builder(this)
            .setTitle(t("Wi-Fi QR pairing", "Wi-Fi QR eşleştirme"))
            .setView(box)
            .setPositiveButton(t("Close", "Kapat"), null)
            .show()
    }
    private fun showOtherDevicesDialog() {
        val host = HotspotService.proxyAddress.ifEmpty { "192.168.49.1" }
        val httpPort = HotspotConfig.HTTP_PROXY_PORT
        val httpAddr = "$host:$httpPort"
        val pacUrl = "http://$host:$httpPort/proxy.pac"
        val socksAddr = "$host:1080"
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(14), dp(20), dp(8))
        }
        box.addView(TextView(this).apply {
            text = t(
                "Connect an iPhone, iPad, Mac, PlayStation, Xbox, Nintendo Switch, or Smart TV without installing any app:\n\n1. Join this phone's Wi-Fi network.\n2. Open Wi-Fi Proxy settings on the other device.\n3. Enter the Auto-Proxy (PAC) URL or manual HTTP proxy below:",
                "Hiçbir uygulama kurmadan iPhone, iPad, Mac, PlayStation, Xbox, Nintendo Switch veya Akıllı TV bağlayın:\n\n1. Bu telefonun Wi-Fi ağına katılın.\n2. Diğer cihazda Wi-Fi Proxy ayarlarını açın.\n3. Aşağıdaki Otomatik Proxy (PAC) adresini veya manuel HTTP proxy bilgisini girin:"
            )
            textSize = 14f
        })
        box.addView(TextView(this).apply {
            text = "\nAuto-Proxy (PAC): $pacUrl\nHTTP Proxy: $httpAddr\nSOCKS5 Proxy: $socksAddr"
            setTypeface(Typeface.MONOSPACE)
            textSize = 13f
            setPadding(0, dp(6), 0, dp(10))
        })
        button(box, t("Copy Auto-Proxy (PAC) URL", "Otomatik Proxy (PAC) adresini kopyala")) { copy("FCarriers PAC", pacUrl) }
        button(box, t("Copy HTTP Proxy ($httpAddr)", "HTTP Proxy kopyala ($httpAddr)")) { copy("FCarriers HTTP Proxy", httpAddr) }
        button(box, t("Copy SOCKS5 ($socksAddr)", "SOCKS5 kopyala ($socksAddr)")) { copy("FCarriers SOCKS5", "socks5://$socksAddr") }
        AlertDialog.Builder(this)
            .setTitle(t("Other devices (No app needed)", "Diğer cihazlar (Uygulama gerekmez)"))
            .setView(box)
            .setPositiveButton(t("Close", "Kapat"), null)
            .show()
    }
    private fun showSetupWizardStep(step: Int) {
        when (step) {
            0 -> {
                val options = arrayOf(
                    "English • System theme",
                    "English • Dark theme",
                    "Türkçe • Sistem teması",
                    "Türkçe • Koyu tema"
                )
                AlertDialog.Builder(this)
                    .setTitle(t("Welcome to FCarriers (1/3)", "FCarriers'e Hoş Geldiniz (1/3)"))
                    .setItems(options) { _, which ->
                        settings.language = if (which >= 2) "tr" else "en"
                        settings.theme = if (which == 1 || which == 3) 2 else 0
                        publishDynamicShortcuts()
                        buildScreen()
                        showSetupWizardStep(1)
                    }
                    .setNegativeButton(t("Skip", "Atla")) { _, _ -> settings.setupCompleted = true }
                    .show()
            }
            1 -> {
                val modes = arrayOf(
                    t("Simple Mode (Recommended) — clean screen, everyday words", "Basit Mod (Önerilen) — sade ekran, günlük dil"),
                    t("Advanced Mode — full network, DPI & automation controls", "Gelişmiş Mod — tüm ağ, DPI ve otomasyon ayarları")
                )
                AlertDialog.Builder(this)
                    .setTitle(t("Choose your view (2/3)", "Görünümü seçin (2/3)"))
                    .setItems(modes) { _, which ->
                        settings.simpleMode = (which == 0)
                        buildScreen()
                        showSetupWizardStep(2)
                    }
                    .setNegativeButton(t("Back", "Geri")) { _, _ -> showSetupWizardStep(0) }
                    .show()
            }
            else -> {
                val presets = arrayOf(
                    t("Standard Wi-Fi sharing (DPI bypass off)", "Standart Wi-Fi paylaşımı (engel aşma kapalı)"),
                    t("Smart Auto-Bypass (best for restricted sites)", "Akıllı Otomatik Engel Aşma (kısıtlı siteler için)"),
                    t("USB Direct cable (fastest, zero ADB)", "USB Doğrudan kablo (en hızlı, ADB gerekmez)")
                )
                AlertDialog.Builder(this)
                    .setTitle(t("Quick starting preset (3/3)", "Hızlı başlangıç ayarı (3/3)"))
                    .setItems(presets) { _, which ->
                        captureDraft()
                        when (which) {
                            1 -> { draftStrategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB; draftBypass = true; draftMode = 0; settings.transportMode = 0 }
                            2 -> { draftStrategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB; draftBypass = true; draftMode = 2; settings.transportMode = 2 }
                            else -> { draftStrategy = HotspotConfig.STRATEGY_DIRECT; draftBypass = false; draftMode = 0; settings.transportMode = 0 }
                        }
                        settings.setupCompleted = true
                        buildScreen()
                        saveSettings()
                        toast(t("Setup complete! Tap Start when ready.", "Kurulum tamamlandı! Hazır olduğunuzda Başlat'a dokunun."))
                    }
                    .setNegativeButton(t("Back", "Geri")) { _, _ -> showSetupWizardStep(1) }
                    .show()
            }
        }
    }
    private fun showSaveProfileDialog() {
        val input = EditText(this).apply { setSingleLine(); hint = t("Profile name (e.g. Home, Gaming)", "Profil adı (örn. Ev, Oyun)") }
        AlertDialog.Builder(this)
            .setTitle(t("Save current profile", "Mevcut profili kaydet"))
            .setView(input)
            .setPositiveButton(t("Save", "Kaydet")) { _, _ ->
                if (!saveSettings()) return@setPositiveButton
                val pName = input.text.toString().trim()
                if (pName.isEmpty()) { toast(t("Enter a profile name.", "Bir profil adı girin.")); return@setPositiveButton }
                runCatching { settings.saveProfile(pName, settings.config, settings.transportMode) }
                    .onSuccess { toast(t("Saved profile: $pName", "Profil kaydedildi: $pName")) }
                    .onFailure { toast(t("Could not save profile.", "Profil kaydedilemedi.")) }
            }
            .setNegativeButton(t("Cancel", "İptal"), null)
            .show()
    }
    private fun showLoadOrDeleteProfileDialog(delete: Boolean) {
        val profiles = settings.listProfiles()
        if (profiles.isEmpty()) {
            toast(t("No saved profiles yet.", "Henüz kayıtlı profil yok."))
            return
        }
        val names = profiles.map { it.name }.toTypedArray()
        AlertDialog.Builder(this)
            .setTitle(if (delete) t("Delete profile", "Profil sil") else t("Load profile", "Profil yükle"))
            .setItems(names) { _, which ->
                val chosen = profiles[which]
                if (delete) {
                    settings.deleteProfile(chosen.name)
                    toast(t("Deleted: ${chosen.name}", "Silindi: ${chosen.name}"))
                } else {
                    settings.save(chosen.config)
                    settings.transportMode = chosen.transportMode
                    loadSaved()
                    buildScreen()
                    toast(t("Loaded: ${chosen.name}", "Yüklendi: ${chosen.name}"))
                }
            }
            .setNegativeButton(t("Cancel", "İptal"), null)
            .show()
    }
    private fun showImportJsonDialog() {
        val input = EditText(this).apply {
            hint = t("Paste exported FCarriers JSON here", "Dışa aktarılan FCarriers JSON metnini buraya yapıştırın")
            minLines = 4
        }
        AlertDialog.Builder(this)
            .setTitle(t("Import settings (JSON)", "Ayarları içe aktar (JSON)"))
            .setView(input)
            .setPositiveButton(t("Import", "İçe aktar")) { _, _ ->
                runCatching { settings.importJson(input.text.toString()) }
                    .onSuccess { loadSaved(); buildScreen(); toast(t("Settings imported.", "Ayarlar içe aktarıldı.")) }
                    .onFailure { toast(t("Invalid FCarriers JSON.", "Geçersiz FCarriers JSON.")) }
            }
            .setNegativeButton(t("Cancel", "İptal"), null)
            .show()
    }
    private fun confirmFactoryReset() {
        AlertDialog.Builder(this)
            .setTitle(t("Reset everything?", "Her şey sıfırlansın mı?"))
            .setMessage(t(
                "This restores all settings to defaults, generates a fresh 8-character Wi-Fi password, deletes saved profiles, and stops sharing if active.",
                "Bu işlem tüm ayarları varsayılana döndürür, yeni 8 haneli Wi-Fi parolası oluşturur, kayıtlı profilleri siler ve aktifse paylaşımı durdurur."
            ))
            .setPositiveButton(t("Reset all", "Her şeyi sıfırla")) { _, _ ->
                if (HotspotService.isActive) startService(Intent(this, HotspotService::class.java).setAction("STOP"))
                settings.resetAllToDefaults()
                loadSaved()
                buildScreen()
                toast(t("All settings reset to defaults.", "Tüm ayarlar varsayılana sıfırlandı."))
            }
            .setNegativeButton(t("Cancel", "İptal"), null)
            .show()
    }
    private fun applyBypassLiveOrSave() {
        if (!saveSettings()) return
        if (HotspotService.isActive) {
            val cfg = settings.config
            val applied = HotspotService.appliedConfig
            val effectiveStrategy = if (cfg.bypass) cfg.strategy else HotspotConfig.STRATEGY_DIRECT
            val appliedStrategy = if (applied?.bypass == true) applied.strategy else HotspotConfig.STRATEGY_DIRECT
            val bypassChanged = applied == null ||
                effectiveStrategy != appliedStrategy ||
                cfg.bypass != applied.bypass ||
                cfg.customArgs != applied.customArgs
            val otherChanged = applied != null &&
                applied.copy(strategy = cfg.strategy, bypass = cfg.bypass, customArgs = cfg.customArgs) != cfg
            if (bypassChanged) {
                startService(Intent(this, HotspotService::class.java).setAction("HOT_SWAP_BYPASS")
                    .putExtra("strategy", effectiveStrategy)
                    .putExtra("bypass", cfg.bypass)
                    .putExtra("custom_args", cfg.customArgs))
                toast(
                    if (otherChanged) t("Bypass preset applied live! Other settings will apply on next restart.", "Engel aşma ön ayarı canlı uygulandı! Diğer ayarlar sonraki başlatmada uygulanır.")
                    else t("Applied live without disconnecting!", "Bağlantı kesilmeden canlı olarak uygulandı!")
                )
            } else if (otherChanged) {
                toast(t("Saved. Restart sharing to apply Wi-Fi/guard/upstream changes.", "Kaydedildi. Wi-Fi/koruma/kaynak değişiklikleri için paylaşımı yeniden başlatın."))
            } else {
                toast(t("Already active with these settings.", "Bu ayarlar zaten etkin."))
            }
        } else {
            toast(t("Saved. Ready for next start.", "Kaydedildi. Sonraki başlatma için hazır."))
        }
    }
    private fun showStrategyTesterDialog() {
        if (HotspotService.isActive) {
            toast(t("Stop the hotspot first before running the strategy test.", "Yöntem testini çalıştırmadan önce erişim noktasını durdurun."))
            return
        }
        if (testingStrategies) return
        val container = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(12), dp(20), dp(8))
        }
        val hostInput = EditText(this).apply {
            setSingleLine()
            setText(StrategyTester.defaultTargets[0])
            hint = "discord.com"
        }
        container.addView(TextView(this).apply {
            text = t(
                "Enter a target HTTPS domain to benchmark bypass strategies directly over mobile data:",
                "Engel aşma yöntemlerini doğrudan mobil veri üzerinden test etmek için hedef HTTPS alan adını girin:"
            )
        })
        container.addView(hostInput)
        val quickRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        for (domain in StrategyTester.defaultTargets) {
            quickRow.addView(Button(this).apply {
                text = domain.removePrefix("www.")
                isAllCaps = false
                setOnClickListener { hostInput.setText(domain) }
            })
        }
        container.addView(quickRow)
        AlertDialog.Builder(this)
            .setTitle(t("Test DPI strategies", "DPI yöntemlerini test et"))
            .setView(container)
            .setPositiveButton(t("Start test", "Testi başlat")) { _, _ ->
                runStrategyBenchmark(hostInput.text.toString())
            }
            .setNegativeButton(t("Cancel", "İptal"), null)
            .show()
    }
    private fun runStrategyBenchmark(rawHost: String) {
        val cleanHost = runCatching { StrategyTester.sanitizeTargetHost(rawHost) }.getOrElse {
            toast(t("Enter a valid domain such as discord.com.", "discord.com gibi geçerli bir alan adı girin."))
            return
        }
        testingStrategies = true
        val progressText = TextView(this).apply {
            setPadding(dp(20), dp(16), dp(20), dp(16))
            text = t("Requesting mobile data…", "Mobil veri isteniyor…")
        }
        val progressDialog = AlertDialog.Builder(this)
            .setTitle(t("Testing $cleanHost", "$cleanHost test ediliyor"))
            .setView(progressText)
            .setCancelable(false)
            .show()
        strategyProgressDialog = progressDialog
        uiScope.launch {
            val outcome = runCatching {
                StrategyTester.runSuite(this@HotspotActivity, cleanHost, settings.language) { idx, total, name ->
                    if (!isFinishing && !isDestroyed) {
                        progressText.text = t("Testing ($idx/$total): $name…", "Test ediliyor ($idx/$total): $name…")
                    }
                }
            }
            if (strategyProgressDialog === progressDialog) strategyProgressDialog = null
            runCatching { if (progressDialog.isShowing) progressDialog.dismiss() }
            testingStrategies = false
            if (isFinishing || isDestroyed) return@launch
            outcome.onFailure { err ->
                toast(t("Strategy test failed: ${err.message}", "Yöntem testi başarısız: ${err.message}"))
            }.onSuccess { results ->
                val recommended = StrategyTester.pickRecommended(results)
                val summary = StringBuilder()
                for (r in results) {
                    val mark = if (r.passed) "✓ ${r.latencyMs} ms" else "✗ ${r.detail}"
                    summary.append("${r.label}: $mark\n")
                }
                if (recommended != null) {
                    summary.append("\n").append(
                        t("Recommended: ${recommended.label} (${recommended.latencyMs} ms)",
                            "Önerilen: ${recommended.label} (${recommended.latencyMs} ms)")
                    )
                } else {
                    summary.append("\n").append(
                        t("No preset succeeded for $cleanHost. Check mobile data or try Custom CLI flags.",
                            "$cleanHost için hiçbir ön ayar başarılı olmadı. Mobil veriyi kontrol edin veya Özel CLI bayraklarını deneyin.")
                    )
                }
                val builder = AlertDialog.Builder(this@HotspotActivity)
                    .setTitle(t("Results for $cleanHost", "$cleanHost sonuçları"))
                    .setMessage(summary.toString())
                    .setNegativeButton(t("Close", "Kapat"), null)
                if (recommended != null) {
                    builder.setPositiveButton(t("Apply recommended", "Önerileni uygula")) { _, _ ->
                        captureDraft()
                        draftStrategy = recommended.strategy
                        draftBypass = recommended.bypass
                        buildScreen()
                        if (saveSettings()) {
                            toast(t("Applied ${recommended.label}.", "${recommended.label} uygulandı."))
                        }
                    }
                }
                builder.show()
            }
        }
    }
    private fun buildScreen() {
        val dark = settings.theme == 2 || (settings.theme == 0 && resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES)
        isDarkTheme = dark
        foregroundColor = if (dark) Color.rgb(237, 244, 255) else Color.rgb(21, 41, 66)
        mutedColor = if (dark) Color.rgb(171, 192, 216) else Color.rgb(85, 107, 131)
        cardColor = if (dark) Color.rgb(25, 35, 51) else Color.WHITE
        fieldColor = if (dark) Color.rgb(17, 28, 44) else Color.rgb(238, 243, 250)
        borderColor = if (dark) Color.rgb(42, 59, 80) else Color.rgb(215, 226, 238)
        val root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(12), dp(16), dp(24)); setBackgroundColor(if (dark) Color.rgb(16, 23, 34) else Color.rgb(244, 247, 251)) }
        val brand = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }; root.addView(brand)
        brand.addView(ImageView(this).apply { setImageResource(R.drawable.splitwire_logo); contentDescription = "FCarriers" }, LinearLayout.LayoutParams(dp(40), dp(40)).apply { rightMargin = dp(10) })
        label(brand, "FCarriers", 26f).apply { setTypeface(null, Typeface.BOLD); layoutParams = LinearLayout.LayoutParams(0, -2, 1f) }
        button(brand, if (settings.simpleMode) t("Simple", "Basit") else t("Advanced", "Gelişmiş"), selected = !settings.simpleMode) {
            captureDraft(); settings.simpleMode = !settings.simpleMode; buildScreen()
        }.layoutParams = LinearLayout.LayoutParams(-2, -2)
        val simple = settings.simpleMode
        val languageRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }; root.addView(languageRow)
        label(languageRow, "Language / Dil", 13f, muted = true)
        for ((code, title) in listOf("en" to "English", "tr" to "Türkçe")) {
            button(languageRow, title, selected = settings.language == code) {
                captureDraft(); settings.language = code; publishDynamicShortcuts(); buildScreen()
                if (HotspotService.isActive) startService(Intent(this, HotspotService::class.java).setAction("REFRESH_UI"))
            }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(4); rightMargin = dp(4) }
        }
        val nav = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(0, dp(6), 0, dp(8)) }; root.addView(nav)
        for ((index, title) in listOf(t("Home", "Ana ekran"), t("Settings", "Ayarlar"), t("Help", "Yardım")).withIndex()) {
            button(nav, title, selected = page == index) { captureDraft(); page = index; buildScreen() }.layoutParams =
                LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(3); rightMargin = dp(3) }
        }
        val home = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = if (page == 0) View.VISIBLE else View.GONE }; root.addView(home)
        val connection = card(home)
        status = label(connection, "", 21f).apply { setTypeface(null, Typeface.BOLD) }; details = label(connection, "")
        stats = label(connection, "", 13f, muted = true)
        batteryWarning = label(connection, "", 13f).apply { setTextColor(Color.rgb(217, 119, 6)) }
        batteryFixBtn = button(connection, t("Fix screen-off stability (Unrestricted battery)", "Ekran kapalı kararlılığını düzelt (Kısıtlanmamış pil)")) {
            runCatching { startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) }
                .onFailure {
                    runCatching { startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.parse("package:$packageName"))) }
                }
        }
        error = label(connection, "", 14f).apply { setTextColor(Color.rgb(239, 108, 92)) }
        action = button(connection, "", primary = true) {
            if (HotspotService.isActive) startService(Intent(this, HotspotService::class.java).setAction("STOP")) else startSharing()
        }
        val transportRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(0, dp(4), 0, dp(4)) }; connection.addView(transportRow)
        button(transportRow, t("Wi-Fi", "Wi-Fi"), selected = draftMode == 0 || draftMode == 3) {
            captureDraft(); draftMode = 0; settings.transportMode = 0; buildScreen()
        }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { rightMargin = dp(3) }
        button(transportRow, if (simple) t("USB Cable", "USB Kablo") else t("USB Direct", "USB Doğrudan"), selected = draftMode == 2) {
            captureDraft(); draftMode = 2; settings.transportMode = 2; buildScreen()
        }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(3); rightMargin = dp(3) }
        if (!simple || draftMode == 1) {
            button(transportRow, t("USB ADB", "USB ADB"), selected = draftMode == 1) {
                captureDraft(); draftMode = 1; settings.transportMode = 1; buildScreen()
            }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(3) }
        }
        if (draftMode == 2) {
            button(connection, t("Open phone USB Tethering settings", "Telefon USB İnternet Paylaşımı ayarlarını aç")) {
                runCatching { startActivity(Intent("android.settings.TETHER_SETTINGS")) }
                    .onFailure {
                        runCatching { startActivity(Intent(Settings.ACTION_WIRELESS_SETTINGS)) }
                            .onFailure { toast(t("Open Settings → Network & internet → Hotspot & tethering → USB tethering.", "Ayarlar → Ağ ve internet → Erişim noktası ve internet paylaşımı → USB internet paylaşımı'nı açın.")) }
                    }
            }
        }
        if (!simple) {
            label(connection, t("Wi-Fi works wirelessly. USB Direct uses native USB Tethering (max speed, zero ADB/debugging). USB ADB works even if your carrier hides USB Tethering.", "Wi-Fi kablosuz çalışır. USB Doğrudan yerel USB paylaşımını kullanır (en yüksek hız, ADB gerekmez). USB ADB, operatör USB paylaşımını gizlese bile çalışır."), 13f, muted = true)
        }
        val adBlockCard = card(home)
        label(adBlockCard, t("Ad & Tracker Blocker (live)", "Reklam ve İzleyici Engelleyici (canlı)"), 18f)
        blockAdsSwitch = Switch(this).apply {
            text = t(
                "Block ads, popups & trackers for all shared devices (${AdBlockFilter.ruleCount}+ ad networks)",
                "Paylaşılan tüm cihazlarda reklam, açılır pencere ve izleyicileri engelle (${AdBlockFilter.ruleCount}+ reklam ağı)"
            )
            setTextColor(foregroundColor)
            isChecked = draftBlockAds
            setOnCheckedChangeListener { _, enabled ->
                draftBlockAds = enabled
                settings.saveBlockAdsOnly(enabled)
                if (HotspotService.isActive) {
                    startService(Intent(this@HotspotActivity, HotspotService::class.java)
                        .setAction("SET_ADBLOCK")
                        .putExtra("block_ads", enabled))
                    toast(if (enabled) t("Ad Blocker enabled live!", "Reklam Engelleyici canlı açıldı!") else t("Ad Blocker disabled live.", "Reklam Engelleyici canlı kapatıldı."))
                }
                updateStatus()
            }
            adBlockCard.addView(this)
        }
        val presetCard = card(home)
        label(presetCard, if (simple) t("Access mode (changes live)", "Erişim modu (anında değişir)") else t("Preset • live hot-swap supported", "Ön ayar • kesintisiz canlı değişim"), 18f)
        val initialPreset = HotspotConfig("DIRECT-FC-$draftName", draftPassword, draftBand, draftStrategy, draftBypass, draftCustomArgs).preset
        preset = spinner(presetCard, arrayOf(
            if (simple) t("Normal (Bypass off)", "Normal (Engel aşma kapalı)") else t("Default", "Varsayılan"),
            if (simple) t("Strong Bypass (OOB)", "Güçlü Engel Aşma (OOB)") else t("Default + DPI Bypass", "Varsayılan + DPI engel aşma"),
            if (simple) t("Smart Auto-Bypass (Recommended)", "Akıllı Otomatik (Önerilen)") else t("Smart Auto-Bypass (OOB on block)", "Akıllı Otomatik Engel Aşma (engelde OOB)"),
            t("Custom", "Özel")
        ), initialPreset)
        if (!simple) {
            label(presetCard, t(
                "You can switch presets live while sharing — no need to disconnect your PC!",
                "Paylaşım açıkken ön ayarı canlı değiştirebilirsiniz — PC bağlantısını kesmenize gerek yok!"
            ), 13f, muted = true)
        }
        applyPresetBtn = button(presetCard, if (HotspotService.isActive) t("Apply live (no disconnect)", "Canlı uygula (bağlantıyı kesmeden)") else t("Save preset", "Ön ayarı kaydet")) {
            applyBypassLiveOrSave()
        }
        if (!simple) {
            button(presetCard, t("Test DPI strategies on my carrier", "Operatörümde DPI yöntemlerini test et")) {
                showStrategyTesterDialog()
            }
        }
        val settingsPage = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = if (page == 1) View.VISIBLE else View.GONE }; root.addView(settingsPage)
        val expCard = card(settingsPage)
        label(expCard, t("Experience & Setup Wizard", "Kullanım Modu ve Kurulum"), 19f)
        val modeRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }; expCard.addView(modeRow)
        button(modeRow, t("Simple Mode", "Basit Mod"), selected = simple) { captureDraft(); settings.simpleMode = true; buildScreen() }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { rightMargin = dp(4) }
        button(modeRow, t("Advanced Mode", "Gelişmiş Mod"), selected = !simple) { captureDraft(); settings.simpleMode = false; buildScreen() }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(4) }
        button(expCard, t("Run setup wizard again", "Kurulum sihirbazını tekrar aç")) { showSetupWizardStep(0) }

        val stabilityCard = card(settingsPage)
        label(stabilityCard, t("Connection Stability", "Bağlantı Stabilizasyonu"), 19f)
        stabilityBoostSwitch = Switch(this).apply {
            text = t("Stability boost • prioritize forwarding & prevent mobile sleep spikes", "Stabilizasyon modu • iletimi önceliklendir ve mobil uyku dalgalanmalarını azalt")
            setTextColor(foregroundColor)
            isChecked = draftStabilityBoost
            stabilityCard.addView(this)
        }
        button(stabilityCard, t("Limit phone background apps (Android Data Saver)", "Telefondaki arka plan uygulamalarını kısıtla (Android Veri Tasarrufu)")) {
            runCatching { startActivity(Intent(Settings.ACTION_IGNORE_BACKGROUND_DATA_RESTRICTIONS_SETTINGS, android.net.Uri.parse("package:$packageName"))) }
                .onFailure {
                    runCatching { startActivity(Intent(Settings.ACTION_DATA_USAGE_SETTINGS)) }
                        .onFailure { toast(t("Open phone Settings → Network & internet → Data Saver.", "Telefon Ayarları → Ağ ve internet → Veri Tasarrufu bölümünü açın.")) }
                }
        }
        label(stabilityCard, t("Turning on Android's system Data Saver while whitelisting FCarriers stops other apps on your phone from stealing bandwidth while sharing.", "Telefonun Android Veri Tasarrufu ayarını açıp FCarriers'e izin vermek, paylaşım sırasında diğer uygulamaların interneti tüketmesini engeller."), 12f, muted = true)

        val hotspot = card(settingsPage)
        label(hotspot, t("Hotspot settings", "Erişim noktası ayarları"), 21f)
        label(hotspot, t("Wi-Fi name • DIRECT-FC- prefix is required", "Wi-Fi adı • DIRECT-FC- öneki zorunludur"))
        name = edit(hotspot, draftName)
        label(hotspot, t("Use 1–22 English letters, numbers, spaces, - or _.", "1–22 İngilizce harf, rakam, boşluk, - veya _ kullanın."), 13f, muted = true)
        label(hotspot, t("Wi-Fi password", "Wi-Fi parolası")); password = edit(hotspot, draftPassword, true)
        label(hotspot, t("8–63 characters (default is an easy 8-char password).", "8–63 karakter (varsayılan olarak kolay 8 haneli parola üretilir)."), 13f, muted = true)
        hotspot.addView(CheckBox(this).apply {
            text = t("Show password", "Parolayı göster"); setTextColor(foregroundColor)
            setOnCheckedChangeListener { _, show -> password.transformationMethod = if (show) null else android.text.method.PasswordTransformationMethod.getInstance() }
        })
        button(hotspot, t("Generate 8-char password (draft)", "8 haneli yeni parola oluştur (taslak)")) { password.setText(HotspotConfig.generateEasyPassword()) }
        label(hotspot, t("Wi-Fi band", "Wi-Fi bandı"))
        band = spinner(hotspot, arrayOf(t("Auto • prefer 5 GHz", "Otomatik • 5 GHz tercih edilir"), t("5 GHz • speed, shorter range", "5 GHz • hız, daha kısa menzil"), t("2.4 GHz • range and compatibility", "2,4 GHz • menzil ve uyumluluk")), draftBand)
        val advExtras = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = if (simple) View.GONE else View.VISIBLE }
        hotspot.addView(advExtras)
        label(advExtras, t("This changes the PC–phone Wi-Fi link, not the cellular data connection.", "Bu ayar mobil veriyi değil, PC–telefon Wi-Fi bağlantısını değiştirir."), 13f, muted = true)
        label(advExtras, t("Internet source (Upstream)", "İnternet kaynağı (Yukarı akış)"))
        upstreamSpinner = spinner(advExtras, arrayOf(
            t("Mobile data • default (recommended)", "Mobil veri • varsayılan (önerilen)"),
            t("Wi-Fi Repeater • share phone's Wi-Fi", "Wi-Fi Tekrarlayıcı • telefonun Wi-Fi'ını paylaş"),
            t("Share active phone VPN • WireGuard / WARP", "Etkin telefon VPN'ini paylaş • WireGuard / WARP")
        ), draftUpstream.coerceIn(0, HotspotConfig.MAX_UPSTREAM))
        label(advExtras, t("Mobile data keeps traffic strictly on cellular. Wi-Fi Repeater extends hotel/dorm Wi-Fi. Phone VPN shares an active VPN running on this phone.", "Mobil veri trafiği yalnızca hücresel ağda tutar. Wi-Fi Tekrarlayıcı otel/yurt Wi-Fi'ını paylaşır. Telefon VPN bu telefonda çalışan VPN'i paylaşır."), 13f, muted = true)
        httpProxySwitch = Switch(this).apply {
            text = t("HTTP/HTTPS & Auto-Proxy (PAC) on port 8080", "8080 portunda HTTP/HTTPS ve Otomatik Proxy (PAC)")
            setTextColor(foregroundColor)
            isChecked = draftHttpProxy
            advExtras.addView(this)
        }
        label(advExtras, t("Lets iPhone, Mac, PlayStation, Switch, and Smart TVs share your connection with zero app installed.", "iPhone, Mac, PlayStation, Switch ve Akıllı TV'lerin hiçbir uygulama kurmadan bağlanmasını sağlar."), 13f, muted = true)
        label(advExtras, t("Low-battery auto-stop guard", "Düşük pil otomatik durdurma koruması"))
        val battIdx = batteryGuardValues.indexOf(draftMinBattery).coerceAtLeast(0)
        batteryGuardSpinner = spinner(advExtras, arrayOf(
            t("Off", "Kapalı"),
            t("Stop at 15% (when unplugged)", "%15'te durdur (şarjda değilken)"),
            t("Stop at 20% (when unplugged)", "%20'de durdur (şarjda değilken)"),
            t("Stop at 25% (when unplugged)", "%25'te durdur (şarjda değilken)")
        ), battIdx)
        label(advExtras, t("Session data cap auto-stop", "Oturum veri sınırı otomatik durdurma"))
        val limitIdx = dataLimitValues.indexOf(draftDataLimitMb).coerceAtLeast(0)
        dataLimitSpinner = spinner(advExtras, arrayOf(
            t("Off (Unlimited)", "Kapalı (Sınırsız)"),
            "1 GB",
            "2 GB",
            "5 GB",
            "10 GB"
        ), limitIdx)
        label(advExtras, t("Auto-stop when idle (Wi-Fi hotspot)", "Boşta kalınca otomatik durdur (Wi-Fi)"))
        val idleIdx = idleTimeoutValues.indexOf(draftIdleMinutes).coerceAtLeast(0)
        idleTimeoutSpinner = spinner(advExtras, arrayOf(
            t("Off", "Kapalı"),
            t("15 minutes with no devices", "Cihaz yokken 15 dakika"),
            t("30 minutes with no devices", "Cihaz yokken 30 dakika"),
            t("60 minutes with no devices", "Cihaz yokken 60 dakika")
        ), idleIdx)
        advExtras.addView(Switch(this).apply {
            text = t("Allow Tasker / MacroDroid automation intents", "Tasker / MacroDroid otomasyon komutlarına izin ver")
            setTextColor(foregroundColor)
            isChecked = settings.allowAutomation
            setOnCheckedChangeListener { _, allowed -> settings.allowAutomation = allowed }
        })
        label(advExtras, t("Actions: io.github.dovecoteescapee.byedpi.ACTION_START / ACTION_STOP / ACTION_TOGGLE (off by default).", "Eylemler: io.github.dovecoteescapee.byedpi.ACTION_START / ACTION_STOP / ACTION_TOGGLE (varsayılan kapalı)."), 12f, muted = true)
        bypass = Switch(this).apply { text = t("Bypass restrictions", "Engelleri aş"); setTextColor(foregroundColor); isChecked = draftBypass; advExtras.addView(this) }
        val advanced = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = if (advancedVisible) View.VISIBLE else View.GONE }
        advExtras.addView(Switch(this).apply {
            text = t("Advanced DPI tuning", "Gelişmiş DPI ayarları"); setTextColor(foregroundColor); isChecked = advancedVisible
            setOnCheckedChangeListener { _, show -> advancedVisible = show; advanced.visibility = if (show) View.VISIBLE else View.GONE }
        }); advExtras.addView(advanced)
        label(advanced, t("Bypass method", "Engel aşma yöntemi"))
        strategy = spinner(advanced, arrayOf(
            t("Disorder", "Sıra bozma"),
            t("Split", "Bölme"),
            t("Direct", "Doğrudan"),
            t("Disorder + TLS split", "Sıra bozma + TLS bölme"),
            t("Split + TLS split", "Bölme + TLS bölme"),
            t("SNI split", "SNI bölme"),
            t("SNI disorder", "SNI sıra bozma"),
            t("Fake packet • TTL 3", "Sahte paket • TTL 3"),
            t("OOB split • tested", "OOB bölme • test edildi"),
            t("Reverse OOB split", "Ters OOB bölme"),
            t("Fake packet • TTL 8", "Sahte paket • TTL 8"),
            t("TLS record split", "TLS kaydı bölme"),
            t("Multiple splits", "Çoklu bölme"),
            t("Smart Auto OOB • bypass only when blocked", "Akıllı Otomatik OOB • yalnızca engelde aş"),
            t("OOB + UDP fake • experimental voice/QUIC", "OOB + UDP sahte • deneysel ses/QUIC"),
            t("Custom ByeDPI CLI flags • power users", "Özel ByeDPI CLI bayrakları • uzman kullanıcılar")
        ), draftStrategy)
        customArgsLabel = label(advanced, t("Custom ByeDPI flags (e.g. --auto torst,ssl_err --oob 1 --tlsrec 1+s)", "Özel ByeDPI bayrakları (örn. --auto torst,ssl_err --oob 1 --tlsrec 1+s)"), 13f)
        customArgs = edit(advanced, draftCustomArgs)
        updateCustomArgsVisibility()
        label(advanced, t("OOB and Smart Auto OOB are recommended when bypass is needed. Do not pass --ip or --port in Custom CLI.", "Engel aşma gerektiğinde OOB ve Akıllı Otomatik OOB önerilir. Özel CLI içinde --ip veya --port kullanmayın."), 13f)
        label(advanced, t("Connection mode", "Bağlantı modu"))
        mode = spinner(advanced, arrayOf(
            t("Wi-Fi hotspot • wireless", "Wi-Fi erişim noktası • kablosuz"),
            t("USB ADB • full TCP + UDP (USB debugging)", "USB ADB • tam TCP + UDP (USB hata ayıklama)"),
            t("USB Direct (No ADB) • native USB Tethering (fastest)", "USB Doğrudan (ADB'siz) • yerel USB paylaşımı (en hızlı)"),
            t("Existing group • diagnostic", "Mevcut grup • tanılama")
        ), draftMode.coerceIn(0, 3))
        label(advanced, t("USB cable mode uses UDP-over-TCP over ADB for full browsing, voice, and gaming while charging. IPv6 is configured on the PC and needs actual cellular support.", "USB kablo modu şarj ederken tam gezinme, ses ve oyun için ADB üzerinden UDP-over-TCP kullanır. IPv6 PC'de ayarlanır ve gerçek mobil ağ desteği gerektirir."), 13f)
        pending = label(root, "", 14f)
        button(settingsPage, t("Save settings", "Ayarları kaydet")) { applyBypassLiveOrSave() }
        button(settingsPage, t("Discard unsaved edits", "Kaydedilmemiş değişiklikleri iptal et")) { loadSaved(); buildScreen() }
        button(settingsPage, t("Reset section to defaults", "Bu bölümü varsayılana dön")) {
            captureDraft(); draftBand = 0; draftStrategy = HotspotConfig.STRATEGY_DIRECT; draftBypass = false; draftCustomArgs = ""; draftMode = 0
            draftUpstream = HotspotConfig.UPSTREAM_CELLULAR; draftHttpProxy = true; draftMinBattery = 0; draftDataLimitMb = 0; draftIdleMinutes = 0; draftStabilityBoost = true; draftBlockAds = false
            buildScreen()
        }
        val profilesCard = card(settingsPage)
        label(profilesCard, t("Profiles & Backup (Import / Export)", "Profiller ve Yedekleme"), 19f)
        val profRow1 = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }; profilesCard.addView(profRow1)
        button(profRow1, t("Save profile…", "Profil kaydet…")) { showSaveProfileDialog() }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { rightMargin = dp(3) }
        button(profRow1, t("Load profile", "Profil yükle")) { showLoadOrDeleteProfileDialog(delete = false) }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(3) }
        val profRow2 = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }; profilesCard.addView(profRow2)
        button(profRow2, t("Delete profile", "Profil sil")) { showLoadOrDeleteProfileDialog(delete = true) }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { rightMargin = dp(3) }
        button(profRow2, t("Export JSON", "JSON dışa aktar")) { copy("FCarriers Settings", settings.exportJson(includePassword = false)) }.layoutParams = LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(3) }
        button(profilesCard, t("Import JSON…", "JSON içe aktar…")) { showImportJsonDialog() }

        val appearance = card(settingsPage)
        label(appearance, t("Appearance • applies immediately", "Görünüm • hemen uygulanır"), 19f)
        val theme = spinner(appearance, arrayOf(t("System theme", "Sistem teması"), t("Light", "Açık"), t("Dark", "Koyu")), settings.theme)
        theme.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onNothingSelected(parent: AdapterView<*>?) = Unit
            override fun onItemSelected(parent: AdapterView<*>?, view: View?, position: Int, id: Long) {
                if (position != settings.theme) { captureDraft(); settings.theme = position; buildScreen() }
            }
        }
        val resetCard = card(settingsPage)
        label(resetCard, t("Reset Everything", "Her Şeyi Sıfırla"), 18f)
        button(resetCard, t("Reset all settings to defaults…", "Tüm ayarları sıfırla…")) { confirmFactoryReset() }
        val helpPage = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = if (page == 2) View.VISIBLE else View.GONE }; root.addView(helpPage)
        val help = card(helpPage)
        label(help, t("How FCarriers works", "FCarriers nasıl çalışır"), 21f)
        label(help, t("The phone opens cellular TCP/UDP connections for PC traffic. The Windows app creates a temporary network adapter and sends supported app traffic to this phone. No remote VPN server is used. Stop the PC client before joining GSBWIFI or eduroam.", "Telefon, PC trafiği için mobil ağda TCP/UDP bağlantıları açar. Windows uygulaması geçici bir ağ bağdaştırıcısı oluşturur ve desteklenen uygulama trafiğini bu telefona gönderir. Uzak VPN sunucusu kullanılmaz. GSBWIFI veya eduroam'a bağlanmadan önce PC istemcisini durdurun."))
        label(help, t("1. Enable mobile data and Wi-Fi.\n2. Start this hotspot.\n3. Join the displayed Wi-Fi on the PC (or click Join Wi-Fi… once to save it for automatic connection).\n4. Open FCarriers on the PC and click Connect.\n5. Use Check internet on the PC to verify.", "1. Mobil veriyi ve Wi-Fi'ı açın.\n2. Bu erişim noktasını başlatın.\n3. PC'den gösterilen Wi-Fi'a bağlanın (veya otomatik bağlantı için bir kez Wi-Fi'a katıl…'a tıklayın).\n4. PC'de FCarriers'i açıp Bağlan'a tıklayın.\n5. Doğrulamak için PC'de İnterneti kontrol et'i kullanın."))
        label(help, t("Other devices (iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, Smart TVs) can join this Wi-Fi network without installing any app by using HTTP Proxy 192.168.49.1:8080, Auto-Proxy URL http://192.168.49.1:8080/proxy.pac, or SOCKS5 192.168.49.1:1080.", "Diğer cihazlar (iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, Akıllı TV'ler) hiçbir uygulama kurmadan bu Wi-Fi ağına katılıp HTTP Proxy 192.168.49.1:8080, Otomatik Proxy adresi http://192.168.49.1:8080/proxy.pac veya SOCKS5 192.168.49.1:1080 kullanabilir."))
        val diagnosticCard = card(helpPage)
        label(diagnosticCard, t("Diagnostics", "Tanılama"), 19f); diagnostics = label(diagnosticCard, "", 13f)
        button(diagnosticCard, t("Copy redacted diagnostics", "Gizli bilgiler çıkarılmış tanılamayı kopyala")) { copy(t("Diagnostics", "Tanılama"), diagnosticReport()) }
        button(diagnosticCard, t("Open battery optimization settings", "Pil optimizasyonu ayarlarını aç")) {
            runCatching { startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) }
                .onFailure { startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.parse("package:$packageName"))) }
        }
        button(diagnosticCard, t("Open app permissions / battery settings", "Uygulama izinlerini / pil ayarlarını aç")) { startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.parse("package:$packageName"))) }
        button(diagnosticCard, t("Check for updates (GitHub Releases)", "Güncellemeleri kontrol et (GitHub Sürümleri)")) {
            runCatching {
                startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse("https://github.com/mazejk/FCarriers/releases")))
            }.onFailure {
                toast(t("Open https://github.com/mazejk/FCarriers/releases in your browser.", "Tarayıcınızda https://github.com/mazejk/FCarriers/releases adresini açın."))
            }
        }
        label(diagnosticCard, "FCarriers v${BuildConfig.VERSION_NAME} • Author: mazejk", 13f)
        button(home, t("Show Wi-Fi QR code", "Wi-Fi QR kodunu göster")) { showWifiQrDialog() }
        button(home, t("Other devices (iPhone / Mac / Console)", "Diğer cihazlar (iPhone / Mac / Konsol)")) { showOtherDevicesDialog() }
        button(home, t("Copy current Wi-Fi password", "Mevcut Wi-Fi parolasını kopyala")) {
            copy(t("Hotspot password", "Erişim noktası parolası"), if (HotspotService.isActive) HotspotService.hotspotPassword.ifEmpty { settings.password } else settings.password, true)
        }
        if (!simple) {
            button(home, t("Copy PC setup • no password", "PC kurulumunu kopyala • parola içermez")) {
                copy("FCarriers", JSONObject().put("ssid", if (HotspotService.isActive) HotspotService.hotspotName else settings.name)
                    .put("phoneAddress", HotspotService.proxyAddress.ifEmpty { "192.168.49.1" }).put("port", 1080).toString())
            }
        }
        preset.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onNothingSelected(parent: AdapterView<*>?) = Unit
            override fun onItemSelected(parent: AdapterView<*>?, view: View?, position: Int, id: Long) {
                if (position == preset.selectedItemPosition && position != draft().preset) choosePreset(position)
            }
        }
        bypass.setOnCheckedChangeListener { _, _ -> preset.setSelection(draft().preset); updateStatus() }
        strategy.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onNothingSelected(parent: AdapterView<*>?) = Unit
            override fun onItemSelected(parent: AdapterView<*>?, view: View?, position: Int, id: Long) {
                updateCustomArgsVisibility()
                preset.setSelection(draft().preset)
                updateStatus()
            }
        }
        lastDiagnosticsText = ""
        scroll = ScrollView(this).apply { addView(root) }; setContentView(scroll); updateStatus()
    }
    private fun updateStatus() {
        HotspotService.refreshStats()
        val session = HotspotService.sessionState
        status.text = HotspotText.phase(settings.language, session.phase)
        action.text = if (HotspotService.isActive) t("Stop sharing", "Paylaşımı durdur")
            else if (draftMode == 2) t("Start USB Direct sharing", "USB Doğrudan paylaşımı başlat")
            else if (draftMode == 1) t("Start USB ADB sharing", "USB ADB paylaşımını başlat")
            else t("Start hotspot", "Erişim noktasını başlat")
        action.isEnabled = session.phase != SessionPhase.STOPPING
        if (::applyPresetBtn.isInitialized) {
            applyPresetBtn.text = if (HotspotService.isActive) t("Apply live (no disconnect)", "Canlı uygula (bağlantıyı kesmeden)")
                else t("Save preset", "Ön ayarı kaydet")
        }
        details.text = if (HotspotService.isActive) {
            when {
                HotspotService.isUsbMode -> t("USB ADB ready (TCP + UDP on localhost:1080)\nConnect your USB cable to the PC and choose USB Cable (ADB) in FCarriers.", "USB ADB hazır (localhost:1080 üzerinde TCP + UDP)\nUSB kablosunu PC'ye takın ve FCarriers'te USB Kablo (ADB) seçip Bağlan'a tıklayın.")
                HotspotService.isUsbRndisMode -> t("USB Direct ready on ${HotspotService.proxyAddress}:1080\nSelect USB Direct (No ADB) in FCarriers on Windows and click Connect.", "USB Doğrudan ${HotspotService.proxyAddress}:1080 üzerinde hazır\nWindows'ta FCarriers içinde USB Doğrudan (ADB'siz) seçip Bağlan'a tıklayın.")
                else -> "${HotspotService.hotspotName}\n" + t("Join this network on the PC, then click Connect there.", "PC'den bu ağa bağlanın, ardından orada Bağlan'a tıklayın.")
            }
        } else if (draftMode == 2) {
            t("USB Direct (No ADB): plug in USB, enable Android USB Tethering, tap Start here, then choose USB Direct on Windows.", "USB Doğrudan (ADB'siz): USB'yi takın, Android USB İnternet Paylaşımı'nı açın, buradan Başlat'a dokunun ve Windows'ta USB Doğrudan'ı seçin.")
        } else if (draftMode == 1) {
            t("USB ADB mode: enable USB debugging, start sharing here, then connect in USB Cable (ADB) mode on the PC.", "USB ADB modu: USB hata ayıklamayı açın, buradan paylaşımı başlatın ve PC'de USB Kablo (ADB) modunda bağlanın.")
        } else t("Start sharing, join its Wi-Fi on the PC, then connect in the Windows app.", "Paylaşımı başlatın, PC'den Wi-Fi ağına katılın ve Windows uygulamasından bağlanın.")
        if (HotspotService.isActive) {
            val linkText = when {
                HotspotService.isUsbMode -> "USB ADB (TCP + UDP)"
                HotspotService.isUsbRndisMode -> "USB Direct (${HotspotService.proxyAddress})"
                else -> {
                    val freqText = if (HotspotService.actualFrequency > 0) "${HotspotService.actualFrequency} MHz" else t("pending", "bekleniyor")
                    val names = HotspotService.connectedClientNames
                    val namesSuffix = if (names.isNotEmpty()) " (${names.joinToString(", ")})" else ""
                    t("Devices: ${HotspotService.connectedClients}$namesSuffix • Band: $freqText", "Cihaz: ${HotspotService.connectedClients}$namesSuffix • Bant: $freqText")
                }
            }
            val bypassLabel = if (HotspotService.liveBypassEnabled) {
                val pName = profiles[HotspotService.liveStrategy.coerceIn(0, profiles.lastIndex)]
                t("Bypass: $pName", "Engel Aşma: $pName")
            } else {
                t("Direct", "Doğrudan")
            }
            val speedText = if (HotspotService.isUsbMode) {
                "↓ ${HotspotConfig.formatBytes(HotspotService.currentRxBps)}/s ↑ ${HotspotConfig.formatBytes(HotspotService.currentTxBps)}/s"
            } else {
                "⚡ ${HotspotConfig.formatBytes(HotspotService.currentTotalBps)}/s"
            }
            val uptimePart = if (HotspotService.sessionStartMs > 0L) {
                val sec = ((SystemClock.elapsedRealtime() - HotspotService.sessionStartMs) / 1000L).coerceAtLeast(0L)
                String.format(java.util.Locale.US, " • %02d:%02d:%02d", sec / 3600L, (sec % 3600L) / 60L, sec % 60L)
            } else ""
            val adBlockPart = if (HotspotService.liveBlockAds) {
                t(" • Ads blocked: ${HotspotService.blockedAdsCount}", " • Engellenen reklam: ${HotspotService.blockedAdsCount}")
            } else ""
            stats.visibility = View.VISIBLE
            stats.text = "$linkText • $bypassLabel$adBlockPart\n$speedText • " + t(
                "Total: ${HotspotConfig.formatBytes(HotspotService.effectiveSessionBytes)}$uptimePart",
                "Toplam: ${HotspotConfig.formatBytes(HotspotService.effectiveSessionBytes)}$uptimePart"
            )
        } else {
            stats.visibility = View.GONE
        }
        if (isBatteryOptimized()) {
            batteryWarning.visibility = View.VISIBLE
            batteryFixBtn.visibility = View.VISIBLE
            batteryWarning.text = t(
                "Battery optimization is enabled for FCarriers. Set Battery to Unrestricted to prevent screen-off drops.",
                "FCarriers için pil optimizasyonu açık. Ekran kapalıyken kopmaları önlemek için Pil'i Kısıtlanmamış yapın."
            )
        } else {
            batteryWarning.visibility = View.GONE
            batteryFixBtn.visibility = View.GONE
        }
        if (session.error.isNotEmpty()) error.text = "[${session.error}] ${HotspotText.error(settings.language, session.error)}"
        else if (!HotspotService.isActive) error.text = ""
        val saved = settings.config
        pending.text = when {
            draft() != saved -> t("Unsaved edits • Save stages them for the next start.", "Kaydedilmemiş değişiklikler • Kaydet, sonraki başlatma için hazırlar.")
            HotspotService.isActive && HotspotService.appliedConfig != saved -> t("Saved • pending restart. Current sharing still uses previous settings.", "Kaydedildi • yeniden başlatma bekleniyor. Mevcut paylaşım önceki ayarları kullanıyor.")
            else -> t("Connection settings apply on hotspot start. Language and appearance change immediately.", "Bağlantı ayarları erişim noktası başlatılırken uygulanır. Dil ve görünüm hemen değişir.")
        }
        val report = diagnosticReport()
        if (report != lastDiagnosticsText) {
            diagnostics.text = report
            lastDiagnosticsText = report
        }
    }
    private fun diagnosticReport(): String {
        val session = HotspotService.sessionState
        val frequency = HotspotService.actualFrequency
        return "FCarriers v${BuildConfig.VERSION_NAME} (Author: mazejk)\n${HotspotText.phase(settings.language, session.phase)}\n" +
            t("Actual Wi-Fi frequency: ", "Gerçek Wi-Fi frekansı: ") + (if (frequency > 0) "$frequency MHz" else t("unknown", "bilinmiyor")) + "\n" +
            t("Upstream source: ", "İnternet kaynağı: ") + when (HotspotService.activeUpstream) {
                HotspotConfig.UPSTREAM_WIFI -> t("Wi-Fi Repeater", "Wi-Fi Tekrarlayıcı")
                HotspotConfig.UPSTREAM_SYSTEM_VPN -> t("Phone Active VPN / Default", "Etkin Telefon VPN / Varsayılan")
                else -> t("Mobile data", "Mobil veri")
            } + "\n" +
            t("HTTP/PAC proxy: ", "HTTP/PAC proxy: ") + (HotspotService.httpProxyAddress.ifEmpty { t("off", "kapalı") }) + "\n" +
            t("Connected devices: ", "Bağlı cihazlar: ") + "${HotspotService.connectedClients}\n" +
            t("Battery unrestricted: ", "Pil kısıtlamasız: ") + (if (!isBatteryOptimized()) t("yes", "evet") else t("no", "hayır")) + "\n" +
            t("Cellular IPv6 address detected (reachability not verified): ", "Mobil IPv6 adresi algılandı (erişilebilirlik doğrulanmadı): ") +
            (if (HotspotService.mobileIpv6Available) t("yes", "evet") else t("no", "hayır")) + "\n" +
            t("Carrier accounting: unverified", "Operatör kota hesaplaması: doğrulanmadı") + "\n" +
            (if (session.error.isNotEmpty()) "[${session.error}] ${HotspotText.error(settings.language, session.error)}\n${session.technical}\n" else "") +
            t("Recent events (stable codes):\n", "Son olaylar (sabit kodlar):\n") + HotspotService.recentEvents()
    }
    private fun toast(value: String) = Toast.makeText(this, value, Toast.LENGTH_LONG).show()
    private fun copy(title: String, value: String, sensitive: Boolean = false) {
        val clip = ClipData.newPlainText(title, value)
        if (sensitive && Build.VERSION.SDK_INT >= 33) clip.description.extras = PersistableBundle().apply { putBoolean(ClipDescription.EXTRA_IS_SENSITIVE, true) }
        getSystemService(ClipboardManager::class.java).setPrimaryClip(clip); toast(t("Copied", "Kopyalandı"))
    }
    private fun saveSettings(): Boolean {
        name.error = null; password.error = null; customArgs.error = null
        try {
            settings.save(draft())
            settings.transportMode = mode.selectedItemPosition
            captureDraft()
            updateStatus()
            return true
        }
        catch (e: IllegalArgumentException) {
            val message = when (e.message) {
                "NAME" -> t("Use 1–22 English letters, numbers, spaces, - or _.", "1–22 İngilizce harf, rakam, boşluk, - veya _ kullanın.")
                "PASSWORD" -> t("Use 8–63 printable English characters.", "8–63 yazdırılabilir İngilizce karakter kullanın.")
                "CUSTOM_ARGS" -> t("Enter valid ByeDPI flags starting with - (do not use --ip, --port, or --protect-path).", "- ile başlayan geçerli ByeDPI bayrakları girin (--ip, --port veya --protect-path kullanmayın).")
                else -> t("Check the selected options.", "Seçili seçenekleri kontrol edin.")
            }
            page = 1
            if (e.message == "CUSTOM_ARGS") advancedVisible = true
            captureDraft(); buildScreen()
            val field = when (e.message) {
                "PASSWORD" -> password
                "CUSTOM_ARGS" -> customArgs
                else -> name
            }
            field.error = message; field.requestFocus(); toast(message); return false
        }
    }
    private fun startSharing() {
        if (!saveSettings()) return
        val wifiPermission = if (Build.VERSION.SDK_INT >= 33) Manifest.permission.NEARBY_WIFI_DEVICES else Manifest.permission.ACCESS_FINE_LOCATION
        val required = mutableListOf<String>()
        if (mode.selectedItemPosition != 1 && mode.selectedItemPosition != 2) {
            required += wifiPermission
            if (Build.VERSION.SDK_INT < 33) required += Manifest.permission.ACCESS_COARSE_LOCATION
        }
        val permissionsPrefs = getSharedPreferences("hotspot", MODE_PRIVATE)
        if (Build.VERSION.SDK_INT >= 33 && !permissionsPrefs.getBoolean("notificationsAsked", false)) required += Manifest.permission.POST_NOTIFICATIONS
        val missing = required.filter { checkSelfPermission(it) != PackageManager.PERMISSION_GRANTED }
        if (missing.isNotEmpty()) {
            AlertDialog.Builder(this).setTitle(t("Sharing permissions", "Paylaşım izinleri"))
                .setMessage(t("Nearby Wi-Fi creates the local hotspot. Notifications show sharing state and a Stop action. Denying notifications does not block sharing.", "Yakındaki Wi-Fi yerel erişim noktasını oluşturur. Bildirimler paylaşım durumunu ve Durdur eylemini gösterir. Bildirim iznini reddetmek paylaşımı engellemez."))
                .setPositiveButton(t("Continue", "Devam et")) { _, _ -> requestPermissions(missing.toTypedArray(), 7) }
                .setNegativeButton(t("Cancel", "İptal"), null).show(); return
        }
        launchService()
    }
    private fun launchService() {
        try {
            startForegroundService(Intent(this, HotspotService::class.java).setAction("START")
                .putExtra("usb", mode.selectedItemPosition == 1)
                .putExtra("usb_rndis", mode.selectedItemPosition == 2)
                .putExtra("borrow_group", mode.selectedItemPosition == 3)
                .putExtra("strategy", if (bypass.isChecked) strategy.selectedItemPosition else HotspotConfig.STRATEGY_DIRECT)
                .putExtra("bypass", bypass.isChecked)
                .putExtra("custom_args", customArgs.text.toString().trim())
                .putExtra("upstream", upstreamSpinner.selectedItemPosition)
                .putExtra("http_proxy", httpProxySwitch.isChecked)
                .putExtra("min_battery", batteryGuardValues.getOrElse(batteryGuardSpinner.selectedItemPosition) { 0 })
                .putExtra("data_limit_mb", dataLimitValues.getOrElse(dataLimitSpinner.selectedItemPosition) { 0 })
                .putExtra("idle_timeout_min", idleTimeoutValues.getOrElse(idleTimeoutSpinner.selectedItemPosition) { 0 })
                .putExtra("stability_boost", stabilityBoostSwitch.isChecked)
                .putExtra("block_ads", if (::blockAdsSwitch.isInitialized) blockAdsSwitch.isChecked else draftBlockAds)
                .putExtra("test_udp", BuildConfig.DEBUG && intent.getBooleanExtra("test_udp", false)))
        } catch (e: Exception) { error.text = HotspotText.error(settings.language, "ENGINE_START"); toast(error.text.toString()) }
    }
    override fun onRequestPermissionsResult(code: Int, permissions: Array<out String>, results: IntArray) {
        super.onRequestPermissionsResult(code, permissions, results)
        if (code != 7) return
        if (permissions.contains(Manifest.permission.POST_NOTIFICATIONS)) getSharedPreferences("hotspot", MODE_PRIVATE).edit().putBoolean("notificationsAsked", true).apply()
        val wifi = if (Build.VERSION.SDK_INT >= 33) Manifest.permission.NEARBY_WIFI_DEVICES else Manifest.permission.ACCESS_FINE_LOCATION
        if (mode.selectedItemPosition == 1 || mode.selectedItemPosition == 2 || checkSelfPermission(wifi) == PackageManager.PERMISSION_GRANTED) launchService()
        else { error.text = HotspotText.error(settings.language, "WIFI_PERMISSION"); toast(error.text.toString()) }
    }
    override fun onSaveInstanceState(outState: Bundle) {
        captureDraft(); outState.putInt("page", page)
        outState.putString("draftName", draftName); outState.putString("draftPassword", draftPassword)
        outState.putInt("draftBand", draftBand); outState.putInt("draftStrategy", draftStrategy)
        outState.putBoolean("draftBypass", draftBypass); outState.putString("draftCustomArgs", draftCustomArgs)
        outState.putInt("draftMode", draftMode)
        outState.putInt("draftUpstream", draftUpstream); outState.putBoolean("draftHttpProxy", draftHttpProxy)
        outState.putInt("draftMinBattery", draftMinBattery); outState.putInt("draftDataLimitMb", draftDataLimitMb)
        outState.putInt("draftIdleMinutes", draftIdleMinutes)
        outState.putBoolean("draftStabilityBoost", draftStabilityBoost)
        outState.putBoolean("draftBlockAds", draftBlockAds)
        super.onSaveInstanceState(outState)
    }
    override fun onResume() { super.onResume(); handler.post(refresh) }
    override fun onPause() { handler.removeCallbacks(refresh); super.onPause() }
    override fun onDestroy() {
        runCatching { strategyProgressDialog?.dismiss() }
        strategyProgressDialog = null
        uiScope.cancel()
        super.onDestroy()
    }
}
