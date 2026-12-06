#include "mobile_network.h"
#include <errno.h>
#include <jni.h>
net_handle_t splitwire_network = NETWORK_UNSPECIFIED;
int splitwire_bind_mobile(int fd) {
    if (splitwire_network == NETWORK_UNSPECIFIED) { errno = ENETDOWN; return -1; }
    return android_setsocknetwork(splitwire_network, fd);
}
int splitwire_resolve(const char *host, const char *service,
                     const struct addrinfo *hints, struct addrinfo **result) {
    if (splitwire_network == NETWORK_UNSPECIFIED) return EAI_FAIL;
    return android_getaddrinfofornetwork(splitwire_network, host, service, hints, result);
}
JNIEXPORT void JNICALL
Java_io_github_dovecoteescapee_byedpi_core_ByeDpiProxy_setMobileNetwork(
        JNIEnv *env, jobject self, jlong handle) {
    (void)env; (void)self;
    /* Set only before starting or after joining the native event loop. */
    splitwire_network = (net_handle_t)handle;
}
