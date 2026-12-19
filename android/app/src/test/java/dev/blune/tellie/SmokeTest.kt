package dev.blune.tellie

import org.junit.Assert.assertEquals
import org.junit.Test

class SmokeTest {
    @Test
    fun applicationIdIsCorrect() {
        assertEquals("dev.blune.tellie", BuildConfig.APPLICATION_ID)
    }
}
