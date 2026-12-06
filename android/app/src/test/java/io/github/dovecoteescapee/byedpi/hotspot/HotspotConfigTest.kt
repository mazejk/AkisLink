package io.github.dovecoteescapee.byedpi.hotspot

import org.junit.Assert.*
import org.junit.Test

class HotspotConfigTest {
    private val working = HotspotConfig("DIRECT-SW-SplitWire", "private-secret", 0, 8, true)
    @Test fun invalidWifiValuesCannotBeSaved() {
        for (config in listOf(working.copy(name = "bad"), working.copy(password = "short"),
            working.copy(password = "1234567\n"), working.copy(band = 3), working.copy(strategy = 13))) {
            assertTrue(runCatching { config.validate() }.isFailure)
        }
        working.validate()
    }
    @Test fun presetsAndPendingSettingsReflectActualEngineChoices() {
        assertEquals(1, working.preset)
        assertEquals(0, working.copy(bypass = false).preset)
        assertEquals(0, working.copy(strategy = 2).preset)
        assertEquals(2, working.copy(strategy = 1).preset)
        assertNotEquals(working, working.copy(band = 1))
        assertFalse(working.toString().contains(working.password))
    }
    @Test fun statesAndRecoveryMessagesSupportBothLanguages() {
        for (phase in SessionPhase.values()) assertNotEquals(HotspotText.phase("en", phase), HotspotText.phase("tr", phase))
        for (code in listOf("WIFI_LOST", "MOBILE_LOST", "GROUP_CONFLICT", "ENGINE_START", "UNKNOWN"))
            assertNotEquals(HotspotText.error("en", code), HotspotText.error("tr", code))
    }
}
