package dev.blune.tellie.data.catalogue

import org.junit.Assert.assertEquals
import org.junit.Test

class CastListTest {
    @Test
    fun theNamesComeApartAndRepeatsGo() =
        assertEquals(listOf("Ann Shore", "Bo Lee", "Cy Marsh"), castNames(" Ann Shore, Bo Lee ,Cy Marsh / Bo Lee, , "))

    @Test
    fun nothingToShowIsAnEmptyList() {
        for (cast in listOf(null, "  ", "N/A")) assertEquals(emptyList<String>(), castNames(cast))
    }

    @Test
    fun twelveAtMost() = assertEquals(12, castNames((1..30).joinToString(",") { "Name $it" }).size)

    @Test
    fun initialsStandInForAPicture() {
        assertEquals("AS", initials("Ann Shore"))
        assertEquals("CM", initials("cy de la marsh"))
        assertEquals("M", initials("Madonna"))
        assertEquals("BL", initials("Bo (voice) Lee"))
    }
}
