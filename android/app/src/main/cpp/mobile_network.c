#include "mobile_network.h"
#include <ctype.h>
#include <errno.h>
#include <jni.h>
#include <stdatomic.h>
#include <string.h>

static _Atomic net_handle_t splitwire_network = NETWORK_UNSPECIFIED;
static _Atomic int splitwire_use_default_route = 0;
static _Atomic int splitwire_block_ads = 0;
static _Atomic int64_t splitwire_blocked_ads_count = 0;

static const char *const AD_SUFFIXES[] = {
    "doubleclick.net", "googlesyndication.com", "googleadservices.com",
    "adservice.google.com", "google-analytics.com", "googletagmanager.com",
    "googletagservices.com", "app-measurement.com", "admob.com",
    "imasdk.googleapis.com",
    "ads.facebook.com", "an.facebook.com", "pixel.facebook.com",
    "analytics.facebook.com", "ads.tiktok.com", "ads-sg.tiktok.com",
    "analytics.tiktok.com", "log.tiktokv.com", "mon.tiktokv.com",
    "pangle-global.com", "pangolin-sdk-toutiao.com",
    "ads.linkedin.com", "ads.twitter.com", "ads-api.twitter.com",
    "ads.pinterest.com", "ads.reddit.com", "events.redditmedia.com",
    "ads.snapchat.com", "tr.snapchat.com",
    "amazon-adsystem.com", "advertising.com", "ads.yahoo.com",
    "gemini.yahoo.com", "iadsdk.apple.com", "metrics.icloud.com",
    "yandexadexchange.net", "an.yandex.ru", "mc.yandex.ru",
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
    "telemetry.microsoft.com", "vortex.data.microsoft.com",
    "settings-win.data.microsoft.com", "watson.telemetry.microsoft.com",
    "oca.telemetry.microsoft.com", "sqm.telemetry.microsoft.com",
    "telecommand.telemetry.microsoft.com", "ads.msn.com",
    "telemetry.nvidia.com", "events.gfe.nvidia.com", "gfwsl.geforce.com",
    "adobedtm.com", "omtrdc.net", "demdex.net"
};

net_handle_t splitwire_get_mobile_network(void) {
    return atomic_load_explicit(&splitwire_network, memory_order_acquire);
}

void splitwire_set_mobile_network(net_handle_t handle) {
    atomic_store_explicit(&splitwire_network, handle, memory_order_release);
}

int splitwire_get_use_default_route(void) {
    return atomic_load_explicit(&splitwire_use_default_route, memory_order_acquire);
}

void splitwire_set_use_default_route(int enable) {
    atomic_store_explicit(&splitwire_use_default_route, enable ? 1 : 0, memory_order_release);
}

void splitwire_set_block_ads(int enable) {
    atomic_store_explicit(&splitwire_block_ads, enable ? 1 : 0, memory_order_release);
}

int64_t splitwire_get_blocked_ads_count(void) {
    return atomic_load_explicit(&splitwire_blocked_ads_count, memory_order_relaxed);
}

void splitwire_reset_blocked_ads_count(void) {
    atomic_store_explicit(&splitwire_blocked_ads_count, 0, memory_order_relaxed);
}

int splitwire_is_ad_domain(const char *host, size_t len) {
    if (!atomic_load_explicit(&splitwire_block_ads, memory_order_acquire)) {
        return 0;
    }
    if (!host || len == 0 || len > 255) {
        return 0;
    }
    char lower[256];
    while (len > 0 && host[len - 1] == '.') {
        len--;
    }
    if (len < 4) {
        return 0;
    }
    for (size_t i = 0; i < len; i++) {
        lower[i] = (char)tolower((unsigned char)host[i]);
    }
    lower[len] = '\0';

    const size_t count = sizeof(AD_SUFFIXES) / sizeof(AD_SUFFIXES[0]);
    for (size_t i = 0; i < count; i++) {
        const char *suf = AD_SUFFIXES[i];
        size_t slen = strlen(suf);
        if (len < slen) continue;
        if (len == slen && memcmp(lower, suf, slen) == 0) {
            atomic_fetch_add_explicit(&splitwire_blocked_ads_count, 1, memory_order_relaxed);
            return 1;
        }
        if (len > slen && lower[len - slen - 1] == '.' && memcmp(lower + (len - slen), suf, slen) == 0) {
            atomic_fetch_add_explicit(&splitwire_blocked_ads_count, 1, memory_order_relaxed);
            return 1;
        }
    }
    return 0;
}

int splitwire_bind_mobile(int fd) {
    /* When sharing the phone's active VPN / system default route, leave sockets unbound
       so Android routes them through the active VpnService / default internet route. */
    if (atomic_load_explicit(&splitwire_use_default_route, memory_order_acquire)) {
        return 0;
    }
    net_handle_t net = splitwire_get_mobile_network();
    if (net == NETWORK_UNSPECIFIED) { errno = ENETDOWN; return -1; }
    return android_setsocknetwork(net, fd);
}

int splitwire_resolve(const char *host, const char *service,
                     const struct addrinfo *hints, struct addrinfo **result) {
    if (atomic_load_explicit(&splitwire_use_default_route, memory_order_acquire)) {
        return getaddrinfo(host, service, hints, result);
    }
    net_handle_t net = splitwire_get_mobile_network();
    if (net == NETWORK_UNSPECIFIED) return EAI_FAIL;
    return android_getaddrinfofornetwork(net, host, service, hints, result);
}

JNIEXPORT void JNICALL
Java_io_github_dovecoteescapee_byedpi_core_ByeDpiProxy_setMobileNetwork(
        JNIEnv *env, jobject self, jlong handle) {
    (void)env; (void)self;
    /* Atomic store allows live cellular/Wi-Fi handoffs while the proxy loop is running. */
    splitwire_set_mobile_network((net_handle_t)handle);
}

JNIEXPORT void JNICALL
Java_io_github_dovecoteescapee_byedpi_core_ByeDpiProxy_setUseDefaultRoute(
        JNIEnv *env, jobject self, jboolean enable) {
    (void)env; (void)self;
    splitwire_set_use_default_route(enable ? 1 : 0);
}

JNIEXPORT void JNICALL
Java_io_github_dovecoteescapee_byedpi_core_ByeDpiProxy_setBlockAds(
        JNIEnv *env, jobject self, jboolean enable) {
    (void)env; (void)self;
    splitwire_set_block_ads(enable ? 1 : 0);
}

JNIEXPORT jlong JNICALL
Java_io_github_dovecoteescapee_byedpi_core_ByeDpiProxy_getBlockedAdsCount(
        JNIEnv *env, jobject self) {
    (void)env; (void)self;
    return (jlong)splitwire_get_blocked_ads_count();
}

JNIEXPORT void JNICALL
Java_io_github_dovecoteescapee_byedpi_core_ByeDpiProxy_resetBlockedAdsCount(
        JNIEnv *env, jobject self) {
    (void)env; (void)self;
    splitwire_reset_blocked_ads_count();
}
