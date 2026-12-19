package dev.blune.tellie.data.settings

import org.junit.Assert.assertEquals
import org.junit.Test

class InterfaceSizeTest {
    @Test fun normalIsOne() = assertEquals(1f, AppSettings().interfaceScale, 0f)
    @Test fun sizesAreKeptToWhatTheScreensCanLayOut() {
        assertEquals(0.8f, AppSettings(interfaceSizePercent = 10).interfaceScale, 0.001f)
        assertEquals(1.15f, AppSettings(interfaceSizePercent = 400).interfaceScale, 0.001f)
        assertEquals(0.9f, AppSettings(interfaceSizePercent = 90).interfaceScale, 0.001f)
    }
}
