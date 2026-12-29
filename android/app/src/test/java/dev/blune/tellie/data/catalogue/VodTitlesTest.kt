package dev.blune.tellie.data.catalogue

import org.junit.Assert.assertEquals
import org.junit.Test

/** Settings: hide tags such as "TOP -" or "UK:" at the start of film and series titles. */
class VodTitlesTest {
    @Test fun tagsAtTheStartAreTakenOff() {
        val cases = mapOf("TOP - The Long Night" to "The Long Night", "NF | Harbour Lights" to "Harbour Lights", "[EN] Quiet Water" to "Quiet Water",
            "|UK| Quiet Water" to "Quiet Water", "UK: Quiet Water" to "Quiet Water", "TOP - NF - Quiet Water" to "Quiet Water",
            "TRON: Legacy" to "TRON: Legacy", "CSI: Miami" to "CSI: Miami", "Se7en" to "Se7en", "UK: " to "UK: ")
        cases.forEach { (name, expected) -> assertEquals(name, expected, VodTitles.strip(name)) }
    }

    @Test fun nothingChangesWhileTheSettingIsOff() {
        VodTitles.tidy = false
        assertEquals("UK: Film", VodTitles.shown("UK: Film"))
        VodTitles.tidy = true
        assertEquals("Film", VodTitles.shown("UK: Film"))
        VodTitles.tidy = false
    }
}
