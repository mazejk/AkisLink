package io.github.dovecoteescapee.byedpi.hotspot

import java.util.Locale

/**
 * Fast, zero-regex domain-suffix ad, tracker, and telemetry blocker shared across
 * HTTP/HTTPS CONNECT proxy (:8080) and Android JVM unit tests.
 */
object AdBlockFilter {
    private val blockedSuffixes: Set<String> = hashSetOf(
        // Google / YouTube / AdMob / DoubleClick ads & analytics
        "doubleclick.net", "googlesyndication.com", "googleadservices.com",
        "adservice.google.com", "google-analytics.com", "googletagmanager.com",
        "googletagservices.com", "app-measurement.com", "admob.com",
        "imasdk.googleapis.com",
        // Meta / TikTok / ByteDance / Social ads & trackers
        "ads.facebook.com", "an.facebook.com", "pixel.facebook.com",
        "analytics.facebook.com", "ads.tiktok.com", "ads-sg.tiktok.com",
        "analytics.tiktok.com", "log.tiktokv.com", "mon.tiktokv.com",
        "pangle-global.com", "pangolin-sdk-toutiao.com",
        "ads.linkedin.com", "ads.twitter.com", "ads-api.twitter.com",
        "ads.pinterest.com", "ads.reddit.com", "events.redditmedia.com",
        "ads.snapchat.com", "tr.snapchat.com",
        // Amazon / Yahoo / Apple / Yandex ads
        "amazon-adsystem.com", "advertising.com", "ads.yahoo.com",
        "gemini.yahoo.com", "iadsdk.apple.com", "metrics.icloud.com",
        "yandexadexchange.net", "an.yandex.ru", "mc.yandex.ru",
        // Programmatic ad exchanges, popups, native ads & mobile ad SDKs
        "taboola.com", "outbrain.com", "criteo.com", "criteo.net",
        "pubmatic.com", "rubiconproject.com", "openx.net", "adnxs.com",
        "adsrvr.org", "casalemedia.com", "indexww.com", "lijit.com",
        "smartadserver.com", "yieldmo.com", "sharethrough.com",
        "triplelift.com", "33across.com", "quantserve.com",
        "scorecardresearch.com", "moatads.com", "doubleverify.com",
        "adsafeprotected.com", "zemanta.com", "mgid.com", "revcontent.com",
        "popads.net", "popcash.net", "propellerads.com", "exoclick.com",
        "juicyads.com", "trafficjunky.net", "hilltopads.net", "adsterra.com",
        "adcolony.com", "applovin.com", "applvn.com", "unityads.unity3d.com",
        "ironsrc.com", "supersonicads.com", "vungle.com", "chartboost.com",
        "inmobi.com", "mopub.com", "startappservice.com", "tapjoy.com",
        "flurry.com", "appsflyer.com", "adjust.com", "kochava.com",
        "braze.com", "onesignal.com", "hotjar.com", "fullstory.com",
        "mixpanel.com", "amplitude.com", "segment.io",
        // Windows / GPU / Adobe telemetry & ads
        "telemetry.microsoft.com", "vortex.data.microsoft.com",
        "settings-win.data.microsoft.com", "watson.telemetry.microsoft.com",
        "oca.telemetry.microsoft.com", "sqm.telemetry.microsoft.com",
        "telecommand.telemetry.microsoft.com", "ads.msn.com",
        "telemetry.nvidia.com", "events.gfe.nvidia.com", "gfwsl.geforce.com",
        "adobedtm.com", "omtrdc.net", "demdex.net"
    )

    val ruleCount: Int get() = blockedSuffixes.size

    fun isBlocked(rawHost: String): Boolean {
        var host = rawHost.trim().lowercase(Locale.US)
            .removePrefix("[").removeSuffix("]")
        while (host.endsWith('.')) host = host.dropLast(1)
        if (host.isEmpty() || !host.contains('.')) return false

        var idx = 0
        while (true) {
            val candidate = if (idx == 0) host else host.substring(idx)
            if (blockedSuffixes.contains(candidate)) return true
            val nextDot = host.indexOf('.', idx)
            if (nextDot < 0 || nextDot + 1 >= host.length) return false
            idx = nextDot + 1
        }
    }
}
