#pragma once
#include <android/multinetwork.h>
#include <netdb.h>
extern net_handle_t splitwire_network;
int splitwire_bind_mobile(int fd);
int splitwire_resolve(const char *host, const char *service,
                     const struct addrinfo *hints, struct addrinfo **result);
