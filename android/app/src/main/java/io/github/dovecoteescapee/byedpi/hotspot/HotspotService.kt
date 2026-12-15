package io.github.dovecoteescapee.byedpi.hotspot

import android.Manifest
import android.annotation.SuppressLint
import android.app.*
import android.content.*
import android.content.pm.PackageManager
import android.net.*
import android.net.wifi.WifiManager
import android.net.wifi.p2p.*
import android.os.*
import android.util.Log
import androidx.lifecycle.LifecycleService
import androidx.lifecycle.lifecycleScope
import io.github.dovecoteescapee.byedpi.BuildConfig
import io.github.dovecoteescapee.byedpi.R
import io.github.dovecoteescapee.byedpi.core.ByeDpiProxy
import io.github.dovecoteescapee.byedpi.core.ByeDpiProxyCmdPreferences
import kotlinx.coroutines.*
import kotlinx.coroutines.sync.withLock

class HotspotService : LifecycleService() {
    companion object {
        @Volatile var status = "Stopped"
        @Volatile var isActive = false
        @Volatile var hotspotName = "DIRECT-FC-FCarriers"
        @Volatile var hotspotPassword = ""
        @Volatile var proxyAddress = ""
        @Volatile var httpProxyAddress = ""
        @Volatile var activeUpstream = HotspotConfig.UPSTREAM_CELLULAR
        @Volatile var mobileIpv6Available = false
        @Volatile var sessionState = SessionState()
        @Volatile var appliedConfig: HotspotConfig? = null
        @Volatile var actualFrequency = 0
        @Volatile var connectedClients = 0
        @Volatile var connectedClientNames: List<String> = emptyList()
        @Volatile var isUsbMode = false
        @Volatile var isUsbRndisMode = false
        @Volatile var sessionStartMs = 0L
        @Volatile var sessionRxBytes = 0L
        @Volatile var sessionTxBytes = 0L
        @Volatile var effectiveSessionBytes = 0L
        @Volatile var currentRxBps = 0L
        @Volatile var currentTxBps = 0L
        @Volatile var currentTotalBps = 0L
        @Volatile var liveBypassEnabled = false
        @Volatile var liveStrategy = HotspotConfig.STRATEGY_DIRECT
        @Volatile var liveBlockAds = false
        @Volatile var blockedAdsCount = 0L
        @Volatile private var activeEngineRef: ByeDpiProxy? = null
        private val httpBlockedAds = java.util.concurrent.atomic.AtomicLong(0L)
        @Volatile private var baseRxBytes = -1L
        @Volatile private var baseTxBytes = -1L
        @Volatile private var lastSampleMs = 0L
        @Volatile private var lastSampleRx = 0L
        @Volatile private var lastSampleTx = 0L
        private val events = java.util.ArrayDeque<String>()
        @Synchronized fun recentEvents(): String = events.joinToString("\n")
        @Synchronized private fun record(value: String) {
            if (events.size >= 30) events.removeFirst()
            events.addLast("${java.text.SimpleDateFormat("HH:mm:ss", java.util.Locale.ROOT).format(java.util.Date())} $value")
        }
        fun refreshStats() {
            if (!isActive || baseRxBytes < 0L || baseTxBytes < 0L) {
                currentRxBps = 0L; currentTxBps = 0L; currentTotalBps = 0L
                return
            }
            val nativeAds = runCatching { activeEngineRef?.getBlockedAdsCount() ?: 0L }.getOrDefault(0L)
            blockedAdsCount = httpBlockedAds.get() + nativeAds
            val uid = Process.myUid()
            val rx = TrafficStats.getUidRxBytes(uid)
            val tx = TrafficStats.getUidTxBytes(uid)
            val nextRx = if (rx >= baseRxBytes) rx - baseRxBytes else sessionRxBytes
            val nextTx = if (tx >= baseTxBytes) tx - baseTxBytes else sessionTxBytes
            sessionRxBytes = nextRx
            sessionTxBytes = nextTx
            effectiveSessionBytes = if (isUsbMode) (nextRx + nextTx) else (nextRx + nextTx) / 2L

            val now = SystemClock.elapsedRealtime()
            val dtMs = now - lastSampleMs
            if (lastSampleMs > 0L && dtMs >= 400L) {
                val dRx = (nextRx - lastSampleRx).coerceAtLeast(0L)
                val dTx = (nextTx - lastSampleTx).coerceAtLeast(0L)
                if (isUsbMode) {
                    currentRxBps = (dRx * 1000L) / dtMs
                    currentTxBps = (dTx * 1000L) / dtMs
                    currentTotalBps = currentRxBps + currentTxBps
                } else {
                    val totalDelta = (dRx + dTx) / 2L
                    currentTotalBps = (totalDelta * 1000L) / dtMs
                    currentRxBps = (dRx * 500L) / dtMs
                    currentTxBps = (dTx * 500L) / dtMs
                }
                lastSampleMs = now
                lastSampleRx = nextRx
                lastSampleTx = nextTx
            } else if (lastSampleMs == 0L) {
                lastSampleMs = now
                lastSampleRx = nextRx
                lastSampleTx = nextTx
            }
        }
        private const val PORT = 1080
        private const val HTTP_PORT = HotspotConfig.HTTP_PROXY_PORT
        private const val USB_BACKEND_PORT = 1081
        private const val MOBILE_HANDOFF_GRACE_MS = 8000L
        private const val GUARD_CHECK_MS = 2000L
        private const val NOTIF_REFRESH_MS = 4000L
    }
    private data class PendingHotSwap(val strategy: Int, val bypass: Boolean, val customArgs: String)
    private val main = Handler(Looper.getMainLooper())
    private lateinit var connectivity: ConnectivityManager
    private var callback: ConnectivityManager.NetworkCallback? = null
    @Volatile private var network: Network? = null
    private var mobileLostTask: Runnable? = null
    private var defaultUpstreamTimeoutTask: Runnable? = null
    private var guardTask: Runnable? = null
    private var notifTask: Runnable? = null
    private var p2p: WifiP2pManager? = null
    private var channel: WifiP2pManager.Channel? = null
    private var ownsGroup = false
    private var groupRequested = false
    private var proxy: ByeDpiProxy? = null
    private var usbRelay: UotUsbRelay? = null
    private var httpBridge: HttpProxyBridge? = null
    private var worker: Job? = null
    private var keepAliveJob: Job? = null
    @Volatile private var active = false
    private var stopping = false
    @Volatile private var hotSwapping = false
    private var pendingHotSwap: PendingHotSwap? = null
    @Volatile private var epoch = 0
    private var usb = false
    private var usbRndis = false
    private var usbRndisIfaceName = ""
    private var usbRndisMissingStreak = 0
    private var borrowGroup = false
    private var strategy = HotspotConfig.STRATEGY_DIRECT
    private var lastBypassStrategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB
    private var bypass = false
    private var customArgs = ""
    @Volatile private var upstream = HotspotConfig.UPSTREAM_CELLULAR
    private var enableHttpProxy = true
    private var minBatteryPercent = 0
    private var dataLimitMb = 0
    private var idleTimeoutMinutes = 0
    private var stabilityBoost = true
    private var blockAds = false
    private var idleSinceMs = 0L
    private var testUdp = false
    private var password = ""
    private var cpuLock: PowerManager.WakeLock? = null
    private var wifiLock: WifiManager.WifiLock? = null

