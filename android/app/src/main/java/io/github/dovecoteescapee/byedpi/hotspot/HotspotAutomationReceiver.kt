package io.github.dovecoteescapee.byedpi.hotspot

import android.Manifest
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.util.Log

/**
 * Opt-in automation receiver for Tasker, MacroDroid, and ADB automation routines.
 * Disabled by default in Settings (`allowAutomation = false`) so third-party apps cannot
 * start or stop sharing unless the user explicitly enables automation.
 */
class HotspotAutomationReceiver : BroadcastReceiver() {
    companion object {
        const val ACTION_START = "io.github.dovecoteescapee.byedpi.ACTION_START"
        const val ACTION_STOP = "io.github.dovecoteescapee.byedpi.ACTION_STOP"
        const val ACTION_TOGGLE = "io.github.dovecoteescapee.byedpi.ACTION_TOGGLE"
    }

    override fun onReceive(context: Context, intent: Intent?) {
        val action = intent?.action ?: return
        val settings = HotspotSettings(context)
        if (!settings.allowAutomation) {
            Log.i("AkisLinkAuto", "Ignored automation intent $action (disabled in Settings)")
            return
        }

        val shouldStop = action == ACTION_STOP || (action == ACTION_TOGGLE && HotspotService.isActive)
        if (shouldStop) {
            if (HotspotService.isActive) {
                runCatching {
                    context.startService(Intent(context, HotspotService::class.java).setAction("STOP"))
                }
            }
            return
        }

        if (action == ACTION_START || action == ACTION_TOGGLE) {
            if (HotspotService.isActive) return
            val tMode = settings.transportMode
            val useUsb = intent.getBooleanExtra("usb", tMode == 1)
            val useUsbRndis = intent.getBooleanExtra("usb_rndis", tMode == 2) && !useUsb
            if (!useUsb && !useUsbRndis) {
                val wifiPerm = if (Build.VERSION.SDK_INT >= 33) {
                    Manifest.permission.NEARBY_WIFI_DEVICES
                } else {
                    Manifest.permission.ACCESS_FINE_LOCATION
                }
                if (context.checkSelfPermission(wifiPerm) != PackageManager.PERMISSION_GRANTED) {
                    Log.w("AkisLinkAuto", "Missing Wi-Fi permission for automation start")
                    return
                }
            }
            val config = settings.config
            val startIntent = Intent(context, HotspotService::class.java)
                .setAction("START")
                .putExtra("usb", useUsb)
                .putExtra("usb_rndis", useUsbRndis)
                .putExtra("borrow_group", false)
                .putExtra("strategy", if (config.bypass) config.strategy else HotspotConfig.STRATEGY_DIRECT)
                .putExtra("bypass", config.bypass)
                .putExtra("custom_args", config.customArgs)
                .putExtra("upstream", config.upstream)
                .putExtra("http_proxy", config.httpProxy)
                .putExtra("min_battery", config.minBatteryPercent)
                .putExtra("data_limit_mb", config.dataLimitMb)
                .putExtra("idle_timeout_min", config.idleTimeoutMinutes)
                .putExtra("stability_boost", config.stabilityBoost)
                .putExtra("block_ads", config.blockAds)
            runCatching { context.startForegroundService(startIntent) }
                .onFailure { Log.w("AkisLinkAuto", "Failed to start service: ${it.javaClass.simpleName}") }
        }
    }
}
