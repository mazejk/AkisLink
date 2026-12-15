package io.github.dovecoteescapee.byedpi.hotspot

import android.Manifest
import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService

class HotspotTileService : TileService() {
    companion object {
        fun requestRefresh(context: Context) {
            runCatching {
                requestListeningState(context, ComponentName(context, HotspotTileService::class.java))
            }
        }
    }

    override fun onStartListening() {
        super.onStartListening()
        syncTile()
    }

    override fun onClick() {
        super.onClick()
        if (HotspotService.isActive) {
            runCatching { startService(Intent(this, HotspotService::class.java).setAction("STOP")) }
            syncTile(forceState = Tile.STATE_INACTIVE)
            return
        }
        val settings = HotspotSettings(this)
        val tMode = settings.transportMode
        val useUsb = tMode == 1
        val useUsbRndis = tMode == 2
        if (!useUsb && !useUsbRndis) {
            val wifiPermission = if (Build.VERSION.SDK_INT >= 33) {
                Manifest.permission.NEARBY_WIFI_DEVICES
            } else {
                Manifest.permission.ACCESS_FINE_LOCATION
            }
            if (checkSelfPermission(wifiPermission) != PackageManager.PERMISSION_GRANTED) {
                openAppForPermission()
                return
            }
        }
        val config = settings.config
        val startIntent = Intent(this, HotspotService::class.java)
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
        runCatching {
            startForegroundService(startIntent)
            syncTile(forceState = Tile.STATE_ACTIVE)
        }.onFailure {
            openAppForPermission()
        }
    }

    @SuppressLint("StartActivityAndCollapseDeprecated")
    private fun openAppForPermission() {
        val intent = Intent(this, HotspotActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (Build.VERSION.SDK_INT >= 34) {
            val pending = PendingIntent.getActivity(this, 20, intent, PendingIntent.FLAG_IMMUTABLE)
            startActivityAndCollapse(pending)
        } else {
            @Suppress("DEPRECATION")
            startActivityAndCollapse(intent)
        }
    }

    private fun syncTile(forceState: Int? = null) {
        val tile = qsTile ?: return
        val settings = HotspotSettings(this)
        val phase = HotspotService.sessionState.phase
        tile.label = "FCarriers"
        tile.state = forceState ?: when {
            phase == SessionPhase.STOPPING -> Tile.STATE_UNAVAILABLE
            HotspotService.isActive -> Tile.STATE_ACTIVE
            else -> Tile.STATE_INACTIVE
        }
        tile.subtitle = if (HotspotService.isActive && phase == SessionPhase.READY) {
            when {
                HotspotService.isUsbMode -> HotspotText.text(settings.language, "USB ADB (TCP + UDP)", "USB ADB (TCP + UDP)")
                HotspotService.isUsbRndisMode -> HotspotText.text(settings.language, "USB Direct (No ADB)", "USB Doğrudan (ADB'siz)")
                else -> HotspotService.hotspotName
            }
        } else {
            HotspotText.phase(settings.language, phase)
        }
        tile.updateTile()
    }
}
