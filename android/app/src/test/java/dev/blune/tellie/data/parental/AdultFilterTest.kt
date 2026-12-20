package dev.blune.tellie.data.parental

import org.junit.Assert.assertEquals
import org.junit.Test

class AdultFilterTest {
    @Test fun categoryNames() {
        listOf("XXX" to true, "Adult Movies" to true, "18+ Premium" to true, "FOR ADULTS" to true, "PORN HD" to true, "Erotic Cinema" to true,
            "Adult Swim" to false, "NETFLIX ADULT-SWIM" to false, "HBO MAX (ADULT SWIM)" to false, "Action" to false, "Kids" to false, "" to false)
            .forEach { (name, adult) -> assertEquals(name, adult, AdultFilter.isAdultCategory(name)) }
    }

    @Test fun titlesOnlyWhenTagged() {
        listOf("XXX - Natural 7 (2025)" to true, "Some Title [XXX]" to true, "Title (xxx)" to true, "XXX: State of the Union" to false, "Sex Education" to false)
            .forEach { (name, adult) -> assertEquals(name, adult, AdultFilter.isAdultTitle(name)) }
    }
}
