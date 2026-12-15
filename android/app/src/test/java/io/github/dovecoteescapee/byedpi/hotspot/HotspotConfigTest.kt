package io.github.dovecoteescapee.byedpi.hotspot

import io.github.dovecoteescapee.byedpi.utility.shellSplit
import org.junit.Assert.*
import org.junit.Test

class HotspotConfigTest {
    private val working = HotspotConfig("DIRECT-AL-AkisLink", "private-secret", 0, HotspotConfig.STRATEGY_OOB, true)

    @Test fun invalidWifiValuesCannotBeSaved() {
        for (config in listOf(
            working.copy(name = "bad"),
            working.copy(name = "DIRECT-AL-"),
            working.copy(password = "short"),
            working.copy(password = "1234567\n"),
            working.copy(band = 3),
            working.copy(strategy = HotspotConfig.MAX_STRATEGY + 1),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = ""),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--ip 0.0.0.0"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "-p 8080 --oob 1"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "-NP/tmp/sock"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "-Xi0.0.0.0"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--pro=/tmp/sock"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--por=9999"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--hel"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--ver"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--"),
            working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "not-a-flag")
        )) {
            assertTrue("Expected validation failure for $config", runCatching { config.validate() }.isFailure)
        }
        working.validate()
        working.copy(name = "DIRECT-FC-FCarriers").validate()
        working.copy(name = "DIRECT-SW-SplitWire").validate()
        working.copy(strategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB).validate()
        working.copy(strategy = HotspotConfig.STRATEGY_OOB_UDP_FAKE).validate()
        working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--auto torst,ssl_err --oob 1 --tlsrec 1+s").validate()
        working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--proto t --pf 443 --ip-opt -nwww.instagram.com --oob 1").validate()
    }

    @Test fun presetsAndPendingSettingsReflectActualEngineChoices() {
        assertEquals(HotspotConfig.PRESET_OOB, working.preset)
        assertEquals(HotspotConfig.PRESET_DEFAULT, working.copy(bypass = false).preset)
        assertEquals(HotspotConfig.PRESET_DEFAULT, working.copy(strategy = HotspotConfig.STRATEGY_DIRECT).preset)
        assertEquals(HotspotConfig.PRESET_SMART_AUTO, working.copy(strategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB).preset)
        assertEquals(HotspotConfig.PRESET_CUSTOM, working.copy(strategy = 1).preset)
        assertEquals(HotspotConfig.PRESET_CUSTOM, working.copy(strategy = HotspotConfig.STRATEGY_OOB_UDP_FAKE).preset)
        assertEquals(HotspotConfig.PRESET_CUSTOM, working.copy(strategy = HotspotConfig.STRATEGY_CUSTOM_CLI, customArgs = "--oob 1").preset)
        assertNotEquals(working, working.copy(band = 1))
        assertFalse(working.toString().contains(working.password))
    }

    @Test fun engineArgsIncludeHighCapacityDefaultsAndBypassFlags() {
        val direct = HotspotConfig.buildEngineArgs("192.168.49.1", 1080, HotspotConfig.STRATEGY_OOB, bypass = false).toList()
        assertEquals(
            listOf("ciadpi", "--ip", "192.168.49.1", "--port", "1080", "--max-conn", "2048", "--buf-size", "65536"),
            direct
        )

        val oob = HotspotConfig.buildEngineArgs("192.168.49.1", 1080, HotspotConfig.STRATEGY_OOB, bypass = true).toList()
        assertTrue(oob.containsAll(listOf("--oob", "1")))

        val smartAuto = HotspotConfig.buildEngineArgs("192.168.49.1", 1080, HotspotConfig.STRATEGY_SMART_AUTO_OOB, bypass = true).toList()
        assertEquals(
            listOf("--auto", "torst,redirect,ssl_err", "--oob", "1"),
            smartAuto.takeLast(4)
        )

        val udpFake = HotspotConfig.buildEngineArgs("192.168.49.1", 1080, HotspotConfig.STRATEGY_OOB_UDP_FAKE, bypass = true).toList()
        assertEquals(
            listOf("--oob", "1", "--udp-fake", "3"),
            udpFake.takeLast(4)
        )

        val custom = HotspotConfig.buildEngineArgs(
            "192.168.49.1", 1080, HotspotConfig.STRATEGY_CUSTOM_CLI, bypass = true,
            customArgs = "--disorder 1 --tlsrec 1+s"
        ).toList()
        assertEquals(listOf("--disorder", "1", "--tlsrec", "1+s"), custom.takeLast(4))
    }

    @Test fun qrWifiPayloadEscapesSpecialCharacters() {
        assertEquals(
            """WIFI:T:WPA;S:DIRECT-AL-My\;Net\:1;P:p\,a\"s\\s;;""",
            HotspotQr.wifiPayload("DIRECT-AL-My;Net:1", """p,a"s\s""")
        )
    }

    @Test fun strategyTesterSanitizesHostsAndPicksBestRecommendation() {
        assertEquals("discord.com", StrategyTester.sanitizeTargetHost("https://Discord.com/channels"))
        assertTrue(runCatching { StrategyTester.sanitizeTargetHost("not a host!") }.isFailure)
        assertTrue(runCatching { StrategyTester.sanitizeTargetHost("localhost") }.isFailure)

        val directWorks = listOf(
            StrategyProbeResult(HotspotConfig.STRATEGY_DIRECT, false, "Direct", true, 180, "HTTP/1.1 200"),
            StrategyProbeResult(HotspotConfig.STRATEGY_OOB, true, "OOB", true, 120, "HTTP/1.1 200")
        )
        assertEquals(HotspotConfig.STRATEGY_DIRECT, StrategyTester.pickRecommended(directWorks)?.strategy)

        val blockedDirect = listOf(
            StrategyProbeResult(HotspotConfig.STRATEGY_DIRECT, false, "Direct", false, 0, "SocketTimeoutException"),
            StrategyProbeResult(HotspotConfig.STRATEGY_SMART_AUTO_OOB, true, "Smart Auto OOB", true, 240, "HTTP/1.1 200"),
            StrategyProbeResult(1, true, "Split", true, 210, "HTTP/1.1 200")
        )
        assertEquals(HotspotConfig.STRATEGY_SMART_AUTO_OOB, StrategyTester.pickRecommended(blockedDirect)?.strategy)

        val allFailed = listOf(
            StrategyProbeResult(HotspotConfig.STRATEGY_DIRECT, false, "Direct", false, 0, "IOException")
        )
        assertNull(StrategyTester.pickRecommended(allFailed))
    }

    @Test fun formatBytesCoversUnitsCleanly() {
        assertEquals("0 B", HotspotConfig.formatBytes(-5))
        assertEquals("512 B", HotspotConfig.formatBytes(512))
        assertEquals("2.0 KB", HotspotConfig.formatBytes(2048))
        assertEquals("1.5 MB", HotspotConfig.formatBytes(1572864))
        assertEquals("1.00 GB", HotspotConfig.formatBytes(1073741824))
    }

    @Test fun statesAndRecoveryMessagesSupportBothLanguages() {
        for (phase in SessionPhase.values()) {
            assertNotEquals(HotspotText.phase("en", phase), HotspotText.phase("tr", phase))
        }
        val codes = listOf(
            "WIFI_LOST", "WIFI_OFF", "MOBILE_LOST", "MOBILE_UNAVAILABLE", "MOBILE_REQUEST",
            "UPSTREAM_WIFI_UNAVAILABLE", "UPSTREAM_VPN_UNAVAILABLE", "BATTERY_LOW", "DATA_LIMIT", "IDLE_TIMEOUT",
            "USB_TETHER_OFF", "USB_TETHER_LOST",
            "WIFI_PERMISSION", "WIFI_UNSUPPORTED", "WIFI_INIT", "WIFI_SERVICE",
            "GROUP_CONFLICT", "NO_GROUP", "GROUP_TIMEOUT", "GROUP_BAND", "GROUP_CREATE",
            "ENGINE_EXIT", "ENGINE_START", "UNKNOWN"
        )
        for (code in codes) {
            assertNotEquals(HotspotText.error("en", code), HotspotText.error("tr", code))
        }
    }

    @Test fun shellSplitParsesQuotedAndPlainFlags() {
        assertEquals(listOf("--auto", "torst,redirect", "--oob", "1"), shellSplit("--auto torst,redirect --oob '1'"))
    }

    @Test fun uotCodecRoundTripsV2ConnectedAndUnconnectedPackets() {
        // 1. V2 Request (isConnect=true, IPv4 1.1.1.1:53 via SOCKS ATYP=0x01)
        val reqBytes = java.io.ByteArrayOutputStream()
        val dnsIp = byteArrayOf(1, 1, 1, 1)
        UotCodec.writeV2Request(reqBytes, UotCodec.V2Request(true, UotCodec.Endpoint("1.1.1.1", dnsIp, 53)))
        val rawReq = reqBytes.toByteArray()
        assertEquals(1, rawReq[0].toInt())
        assertEquals(UotCodec.SOCKS_ATYP_IPV4, rawReq[1].toInt())
        val parsedReq = UotCodec.readV2Request(java.io.DataInputStream(java.io.ByteArrayInputStream(rawReq)))
        assertTrue(parsedReq.isConnect)
        assertEquals("1.1.1.1", parsedReq.destination.host)
        assertEquals(53, parsedReq.destination.port)

        // 2. Connected packet frame (no address header, u16be length + payload)
        val payload = "hello-udp".toByteArray(Charsets.US_ASCII)
        val connFrame = UotCodec.encodePacketFrame(true, null, 0, payload, payload.size)
        assertEquals(2 + payload.size, connFrame.size)
        val decodedConn = UotCodec.readPacketFrame(java.io.DataInputStream(java.io.ByteArrayInputStream(connFrame)), true)
        assertNull(decodedConn.destination)
        assertArrayEquals(payload, decodedConn.payload)

        // 3. Unconnected packet frame (UoT AddrParser ATYP=0x00 IPv4 + port + u16be length + payload)
        val addr = java.net.InetAddress.getByAddress(byteArrayOf(8, 8, 8, 8))
        val unconnFrame = UotCodec.encodePacketFrame(false, addr, 19302, payload, payload.size)
        assertEquals(UotCodec.UOT_ATYP_IPV4, unconnFrame[0].toInt())
        val decodedUnconn = UotCodec.readPacketFrame(java.io.DataInputStream(java.io.ByteArrayInputStream(unconnFrame)), false)
        assertEquals("8.8.8.8", decodedUnconn.destination?.host)
        assertEquals(19302, decodedUnconn.destination?.port)
        assertArrayEquals(payload, decodedUnconn.payload)

        // 4. Unconnected IPv6 packet frame (UoT AddrParser ATYP=0x01)
        val ipv6 = java.net.InetAddress.getByName("2606:4700:4700::1111")
        val v6Frame = UotCodec.encodePacketFrame(false, ipv6, 443, payload, payload.size)
        assertEquals(UotCodec.UOT_ATYP_IPV6, v6Frame[0].toInt())
        val decodedV6 = UotCodec.readPacketFrame(java.io.DataInputStream(java.io.ByteArrayInputStream(v6Frame)), false)
        assertEquals(443, decodedV6.destination?.port)
        assertArrayEquals(payload, decodedV6.payload)
    }

    @Test fun httpProxyProtocolValidatesTargetsBlocksLoopbackAndBuildsPac() {
        val okConnect = HttpProxyProtocol.parseConnectTarget("example.com:443")
        assertNotNull(okConnect)
        assertEquals("example.com", okConnect!!.host)
        assertEquals(443, okConnect.port)

        val okIpv6 = HttpProxyProtocol.parseConnectTarget("[2606:4700:4700::1111]:443")
        assertNotNull(okIpv6)
        assertEquals("2606:4700:4700::1111", okIpv6!!.host)

        for (bad in listOf("127.0.0.1:8080", "127.1:1080", "127.0.1:8080", "0.1:80", "localhost:1080", "[::1]:443", "0177.0.0.1:80", "2130706433:80", "0x7f000001:80", "example.com:0", "example.com")) {
            assertNull("Should reject $bad", HttpProxyProtocol.parseConnectTarget(bad))
        }

        val okHttp = HttpProxyProtocol.parseHttpAbsoluteUri("http://example.com/hello?a=1")
        assertNotNull(okHttp)
        assertEquals("example.com", okHttp!!.host)
        assertEquals(80, okHttp.port)
        assertEquals("/hello?a=1", okHttp.originPath)
        val underscoreHttp = HttpProxyProtocol.parseHttpAbsoluteUri("http://sub_host.example.com:8088/a?b=1|2")
        assertNotNull(underscoreHttp)
        assertEquals("sub_host.example.com", underscoreHttp!!.host)
        assertEquals(8088, underscoreHttp.port)
        assertEquals("/a?b=1|2", underscoreHttp.originPath)
        assertNull(HttpProxyProtocol.parseHttpAbsoluteUri("http://127.0.0.1:8080/secret"))
        assertNull(HttpProxyProtocol.parseHttpAbsoluteUri("http://127.1:8080/secret"))
        assertNull(HttpProxyProtocol.parseHttpAbsoluteUri("https://example.com/"))

        assertTrue(HttpProxyProtocol.isPacPath("/proxy.pac", "192.168.49.1", 8080))
        assertTrue(HttpProxyProtocol.isPacPath("http://192.168.49.1:8080/proxy.pac", "192.168.49.1", 8080))
        assertTrue(HttpProxyProtocol.isSetupPortalPath("/", "192.168.49.1", 8080))
        assertTrue(HttpProxyProtocol.isAppleProfilePath("/fcarriers.mobileconfig", "192.168.49.1", 8080))
        assertTrue(HttpProxyProtocol.isAppleProfilePath("/akislink.mobileconfig", "192.168.49.1", 8080))
        val pac = HttpProxyProtocol.buildPacScript("192.168.49.1", 8080, "192.168.49.1", 1080)
        assertTrue(pac.contains("PROXY 192.168.49.1:8080; SOCKS5 192.168.49.1:1080; DIRECT"))
        assertTrue(pac.contains("192.168.0.0"))
        assertTrue("PAC script must guard isInNet behind IPv4 regex to avoid DNS timeouts", pac.contains("""/^\d{1,3}(\.\d{1,3}){3}${'$'}/.test(host)"""))
        val html = HttpProxyProtocol.buildSetupHtml("192.168.49.1", 8080, "192.168.49.1", 1080)
        assertTrue(html.contains("/fcarriers.mobileconfig") && html.contains("192.168.49.1:8080"))
        val mobileCfg = HttpProxyProtocol.buildAppleMobileConfig("192.168.49.1", 8080)
        assertTrue(mobileCfg.contains("com.apple.proxy.http.global") && mobileCfg.contains("http://192.168.49.1:8080/proxy.pac"))

        // Verify zero-alloc UoT frame encoder matches allocating encoder byte-for-byte
        val samplePayload = "discord-voice-rtp".toByteArray(Charsets.US_ASCII)
        val addr = java.net.InetAddress.getByAddress(byteArrayOf(1, 1, 1, 1))
        val allocFrame = UotCodec.encodePacketFrame(false, addr, 50000, samplePayload, samplePayload.size)
        val fastBuf = ByteArray(128)
        val fastLen = UotCodec.encodePacketFrameInto(fastBuf, false, addr, 50000, samplePayload, samplePayload.size)
        assertEquals(allocFrame.size, fastLen)
        assertArrayEquals(allocFrame, fastBuf.copyOfRange(0, fastLen))
    }

    @Test fun upstreamAndSafetyGuardsValidateProperly() {
        working.copy(upstream = HotspotConfig.UPSTREAM_WIFI, httpProxy = true, minBatteryPercent = 20, dataLimitMb = 5120, idleTimeoutMinutes = 30).validate()
        working.copy(upstream = HotspotConfig.UPSTREAM_SYSTEM_VPN, httpProxy = false, minBatteryPercent = 0, dataLimitMb = 0, idleTimeoutMinutes = 0).validate()
        assertTrue(runCatching { working.copy(upstream = 99).validate() }.isFailure)
        assertTrue(runCatching { working.copy(minBatteryPercent = 80).validate() }.isFailure)
        assertTrue(runCatching { working.copy(dataLimitMb = -1).validate() }.isFailure)
        assertTrue(runCatching { working.copy(idleTimeoutMinutes = 9999).validate() }.isFailure)
    }

    @Test fun usbInterfaceDetectorRecognizesRndisAndPrivateIpv4() {
        assertTrue(UsbInterfaceDetector.isUsbTetherInterfaceName("rndis0"))
        assertTrue(UsbInterfaceDetector.isUsbTetherInterfaceName("ncm0"))
        assertTrue(UsbInterfaceDetector.isUsbTetherInterfaceName("usb0"))
        assertFalse(UsbInterfaceDetector.isUsbTetherInterfaceName("rmnet_data0"))
        assertFalse(UsbInterfaceDetector.isUsbTetherInterfaceName("wlan0"))
        assertFalse(UsbInterfaceDetector.isUsbTetherInterfaceName("p2p-wlan0-0"))

        assertTrue(UsbInterfaceDetector.isPrivateIpv4("192.168.42.129"))
        assertTrue(UsbInterfaceDetector.isPrivateIpv4("10.0.0.1"))
        assertTrue(UsbInterfaceDetector.isPrivateIpv4("172.16.0.1"))
        assertFalse(UsbInterfaceDetector.isPrivateIpv4("8.8.8.8"))
        assertFalse(UsbInterfaceDetector.isPrivateIpv4("127.0.0.1"))
    }

    @Test fun easyPasswordIs8ReadableWpa2CharsAndConfigJsonRoundTrips() {
        val pwd = HotspotConfig.generateEasyPassword()
        assertEquals(8, pwd.length)
        assertTrue(pwd.none { it in "0O1Il" })
        working.copy(password = pwd, stabilityBoost = true).validate()

        val cfg = working.copy(password = pwd, stabilityBoost = false, idleTimeoutMinutes = 30, blockAds = true)
        val noPassJson = HotspotSettings.configToJson(cfg, includePassword = false)
        assertFalse(noPassJson.has("password"))
        val restored = HotspotSettings.configFromJson(noPassJson, "fallback88")
        assertEquals("fallback88", restored.password)
        assertEquals(false, restored.stabilityBoost)
        assertEquals(30, restored.idleTimeoutMinutes)
        assertEquals(true, restored.blockAds)
    }

    @Test fun adBlockFilterBlocksAdNetworksWithoutFalsePositives() {
        assertTrue("Expected comprehensive ad blocklist", AdBlockFilter.ruleCount >= 80)
        for (adHost in listOf(
            "doubleclick.net",
            "pagead2.googlesyndication.com",
            "ADS.TIKTOK.COM.",
            "sub.telemetry.microsoft.com",
            "cdn.taboola.com",
            "ads.reddit.com"
        )) {
            assertTrue("Expected $adHost to be blocked", AdBlockFilter.isBlocked(adHost))
        }
        for (safeHost in listOf(
            "google.com",
            "youtube.com",
            "discord.com",
            "github.com",
            "reddit.com",
            "notdoubleclick.net",
            "localhost",
            ""
        )) {
            assertFalse("Did not expect $safeHost to be blocked", AdBlockFilter.isBlocked(safeHost))
        }
    }
}
