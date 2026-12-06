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
            working.copy(strategy = HotspotConfig.MAX_STRATEGY + 1)
        )) {
            assertTrue(runCatching { config.validate() }.isFailure)
        }
        working.validate()
        working.copy(name = "DIRECT-SW-SplitWire").validate()
        working.copy(strategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB).validate()
        working.copy(strategy = HotspotConfig.STRATEGY_OOB_UDP_FAKE).validate()
    }

    @Test fun presetsAndPendingSettingsReflectActualEngineChoices() {
        assertEquals(HotspotConfig.PRESET_OOB, working.preset)
        assertEquals(HotspotConfig.PRESET_DEFAULT, working.copy(bypass = false).preset)
        assertEquals(HotspotConfig.PRESET_DEFAULT, working.copy(strategy = HotspotConfig.STRATEGY_DIRECT).preset)
        assertEquals(HotspotConfig.PRESET_SMART_AUTO, working.copy(strategy = HotspotConfig.STRATEGY_SMART_AUTO_OOB).preset)
        assertEquals(HotspotConfig.PRESET_CUSTOM, working.copy(strategy = 1).preset)
        assertEquals(HotspotConfig.PRESET_CUSTOM, working.copy(strategy = HotspotConfig.STRATEGY_OOB_UDP_FAKE).preset)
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
}