    private fun report(text: String) {
        status = text
        // Never write the generated hotspot password to logcat.
        Log.i("AkisLinkHotspot", text.substringBefore("Password:"))
    }
    private fun transition(phase: SessionPhase, error: String = "", technical: String = "") {
        sessionState = SessionState(phase, error, technical)
        record("${phase.name}${if (error.isEmpty()) "" else " [$error]"}")
        foreground()
        HotspotTileService.requestRefresh(this)
    }
    private fun cancelMobileLostGrace() {
        mobileLostTask?.let { main.removeCallbacks(it) }
        mobileLostTask = null
    }
    private fun cancelDefaultUpstreamTimeout() {
        defaultUpstreamTimeoutTask?.let { main.removeCallbacks(it) }
        defaultUpstreamTimeoutTask = null
    }
    private fun stopSafetyGuards() {
        guardTask?.let { main.removeCallbacks(it) }
        guardTask = null
    }
    private fun stopNotifRefresher() {
        notifTask?.let { main.removeCallbacks(it) }
        notifTask = null
    }
    private fun startNotifRefresher(session: Int) {
        stopNotifRefresher()
        val task = object : Runnable {
            override fun run() {
                if (!active || stopping || session != epoch) return
                if (sessionState.phase == SessionPhase.READY) {
                    refreshStats()
                    if (!usb && !usbRndis) refreshGroupClients(session)
                    foreground()
                }
                main.postDelayed(this, NOTIF_REFRESH_MS)
            }
        }
        notifTask = task
        main.postDelayed(task, NOTIF_REFRESH_MS)
    }
    private fun startSafetyGuards(session: Int) {
        stopSafetyGuards()
        idleSinceMs = 0L
        usbRndisMissingStreak = 0
        if (minBatteryPercent <= 0 && dataLimitMb <= 0 && (idleTimeoutMinutes <= 0 || usb || usbRndis) && !usbRndis) return
        val task = object : Runnable {
            override fun run() {
                if (!active || session != epoch) return
                if (usbRndis) {
                    lifecycleScope.launch(Dispatchers.IO) {
                        val live = UsbInterfaceDetector.findActiveUsbTetherInterface()
                        withContext(Dispatchers.Main) {
                            if (!active || session != epoch) return@withContext
                            val currentAddr = proxyAddress
                            if (live == null || (currentAddr.isNotEmpty() && live.ipv4Address != currentAddr)) {
                                usbRndisMissingStreak++
                                if (usbRndisMissingStreak >= 3) {
                                    fail("USB_TETHER_LOST", usbRndisIfaceName)
                                }
                            } else {
                                usbRndisMissingStreak = 0
                            }
                        }
                    }
                }
                if (minBatteryPercent > 0 && !usb && !usbRndis) {
                    val batt = runCatching { registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED)) }.getOrNull()
                    if (batt != null) {
                        val level = batt.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
                        val scale = batt.getIntExtra(BatteryManager.EXTRA_SCALE, 100)
                        val plugged = batt.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0)
                        if (plugged == 0 && level >= 0 && scale > 0) {
                            val pct = (level * 100) / scale
                            if (pct <= minBatteryPercent) {
                                fail("BATTERY_LOW", "$pct% <= $minBatteryPercent%")
                                return
                            }
                        }
                    }
                }
                if (dataLimitMb > 0) {
                    refreshStats()
                    val limitBytes = dataLimitMb.toLong() * 1024L * 1024L
                    if (effectiveSessionBytes >= limitBytes) {
                        fail("DATA_LIMIT", "$dataLimitMb MB")
                        return
                    }
                }
                if (idleTimeoutMinutes > 0 && !usb && !usbRndis) {
                    refreshGroupClients(session)
                    if (connectedClients == 0) {
                        val now = SystemClock.elapsedRealtime()
                        if (idleSinceMs == 0L) idleSinceMs = now
                        else if (now - idleSinceMs >= idleTimeoutMinutes.toLong() * 60_000L) {
                            fail("IDLE_TIMEOUT", "$idleTimeoutMinutes min")
                            return
                        }
                    } else {
                        idleSinceMs = 0L
                    }
                }
                main.postDelayed(this, GUARD_CHECK_MS)
            }
        }
        guardTask = task
        main.postDelayed(task, GUARD_CHECK_MS)
    }
    private val receiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (!active || stopping) return
            when (intent?.action) {
                Intent.ACTION_SCREEN_ON -> {
                    record("SCREEN_ON")
                    val session = epoch
                    if (stabilityBoost && upstream != HotspotConfig.UPSTREAM_WIFI) {
                        // Immediately nudge the cellular modem out of dormant RRC state on screen wake.
                        lifecycleScope.launch(Dispatchers.IO) { sendModemWakePacket() }
                    }
                    if (!usb && !usbRndis && proxy != null) {
                        refreshGroupClients(session)
                    }
                }
                Intent.ACTION_SCREEN_OFF -> {
                    record("SCREEN_OFF")
                }
                WifiP2pManager.WIFI_P2P_CONNECTION_CHANGED_ACTION -> {
                    if (usb || usbRndis || (!ownsGroup && !borrowGroup)) return
                    val session = epoch
                    channel?.let { ch -> p2p?.requestConnectionInfo(ch) { info ->
                        if (active && session == epoch) {
                            if (!info.groupFormed) {
                                if (proxy != null) fail("WIFI_LOST")
                            }
                            else if (proxy == null) inspectGroup(session)
                            else refreshGroupClients(session)
                        }
                    } }
                }
                WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION -> {
                    if (usb || usbRndis || (!ownsGroup && !borrowGroup)) return
                    if (intent.getIntExtra(WifiP2pManager.EXTRA_WIFI_STATE, -1) == WifiP2pManager.WIFI_P2P_STATE_DISABLED) {
                        fail("WIFI_OFF")
                    }
                }
            }
        }
    }
    override fun onCreate() {
        super.onCreate()
        connectivity = getSystemService(ConnectivityManager::class.java)
        val filter = IntentFilter().apply {
            addAction(WifiP2pManager.WIFI_P2P_CONNECTION_CHANGED_ACTION)
            addAction(WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION)
            addAction(Intent.ACTION_SCREEN_ON)
            addAction(Intent.ACTION_SCREEN_OFF)
        }
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(receiver, filter, RECEIVER_NOT_EXPORTED)
        else registerReceiver(receiver, filter)
    }
    override fun onStartCommand(intent: Intent?, flags: Int, id: Int): Int {
        super.onStartCommand(intent, flags, id)
        if (intent?.action == "STOP") { stopSharing(); return START_NOT_STICKY }
        if (intent?.action == "REFRESH_UI") { if (active || stopping) foreground() else stopSelf(); return START_NOT_STICKY }
        if (intent?.action == "HOT_SWAP_BYPASS") {
            if (active && !stopping) {
                val newStrategy = intent.getIntExtra("strategy", strategy).coerceIn(0, HotspotConfig.MAX_STRATEGY)
                val newBypass = intent.getBooleanExtra("bypass", newStrategy != HotspotConfig.STRATEGY_DIRECT)
                val newCustom = intent.getStringExtra("custom_args") ?: customArgs
                if (newBypass && newStrategy != HotspotConfig.STRATEGY_DIRECT) lastBypassStrategy = newStrategy
                if (proxy == null) {
                    strategy = newStrategy
                    bypass = newBypass
                    customArgs = newCustom
                    liveBypassEnabled = newBypass
                    liveStrategy = newStrategy
                    appliedConfig = appliedConfig?.copy(strategy = newStrategy, bypass = newBypass, customArgs = newCustom)
                } else {
                    hotSwapBypassEngine(newStrategy, newBypass, newCustom)
                }
            }
            return START_NOT_STICKY
        }
        if (intent?.action == "TOGGLE_BYPASS") {
            if (active && !stopping) {
                val nextBypass = !bypass
                val nextStrategy = if (nextBypass) {
                    if (strategy != HotspotConfig.STRATEGY_DIRECT) strategy else lastBypassStrategy
                } else {
                    if (strategy != HotspotConfig.STRATEGY_DIRECT) lastBypassStrategy = strategy
                    HotspotConfig.STRATEGY_DIRECT
                }
                runCatching {
                    val settingsStore = HotspotSettings(this)
                    settingsStore.save(settingsStore.config.copy(bypass = nextBypass, strategy = nextStrategy))
                }
                if (proxy == null) {
                    strategy = nextStrategy
                    bypass = nextBypass
                    liveBypassEnabled = nextBypass
                    liveStrategy = nextStrategy
                    appliedConfig = appliedConfig?.copy(strategy = nextStrategy, bypass = nextBypass)
                    foreground()
                } else {
                    hotSwapBypassEngine(nextStrategy, nextBypass, customArgs)
                }
            }
            return START_NOT_STICKY
        }
        if (intent?.action == "SET_ADBLOCK") {
            val enabled = intent.getBooleanExtra("block_ads", false)
            blockAds = enabled
            liveBlockAds = enabled
            runCatching { proxy?.setBlockAds(enabled) }
            appliedConfig = appliedConfig?.copy(blockAds = enabled)
            record(if (enabled) "ADBLOCK_ON" else "ADBLOCK_OFF")
            if (active || stopping) foreground()
            return START_NOT_STICKY
        }
        if (intent?.action != "START") { stopSelf(); return START_NOT_STICKY }
        foreground()
        if (active || stopping) return START_NOT_STICKY
        active = true; isActive = true; pendingHotSwap = null
        val savedConfig = HotspotSettings(this).config
        appliedConfig = savedConfig
        hotspotName = savedConfig.name
        hotspotPassword = savedConfig.password
        mobileIpv6Available = false; actualFrequency = 0; proxyAddress = ""; httpProxyAddress = ""
        connectedClients = 0; connectedClientNames = emptyList()
        sessionRxBytes = 0L; sessionTxBytes = 0L; effectiveSessionBytes = 0L
        currentRxBps = 0L; currentTxBps = 0L; currentTotalBps = 0L
        lastSampleMs = 0L; lastSampleRx = 0L; lastSampleTx = 0L
        sessionStartMs = SystemClock.elapsedRealtime()
        val uid = Process.myUid()
        baseRxBytes = TrafficStats.getUidRxBytes(uid).coerceAtLeast(0L)
        baseTxBytes = TrafficStats.getUidTxBytes(uid).coerceAtLeast(0L)
        val session = ++epoch
        usb = intent.getBooleanExtra("usb", false)
        usbRndis = intent.getBooleanExtra("usb_rndis", false) && !usb
        isUsbMode = usb
        isUsbRndisMode = usbRndis
        usbRndisIfaceName = ""
        borrowGroup = intent.getBooleanExtra("borrow_group", false)
        strategy = intent.getIntExtra("strategy", savedConfig.strategy).coerceIn(0, HotspotConfig.MAX_STRATEGY)
        bypass = intent.getBooleanExtra("bypass", strategy != HotspotConfig.STRATEGY_DIRECT)
        if (bypass && strategy != HotspotConfig.STRATEGY_DIRECT) lastBypassStrategy = strategy
        liveBypassEnabled = bypass
        liveStrategy = strategy
        customArgs = intent.getStringExtra("custom_args") ?: savedConfig.customArgs
        upstream = intent.getIntExtra("upstream", savedConfig.upstream).coerceIn(0, HotspotConfig.MAX_UPSTREAM)
        activeUpstream = upstream
        enableHttpProxy = intent.getBooleanExtra("http_proxy", savedConfig.httpProxy)
        minBatteryPercent = intent.getIntExtra("min_battery", savedConfig.minBatteryPercent).coerceIn(0, 50)
        dataLimitMb = intent.getIntExtra("data_limit_mb", savedConfig.dataLimitMb).coerceIn(0, 1048576)
        idleTimeoutMinutes = intent.getIntExtra("idle_timeout_min", savedConfig.idleTimeoutMinutes).coerceIn(0, 720)
        stabilityBoost = intent.getBooleanExtra("stability_boost", savedConfig.stabilityBoost)
        blockAds = intent.getBooleanExtra("block_ads", savedConfig.blockAds)
        liveBlockAds = blockAds
        httpBlockedAds.set(0L)
        blockedAdsCount = 0L
        testUdp = BuildConfig.DEBUG && intent.getBooleanExtra("test_udp", false)
        report("Waiting for upstream network…")
        transition(SessionPhase.WAIT_MOBILE)
        val unavailableCode = when (upstream) {
            HotspotConfig.UPSTREAM_WIFI -> "UPSTREAM_WIFI_UNAVAILABLE"
            HotspotConfig.UPSTREAM_SYSTEM_VPN -> "UPSTREAM_VPN_UNAVAILABLE"
            else -> "MOBILE_UNAVAILABLE"
        }
        val listener = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(value: Network) {
                main.post {
                    if (!active || session != epoch) return@post
                    cancelMobileLostGrace()
                    cancelDefaultUpstreamTimeout()
                    val previous = network
                    network = value
                    mobileIpv6Available = connectivity.getLinkProperties(value)?.linkAddresses?.any {
                        it.address is java.net.Inet6Address && !it.address.isLinkLocalAddress
                    } == true
                    val runningEngine = proxy
                    if (runningEngine != null) {
                        // Seamless upstream handoff (e.g. 5G <-> 4G or tower switch) without restarting Wi-Fi Direct.
                        if (upstream != HotspotConfig.UPSTREAM_SYSTEM_VPN) {
                            runningEngine.setMobileNetwork(value.networkHandle)
                            usbRelay?.updateMobileNetwork(value)
                        }
                        record("MOBILE_HANDOFF")
                        return@post
                    }
                    if (previous != null) return@post
                    if (usb) startProxy("127.0.0.1", "USB cable sharing (TCP + UDP): localhost:$PORT", session)
                    else if (usbRndis) {
                        val iface = UsbInterfaceDetector.findActiveUsbTetherInterface()
                        if (iface == null) {
                            fail("USB_TETHER_OFF")
                            return@post
                        }
                        usbRndisIfaceName = iface.interfaceName
                        startProxy(iface.ipv4Address, "USB Direct (${iface.interfaceName}): ${iface.ipv4Address}:$PORT", session)
                    }
                    else createGroup(session)
                }
            }
            override fun onLost(value: Network) {
                main.post {
                    if (!active || session != epoch || value != network) return@post
                    network = null
                    if (proxy == null) {
                        fail(if (upstream == HotspotConfig.UPSTREAM_CELLULAR) "MOBILE_LOST" else unavailableCode)
                        return@post
                    }
                    record("MOBILE_INTERRUPTED")
                    cancelMobileLostGrace()
                    val task = Runnable {
                        if (active && session == epoch && network == null) {
                            fail(if (upstream == HotspotConfig.UPSTREAM_CELLULAR) "MOBILE_LOST" else unavailableCode)
                        }
                    }
                    mobileLostTask = task
                    main.postDelayed(task, MOBILE_HANDOFF_GRACE_MS)
                }
            }
            override fun onUnavailable() {
                main.post { if (active && session == epoch) fail(unavailableCode) }
            }
        }
        callback = listener
        try {
            when (upstream) {
                HotspotConfig.UPSTREAM_WIFI -> {
                    val request = NetworkRequest.Builder()
                        .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
                    connectivity.requestNetwork(request, listener, 15000)
                }
                HotspotConfig.UPSTREAM_SYSTEM_VPN -> {
                    connectivity.registerDefaultNetworkCallback(listener)
                    val timeout = Runnable {
                        if (active && session == epoch && network == null) fail(unavailableCode)
                    }
                    defaultUpstreamTimeoutTask = timeout
                    main.postDelayed(timeout, 15000)
                }
                else -> {
                    val request = NetworkRequest.Builder()
                        .addTransportType(NetworkCapabilities.TRANSPORT_CELLULAR)
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                        .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
                    connectivity.requestNetwork(request, listener, 15000)
                }
            }
        } catch (e: Exception) { fail("MOBILE_REQUEST", e.javaClass.simpleName) }
        return START_NOT_STICKY
    }
    private fun foreground() {
        val language = HotspotSettings(this).language
        fun t(en: String, tr: String) = HotspotText.text(language, en, tr)
        if (Build.VERSION.SDK_INT >= 26) getSystemService(NotificationManager::class.java)
            .createNotificationChannel(NotificationChannel("sharing", t("Internet sharing", "İnternet paylaşımı"), NotificationManager.IMPORTANCE_LOW))
        val open = PendingIntent.getActivity(this, 0, Intent(this, HotspotActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, javaClass).setAction("STOP"), PendingIntent.FLAG_IMMUTABLE)
        val builder = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, "sharing") else Notification.Builder(this)
        val ready = active && sessionState.phase == SessionPhase.READY
        val title = if (ready) {
            val adTag = if (blockAds) " • " + t("AdBlock", "Reklamsız") else ""
            "FCarriers • " + (if (bypass) t("Bypass ON", "Engel Aşma AÇIK") else t("Direct", "Doğrudan")) + adTag
        } else {
            "FCarriers"
        }
        val content = if (ready) {
            val speed = "${HotspotConfig.formatBytes(currentTotalBps)}/s"
            val total = HotspotConfig.formatBytes(effectiveSessionBytes)
            val devPart = if (!usb && !usbRndis) " • $connectedClients ${t("dev", "cihaz")}" else ""
            "$speed • $total$devPart"
        } else {
            HotspotText.phase(language, sessionState.phase)
        }
        builder.setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(title)
            .setContentText(content)
            .setContentIntent(open)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .addAction(Notification.Action.Builder(null, t("Stop", "Durdur"), stop).build())
        if (ready) {
            val toggle = PendingIntent.getService(this, 2, Intent(this, javaClass).setAction("TOGGLE_BYPASS"), PendingIntent.FLAG_IMMUTABLE)
            val toggleLabel = if (bypass) t("Bypass OFF", "Engel Aşma Kapat") else t("Bypass ON", "Engel Aşma Aç")
            builder.addAction(Notification.Action.Builder(null, toggleLabel, toggle).build())
        }
        val notification = builder.build()
        if (Build.VERSION.SDK_INT >= 34) startForeground(10, notification,
            android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        else startForeground(10, notification)
    }
    private fun wifiAllowed(): Boolean = if (Build.VERSION.SDK_INT >= 33)
        checkSelfPermission(Manifest.permission.NEARBY_WIFI_DEVICES) == PackageManager.PERMISSION_GRANTED
        else checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED

    @SuppressLint("MissingPermission")
    private fun refreshGroupClients(session: Int) {
        if (!wifiAllowed()) return
        val manager = p2p ?: return
        val ch = channel ?: return
        runCatching {
            manager.requestGroupInfo(ch) { group ->
                if (active && session == epoch && group != null) {
                    val clients = group.clientList
                    connectedClients = clients?.size ?: 0
                    connectedClientNames = clients?.map { it.deviceName.ifBlank { "Device" } } ?: emptyList()
                    if (group.frequency > 0) actualFrequency = group.frequency
                }
            }
        }
    }

    // Lint cannot infer the version-dependent permission check in wifiAllowed.
    @SuppressLint("MissingPermission")
    private fun createGroup(session: Int) {
        if (!wifiAllowed()) return fail("WIFI_PERMISSION")
        try {
            p2p = getSystemService(WifiP2pManager::class.java)
            val manager = p2p ?: return fail("WIFI_UNSUPPORTED")
            channel = manager.initialize(this, main.looper) { if (active && session == epoch) fail("WIFI_SERVICE") }
            val ch = channel ?: return fail("WIFI_INIT")
            manager.requestGroupInfo(ch) { existing ->
                if (!active || session != epoch) return@requestGroupInfo
                if (existing != null) {
                    if (borrowGroup && existing.isGroupOwner) inspectGroup(session)
                    else if (existing.isGroupOwner && existing.networkName == appliedConfig?.name &&
                        existing.passphrase == appliedConfig?.password) {
                        // Recover our retained group after the app process was replaced or killed.
                        ownsGroup = true
                        inspectGroup(session)
                    }
                    else fail("GROUP_CONFLICT")
                    return@requestGroupInfo
                }
                if (borrowGroup) { fail("NO_GROUP"); return@requestGroupInfo }
                val settings = appliedConfig ?: return@requestGroupInfo
                password = settings.password
                hotspotName = settings.name
                hotspotPassword = password
                val selectedBand = when (settings.band) {
                    2 -> WifiP2pConfig.GROUP_OWNER_BAND_2GHZ
                    else -> WifiP2pConfig.GROUP_OWNER_BAND_5GHZ
                }
                requestGroup(session, selectedBand, settings.band == 0)
                main.postDelayed({
                    if (active && session == epoch && proxy == null) fail("GROUP_TIMEOUT")
                }, 20000)
            }
        } catch (e: Exception) { fail("GROUP_CREATE", e.javaClass.simpleName) }
    }
    @SuppressLint("MissingPermission")
    private fun requestGroup(session: Int, selectedBand: Int, allowFallback: Boolean) {
        if (!wifiAllowed()) return fail("WIFI_PERMISSION")
        val manager = p2p ?: return
        val ch = channel ?: return
        report("Starting hotspot…")
        transition(SessionPhase.CREATE_HOTSPOT)
        val listener = object : WifiP2pManager.ActionListener {
            override fun onSuccess() {
                if (!active || session != epoch) { manager.removeGroup(ch, null); return }
                ownsGroup = true
                inspectGroup(session)
            }
            override fun onFailure(reason: Int) {
                if (!active || session != epoch) return
                if (allowFallback) requestGroup(session, WifiP2pConfig.GROUP_OWNER_BAND_AUTO, false)
                else fail("GROUP_BAND", "Wi-Fi Direct code $reason")
            }
        }
        try {
            groupRequested = true
            if (Build.VERSION.SDK_INT >= 29) {
                val config = WifiP2pConfig.Builder().setNetworkName(hotspotName).setPassphrase(password)
                    .setGroupOperatingBand(selectedBand).build()
                manager.createGroup(ch, config, listener)
            } else manager.createGroup(ch, listener)
        } catch (e: Exception) { fail("GROUP_CREATE", e.javaClass.simpleName) }
    }
    @SuppressLint("MissingPermission")
    private fun inspectGroup(session: Int) {
        if (!wifiAllowed()) return fail("WIFI_PERMISSION")
        val manager = p2p ?: return
        val ch = channel ?: return
        manager.requestConnectionInfo(ch) { info ->
            if (!active || session != epoch || !info.groupFormed || !info.isGroupOwner || proxy != null) return@requestConnectionInfo
            val address = info.groupOwnerAddress?.hostAddress ?: return@requestConnectionInfo
            try { manager.requestGroupInfo(ch) { group ->
                if (!active || session != epoch || group == null || proxy != null) return@requestGroupInfo
                hotspotName = group.networkName
                hotspotPassword = group.passphrase ?: password
                actualFrequency = group.frequency
                val clients = group.clientList
                connectedClients = clients?.size ?: 0
                connectedClientNames = clients?.map { it.deviceName.ifBlank { "Device" } } ?: emptyList()
                startProxy(address, "Network: ${group.networkName}\n" +
                    "SOCKS5: $address:$PORT\nTCP + UDP via mobile data", session)
            } } catch (e: SecurityException) { fail("WIFI_PERMISSION") }
        }
    }
    @SuppressLint("WakelockTimeout")
    private fun startProxy(address: String, details: String, session: Int) {
        if (!active || session != epoch || proxy != null) return
        val mobile = network ?: return
        proxyAddress = address
        val engine = ByeDpiProxy()
        proxy = engine
        activeEngineRef = engine
        transition(SessionPhase.START_FORWARDER)
        lifecycleScope.launch {
            try {
                val useDefaultRoute = (upstream == HotspotConfig.UPSTREAM_SYSTEM_VPN)
                engine.setUseDefaultRoute(useDefaultRoute)
                engine.setMobileNetwork(if (useDefaultRoute) 0L else mobile.networkHandle)
                engine.resetBlockedAdsCount()
                engine.setBlockAds(blockAds)
                val enginePort = if (usb) USB_BACKEND_PORT else PORT
                val args = HotspotConfig.buildEngineArgs(address, enginePort, strategy, bypass, customArgs)
                val prepared = ByeDpiProxy.engineLock.withLock {
                    engine.prepareProxy(ByeDpiProxyCmdPreferences(args))
                }
                check(prepared) { "Proxy socket could not be opened" }
                if (usb) {
                    val relay = UotUsbRelay(PORT, "127.0.0.1", USB_BACKEND_PORT, if (useDefaultRoute) null else mobile, useDefaultRoute)
                    relay.start()
                    usbRelay = relay
                }
                if (enableHttpProxy) {
                    runCatching {
                        val bridge = HttpProxyBridge(
                            address, HTTP_PORT, address, PORT,
                            blockAdsProvider = { liveBlockAds },
                            onAdBlocked = {
                                val httpCount = httpBlockedAds.incrementAndGet()
                                val nativeCount = runCatching { proxy?.getBlockedAdsCount() ?: 0L }.getOrDefault(0L)
                                blockedAdsCount = httpCount + nativeCount
                            }
                        )
                        bridge.start()
                        httpBridge = bridge
                        httpProxyAddress = "$address:$HTTP_PORT"
                    }.onFailure {
                        Log.w("AkisLinkHotspot", "HTTP/PAC bridge failed to start: ${it.javaClass.simpleName}")
                        httpProxyAddress = ""
                    }
                }
                cpuLock = getSystemService(PowerManager::class.java)
                    .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "FCarriers:Sharing").apply { acquire() }
                if (!usb && !usbRndis) {
                    val wifiManager = applicationContext.getSystemService(WIFI_SERVICE) as WifiManager
                    wifiLock = wifiManager.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "FCarriers:WiFi")
                        .apply { acquire() }
                }
                worker = lifecycleScope.launch(Dispatchers.IO) {
                    if (stabilityBoost) runCatching { Process.setThreadPriority(Process.THREAD_PRIORITY_DISPLAY) }
                    val code = engine.runPreparedProxy()
                    withContext(Dispatchers.Main) {
                        if (active && session == epoch && !hotSwapping) fail("ENGINE_EXIT", "Engine exit $code")
                    }
                }
                startRadioKeepAlive(session)
                startSafetyGuards(session)
                startNotifRefresher(session)
                val profileName = HotspotActivity.profiles[strategy.coerceIn(0, HotspotActivity.profiles.lastIndex)]
                report("Sharing\n$details\nBypass: ${if (bypass) profileName else "Direct"}")
                transition(SessionPhase.READY)
                if (testUdp) lifecycleScope.launch(Dispatchers.IO) {
                    delay(200)
                    val result = runCatching { ProxyProbe.main(arrayOf(address, "$PORT")) }
                        .fold({ "PASS SOCKS5 UDP and cellular DNS" }, { "FAIL UDP: ${it.message}" })
                    filesDir.resolve("udp-test.txt").writeText(result)
                    Log.i("AkisLinkHotspot", result)
                }
            } catch (e: Exception) { fail("ENGINE_START", e.javaClass.simpleName) }
        }
    }
    private fun sendModemWakePacket() {
        val net = network
        if (upstream != HotspotConfig.UPSTREAM_SYSTEM_VPN && net == null) return
        runCatching {
            val payload = byteArrayOf(0x00)
            val target = java.net.InetSocketAddress(java.net.InetAddress.getByAddress(byteArrayOf(1, 1, 1, 1)), 443)
            java.net.DatagramSocket().use { dg ->
                if (upstream != HotspotConfig.UPSTREAM_SYSTEM_VPN && net != null) {
                    net.bindSocket(dg)
                }
                dg.send(java.net.DatagramPacket(payload, payload.size, target))
            }
        }
    }
    private fun startRadioKeepAlive(session: Int) {
        keepAliveJob?.cancel()
        keepAliveJob = null
        if (!stabilityBoost || upstream == HotspotConfig.UPSTREAM_WIFI) return
        // Keeps the cellular modem warm in RRC_CONNECTED during brief idle gaps to prevent 200-400ms latency spikes.
        keepAliveJob = lifecycleScope.launch(Dispatchers.IO) {
            while (active && session == epoch) {
                delay(12_000L)
                if (!active || session != epoch) break
                sendModemWakePacket()
            }
        }
    }

    /**
     * Live hot-swap of DPI bypass preset/strategy (~100ms) WITHOUT tearing down Wi-Fi Direct,
     * USB RNDIS/ADB relays, or disconnecting the PC!
     */
    private fun hotSwapBypassEngine(newStrategy: Int, newBypass: Boolean, newCustomArgs: String) {
        if (!active || stopping) return
        if (hotSwapping) {
            pendingHotSwap = PendingHotSwap(newStrategy, newBypass, newCustomArgs)
            return
        }
        val session = epoch
        val address = proxyAddress.ifEmpty { return }
        val oldEngine = proxy ?: return
        hotSwapping = true
        lifecycleScope.launch {
            try {
                runCatching { oldEngine.stopProxy() }
                withTimeoutOrNull(3000L) { worker?.join() }
                if (!active || session != epoch) return@launch

                strategy = newStrategy
                bypass = newBypass
                customArgs = newCustomArgs
                liveBypassEnabled = newBypass
                liveStrategy = newStrategy
                if (newBypass && newStrategy != HotspotConfig.STRATEGY_DIRECT) lastBypassStrategy = newStrategy

                val newEngine = ByeDpiProxy()
                val useDefaultRoute = (upstream == HotspotConfig.UPSTREAM_SYSTEM_VPN)
                newEngine.setUseDefaultRoute(useDefaultRoute)
                newEngine.setMobileNetwork(if (useDefaultRoute) 0L else (network?.networkHandle ?: 0L))
                newEngine.setBlockAds(blockAds)
                val enginePort = if (usb) USB_BACKEND_PORT else PORT
                val args = HotspotConfig.buildEngineArgs(address, enginePort, strategy, bypass, customArgs)
                val prepared = ByeDpiProxy.engineLock.withLock {
                    newEngine.prepareProxy(ByeDpiProxyCmdPreferences(args))
                }
                check(prepared) { "Hot-swap socket bind failed" }
                proxy = newEngine
                activeEngineRef = newEngine
                hotSwapping = false

                worker = lifecycleScope.launch(Dispatchers.IO) {
                    if (stabilityBoost) runCatching { Process.setThreadPriority(Process.THREAD_PRIORITY_DISPLAY) }
                    val code = newEngine.runPreparedProxy()
                    withContext(Dispatchers.Main) {
                        if (active && session == epoch && !hotSwapping) fail("ENGINE_EXIT", "Engine exit $code")
                    }
                }
                appliedConfig = appliedConfig?.copy(strategy = strategy, bypass = bypass, customArgs = customArgs)
                record("HOT_SWAP_BYPASS")
                val profileName = HotspotActivity.profiles[strategy.coerceIn(0, HotspotActivity.profiles.lastIndex)]
                report("Sharing\nBypass: ${if (bypass) profileName else "Direct"}")
                foreground()

                val queued = pendingHotSwap
                pendingHotSwap = null
                if (queued != null && active && session == epoch && !stopping) {
                    hotSwapBypassEngine(queued.strategy, queued.bypass, queued.customArgs)
                }
            } catch (e: Exception) {
                hotSwapping = false
                pendingHotSwap = null
                fail("ENGINE_START", "HotSwap:${e.javaClass.simpleName}")
            }
        }
    }

    private fun fail(code: String, technical: String = "") {
        report(code)
        sessionState = SessionState(SessionPhase.FAILED, code, technical)
        record("FAILED [$code]")
        stopSharing(keepMessage = true)
    }
    private fun stopSharing(keepMessage: Boolean = false) {
        if (stopping) return
        active = false; isActive = false; stopping = true; hotSwapping = false; pendingHotSwap = null; epoch++
        cancelMobileLostGrace()
        cancelDefaultUpstreamTimeout()
        stopSafetyGuards()
        stopNotifRefresher()
        keepAliveJob?.cancel(); keepAliveJob = null
        val failure = sessionState.takeIf { keepMessage }
        transition(SessionPhase.STOPPING, failure?.error ?: "", failure?.technical ?: "")
        callback?.let { runCatching { connectivity.unregisterNetworkCallback(it) } }; callback = null
        lifecycleScope.launch {
            val engine = proxy
            httpBridge?.stop(); httpBridge = null; httpProxyAddress = ""
            usbRelay?.stop(); usbRelay = null
            if (engine != null) {
                runCatching { engine.stopProxy() }
                withTimeoutOrNull(3000L) { worker?.join() }
                engine.setUseDefaultRoute(false)
                engine.setMobileNetwork(0)
                engine.setBlockAds(false)
            }
            worker = null; proxy = null; activeEngineRef = null; network = null; isUsbMode = false; isUsbRndisMode = false
            liveBlockAds = false; blockedAdsCount = 0L; httpBlockedAds.set(0L)
            hotspotPassword = ""
            connectedClients = 0; connectedClientNames = emptyList(); sessionStartMs = 0L
            baseRxBytes = -1L; baseTxBytes = -1L; effectiveSessionBytes = 0L
            currentRxBps = 0L; currentTxBps = 0L; currentTotalBps = 0L
            lastSampleMs = 0L; lastSampleRx = 0L; lastSampleTx = 0L
            cpuLock?.let { if (it.isHeld) it.release() }; cpuLock = null
            wifiLock?.let { if (it.isHeld) it.release() }; wifiLock = null
            if (ownsGroup || groupRequested) channel?.let { ch -> p2p?.removeGroup(ch, null) }
            ownsGroup = false; groupRequested = false
            channel?.close(); channel = null
            if (!keepMessage) report("Stopped")
            sessionState = failure ?: SessionState()
            record(sessionState.phase.name)
            HotspotTileService.requestRefresh(this@HotspotService)
            stopForeground(STOP_FOREGROUND_REMOVE); stopping = false; stopSelf()
        }
    }
    override fun onDestroy() {
        active = false
        isActive = false
        hotSwapping = false
        pendingHotSwap = null
        cancelMobileLostGrace()
        cancelDefaultUpstreamTimeout()
        stopSafetyGuards()
        stopNotifRefresher()
        keepAliveJob?.cancel(); keepAliveJob = null
        super.onDestroy()
        // Android may destroy a service without the normal Stop action.
        // Cancel the lifecycle first, then shut down the blocking native worker with a bounded wait.
        runBlocking {
            httpBridge?.stop(); httpBridge = null; httpProxyAddress = ""
            usbRelay?.stop(); usbRelay = null
            proxy?.let { engine ->
                runCatching { engine.stopProxy() }
                withTimeoutOrNull(1500L) { worker?.join() }
                runCatching { engine.setUseDefaultRoute(false) }
                runCatching { engine.setMobileNetwork(0) }
                runCatching { engine.setBlockAds(false) }
            }
        }
        worker = null; proxy = null; activeEngineRef = null; network = null
        hotspotPassword = ""
        isUsbMode = false; isUsbRndisMode = false; connectedClientNames = emptyList()
        runCatching { unregisterReceiver(receiver) }
        callback?.let { runCatching { connectivity.unregisterNetworkCallback(it) } }
        cpuLock?.let { if (it.isHeld) it.release() }
        wifiLock?.let { if (it.isHeld) it.release() }
        if (ownsGroup || groupRequested) channel?.let { ch -> p2p?.removeGroup(ch, null) }
        channel?.close()
    }
}
