#include "mobile_network.h"
#include <errno.h>
#include <jni.h>
#include <stdatomic.h>

static _Atomic net_handle_t splitwire_network = NETWORK_UNSPECIFIED;
static _Atomic int splitwire_use_default_route = 0;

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
