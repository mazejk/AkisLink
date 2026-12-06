#pragma once
#include <android/multinetwork.h>
#include <netdb.h>
net_handle_t splitwire_get_mobile_network(void);
void splitwire_set_mobile_network(net_handle_t handle);
int splitwire_get_use_default_route(void);
void splitwire_set_use_default_route(int enable);
int splitwire_bind_mobile(int fd);
int splitwire_resolve(const char *host, const char *service,
                     const struct addrinfo *hints, struct addrinfo **result);
