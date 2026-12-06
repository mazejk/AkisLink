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

class HotspotService : LifecycleService() {
    companion object {
        @Volatile var status = "Stopped"
        @Volatile var isActive = false
        @Volatile var hotspotName = "DIRECT-AL-AkisLink"
        @Volatile var hotspotPassword = ""
        @Volatile var proxyAddress = ""
        @Volatile var mobileIpv6Available = false
        @Volatile var sessionState = SessionState()
        @Volatile var appliedConfig: HotspotConfig? = null
        @Volatile var actualFrequency = 0
        @Volatile var connectedClients = 0
        @Volatile var isUsbMode = false
        @Volatile var sessionStartMs = 0L
        @Volatile var sessionRxBytes = 0L
        @Volatile var sessionTxBytes = 0L
        @Volatile private var baseRxBytes = -1L
        @Volatile private var baseTxBytes = -1L
        private val events = java.util.ArrayDeque<String>()
        @Synchronized fun recentEvents(): String = events.joinToString("\n")
        @Synchronized private fun record(value: String) {
            if (events.size >= 30) events.removeFirst()
            events.addLast("${java.text.SimpleDateFormat("HH:mm:ss", java.util.Locale.ROOT).format(java.util.Date())} $value")
        }
        fun refreshStats() {
            if (!isActive || baseRxBytes < 0L || baseTxBytes < 0L) return
            val uid = Process.myUid()
            val rx = TrafficStats.getUidRxBytes(uid)
            val tx = TrafficStats.getUidTxBytes(uid)
            if (rx >= baseRxBytes) sessionRxBytes = rx - baseRxBytes
            if (tx >= baseTxBytes) sessionTxBytes = tx - baseTxBytes
        }
        private const val PORT = 1080
        private const val USB_BACKEND_PORT = 1081
        private const val MOBILE_HANDOFF_GRACE_MS = 8000L
    }
    private val main = Handler(Looper.getMainLooper())
    private lateinit var connectivity: ConnectivityManager
    private var callback: ConnectivityManager.NetworkCallback? = null
    private var network: Network? = null
    private var mobileLostTask: Runnable? = null
    private var p2p: WifiP2pManager? = null
    private var channel: WifiP2pManager.Channel? = null
    private var ownsGroup = false
    private var groupRequested = false
    private var proxy: ByeDpiProxy? = null
    private var usbRelay: UotUsbRelay? = null
    private var worker: Job? = null
    private var active = false
    private var stopping = false
    private var epoch = 0
    private var usb = false
    private var borrowGroup = false
    private var strategy = HotspotConfig.STRATEGY_DIRECT
    private var bypass = false
    private var customArgs = ""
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
    private val receiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (!active || usb || (!ownsGroup && !borrowGroup)) return
            if (intent?.action == WifiP2pManager.WIFI_P2P_CONNECTION_CHANGED_ACTION) {
                val session = epoch
                channel?.let { ch -> p2p?.requestConnectionInfo(ch) { info ->
                    if (active && session == epoch) {
                        if (!info.groupFormed) fail("WIFI_LOST")
                        else if (proxy == null) inspectGroup(session)
                        else refreshGroupClients(session)
                    }
                } }
            } else if (intent?.action == WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION &&
                intent.getIntExtra(WifiP2pManager.EXTRA_WIFI_STATE, -1) == WifiP2pManager.WIFI_P2P_STATE_DISABLED)
                fail("WIFI_OFF")
        }
    }
    override fun onCreate() {
        super.onCreate()
        connectivity = getSystemService(ConnectivityManager::class.java)
        val filter = IntentFilter().apply {
            addAction(WifiP2pManager.WIFI_P2P_CONNECTION_CHANGED_ACTION)
            addAction(WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION)
        }
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(receiver, filter, RECEIVER_NOT_EXPORTED)
        else registerReceiver(receiver, filter)
    }
    override fun onStartCommand(intent: Intent?, flags: Int, id: Int): Int {
        super.onStartCommand(intent, flags, id)
        if (intent?.action == "STOP") { stopSharing(); return START_NOT_STICKY }
        if (intent?.action == "REFRESH_UI") { if (active || stopping) foreground() else stopSelf(); return START_NOT_STICKY }
        if (intent?.action != "START") { stopSelf(); return START_NOT_STICKY }
        foreground()
        if (active || stopping) return START_NOT_STICKY
        active = true; isActive = true
        val savedConfig = HotspotSettings(this).config
        appliedConfig = savedConfig
        mobileIpv6Available = false; actualFrequency = 0; proxyAddress = ""
        connectedClients = 0; sessionRxBytes = 0L; sessionTxBytes = 0L
        sessionStartMs = SystemClock.elapsedRealtime()
        val uid = Process.myUid()
        baseRxBytes = TrafficStats.getUidRxBytes(uid).coerceAtLeast(0L)
        baseTxBytes = TrafficStats.getUidTxBytes(uid).coerceAtLeast(0L)
        val session = ++epoch
        usb = intent.getBooleanExtra("usb", false)
        isUsbMode = usb
        borrowGroup = intent.getBooleanExtra("borrow_group", false)
        strategy = intent.getIntExtra("strategy", savedConfig.strategy).coerceIn(0, HotspotConfig.MAX_STRATEGY)
        bypass = intent.getBooleanExtra("bypass", strategy != HotspotConfig.STRATEGY_DIRECT)
        customArgs = intent.getStringExtra("custom_args") ?: savedConfig.customArgs
        testUdp = BuildConfig.DEBUG && intent.getBooleanExtra("test_udp", false)
        report("Waiting for mobile data…")
        transition(SessionPhase.WAIT_MOBILE)
        val listener = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(value: Network) {
                main.post {
                    if (!active || session != epoch) return@post
                    cancelMobileLostGrace()
                    val previous = network
                    network = value
                    mobileIpv6Available = connectivity.getLinkProperties(value)?.linkAddresses?.any {
                        it.address is java.net.Inet6Address && !it.address.isLinkLocalAddress
                    } == true
                    val runningEngine = proxy
                    if (runningEngine != null) {
                        // Seamless cellular handoff (e.g. 5G <-> 4G or tower switch) without restarting Wi-Fi Direct.
                        runningEngine.setMobileNetwork(value.networkHandle)
                        usbRelay?.updateMobileNetwork(value)
                        record("MOBILE_HANDOFF")
                        return@post
                    }
                    if (previous != null) return@post
                    if (usb) startProxy("127.0.0.1", "USB cable sharing (TCP + UDP): localhost:$PORT", session)
                    else createGroup(session)
                }
            }
            override fun onLost(value: Network) {
                main.post {
                    if (!active || session != epoch || value != network) return@post
                    network = null
                    if (proxy == null) {
                        fail("MOBILE_LOST")
                        return@post
                    }
                    record("MOBILE_INTERRUPTED")
                    cancelMobileLostGrace()
                    val task = Runnable {
                        if (active && session == epoch && network == null) {
                            fail("MOBILE_LOST")
                        }
                    }
                    mobileLostTask = task
                    main.postDelayed(task, MOBILE_HANDOFF_GRACE_MS)
                }
            }
            override fun onUnavailable() {
                main.post { if (active && session == epoch) fail("MOBILE_UNAVAILABLE") }
            }
        }
        callback = listener
        try {
            val request = NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_CELLULAR)
                .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
            connectivity.requestNetwork(request, listener, 15000)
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
        val notification = builder.setSmallIcon(R.drawable.ic_notification).setContentTitle("AkisLink")
            .setContentText(HotspotText.phase(language, sessionState.phase)).setContentIntent(open).setOngoing(true)
            .addAction(Notification.Action.Builder(null, t("Stop", "Durdur"), stop).build()).build()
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
                    connectedClients = group.clientList?.size ?: 0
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
            channel = manager.initialize(this, main.looper) { if (active) fail("WIFI_SERVICE") }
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
                ownsGroup = true
                if (!active || session != epoch) { manager.removeGroup(ch, null); return }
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
                connectedClients = group.clientList?.size ?: 0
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
        transition(SessionPhase.START_FORWARDER)
        lifecycleScope.launch {
            try {
                engine.setMobileNetwork(mobile.networkHandle)
                val enginePort = if (usb) USB_BACKEND_PORT else PORT
                val args = HotspotConfig.buildEngineArgs(address, enginePort, strategy, bypass, customArgs)
                check(engine.prepareProxy(ByeDpiProxyCmdPreferences(args))) { "Proxy socket could not be opened" }
                if (usb) {
                    val relay = UotUsbRelay(PORT, "127.0.0.1", USB_BACKEND_PORT, mobile)
                    relay.start()
                    usbRelay = relay
                }
                cpuLock = getSystemService(PowerManager::class.java)
                    .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "AkisLink:Sharing").apply { acquire() }
                if (!usb) {
                    val wifiManager = applicationContext.getSystemService(WIFI_SERVICE) as WifiManager
                    wifiLock = wifiManager.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "AkisLink:WiFi")
                        .apply { acquire() }
                }
                worker = lifecycleScope.launch(Dispatchers.IO) {
                    val code = engine.runPreparedProxy()
                    withContext(Dispatchers.Main) {
                        if (active && session == epoch) fail("ENGINE_EXIT", "Engine exit $code")
                    }
                }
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
    private fun fail(code: String, technical: String = "") {
        report(code)
        sessionState = SessionState(SessionPhase.FAILED, code, technical)
        record("FAILED [$code]")
        stopSharing(keepMessage = true)
    }
    private fun stopSharing(keepMessage: Boolean = false) {
        if (stopping) return
        active = false; isActive = false; stopping = true; epoch++
        cancelMobileLostGrace()
        val failure = sessionState.takeIf { keepMessage }
        transition(SessionPhase.STOPPING, failure?.error ?: "", failure?.technical ?: "")
        callback?.let { runCatching { connectivity.unregisterNetworkCallback(it) } }; callback = null
        lifecycleScope.launch {
            val engine = proxy
            usbRelay?.stop(); usbRelay = null
            if (engine != null) {
                runCatching { engine.stopProxy() }
                worker?.join()
                engine.setMobileNetwork(0)
            }
            worker = null; proxy = null; network = null; isUsbMode = false
            connectedClients = 0; sessionStartMs = 0L; baseRxBytes = -1L; baseTxBytes = -1L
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
        isActive = false
        cancelMobileLostGrace()
        super.onDestroy()
        // Android may destroy a service without the normal Stop action.
        // Cancel the lifecycle first, then shut down the blocking native worker.
        runBlocking {
            usbRelay?.stop(); usbRelay = null
            proxy?.let { runCatching { it.stopProxy() } }
            worker?.join()
        }
        isUsbMode = false
        runCatching { unregisterReceiver(receiver) }
        callback?.let { runCatching { connectivity.unregisterNetworkCallback(it) } }
        cpuLock?.let { if (it.isHeld) it.release() }
        wifiLock?.let { if (it.isHeld) it.release() }
        if (ownsGroup || groupRequested) channel?.let { ch -> p2p?.removeGroup(ch, null) }
        channel?.close()
    }
}
