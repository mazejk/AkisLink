#pragma once
#include <android/multinetwork.h>
#include <netdb.h>
#include <stddef.h>
#include <stdint.h>
net_handle_t splitwire_get_mobile_network(void);
void splitwire_set_mobile_network(net_handle_t handle);
int splitwire_get_use_default_route(void);
void splitwire_set_use_default_route(int enable);
void splitwire_set_block_ads(int enable);
int64_t splitwire_get_blocked_ads_count(void);
void splitwire_reset_blocked_ads_count(void);
int splitwire_is_ad_domain(const char *host, size_t len);
int splitwire_bind_mobile(int fd);
int splitwire_resolve(const char *host, const char *service,
                     const struct addrinfo *hints, struct addrinfo **result);
