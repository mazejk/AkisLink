package io.github.dovecoteescapee.byedpi.hotspot

import java.net.Inet4Address
import java.net.NetworkInterface
import java.util.Locale

data class UsbTetherInterface(val interfaceName: String, val ipv4Address: String)

/**
 * Pure-JVM detector for Android's native USB Tethering (RNDIS / NCM) interface.
 * Lets AkisLink share full native TCP + UDP over USB cable WITHOUT USB Debugging or adb.exe.
 */
object UsbInterfaceDetector {
    private val allowedPrefixes = listOf("rndis", "ncm", "usb")

    fun isUsbTetherInterfaceName(name: String): Boolean {
        val lower = name.trim().lowercase(Locale.US)
        if (lower.isEmpty()) return false
        return allowedPrefixes.any { lower.startsWith(it) }
    }

    fun isPrivateIpv4(address: String): Boolean {
        val parts = address.split('.')
        if (parts.size != 4) return false
        val a = parts[0].toIntOrNull() ?: return false
        val b = parts[1].toIntOrNull() ?: return false
        val c = parts[2].toIntOrNull() ?: return false
        val d = parts[3].toIntOrNull() ?: return false
        if (a !in 0..255 || b !in 0..255 || c !in 0..255 || d !in 0..255) return false
        return a == 10 || (a == 192 && b == 168) || (a == 172 && b in 16..31) || (a == 169 && b == 254)
    }

    fun findActiveUsbTetherInterface(): UsbTetherInterface? {
        val ifaces = runCatching { NetworkInterface.getNetworkInterfaces()?.toList() }.getOrNull() ?: return null
        for (iface in ifaces) {
            val name = iface.name ?: continue
            if (!isUsbTetherInterfaceName(name)) continue
            val isUp = runCatching { iface.isUp && !iface.isLoopback }.getOrDefault(false)
            if (!isUp) continue
            val addrs = runCatching { iface.inetAddresses.toList() }.getOrNull() ?: continue
            for (addr in addrs) {
                if (addr is Inet4Address && !addr.isLoopbackAddress) {
                    val ip = addr.hostAddress ?: continue
                    if (isPrivateIpv4(ip)) {
                        return UsbTetherInterface(name, ip)
                    }
                }
            }
        }
        return null
    }
}
