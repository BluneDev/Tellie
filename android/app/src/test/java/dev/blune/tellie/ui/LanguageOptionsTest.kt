package dev.blune.tellie.ui

import dev.blune.tellie.data.db.CountryCount
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Test

class LanguageOptionsTest {
    private fun c(code: String?, n: Int) = CountryCount(code, n, false)
    private val all = listOf(c(null, 900), c("DE", 500), c("GB", 100), c("US", 50), c("FR", 200))

    @Test fun languagesAreAToZWithOtherLast() {
        val options = languageOptions(all)
        assertEquals(listOf("English", "French", "German", "Other"), options.map { it.language })
        assertEquals(150, options.first().channels)
    }

    @Test fun languagesGoByTheNameShownNotTheEnglishOne() {
        val german = mapOf("English" to "Englisch", "French" to "Französisch", "German" to "Deutsch", "Other" to "Andere")
        assertEquals(listOf("German", "English", "French", "Other"), languageOptions(all, Locale.GERMAN) { german.getValue(it) }.map { it.language })
    }

    @Test fun countriesAreAToZByTheNameShownWithOtherLast() {
        val names = mapOf("DE" to "Germany", "GB" to "United Kingdom", "US" to "United States", "FR" to "France", null to "Other")
        assertEquals(listOf("FR", "DE", "GB", "US", null), countriesByName(all, Locale.ENGLISH) { names.getValue(it.country) }.map { it.country })
    }

    @Test fun anAccentDoesNotSendACountryToTheEnd() {
        val names = mapOf("DE" to "Zypern", "GB" to "Österreich", "US" to "Polen")
        val three = listOf(c("DE", 1), c("GB", 1), c("US", 1))
        assertEquals(listOf("GB", "US", "DE"), countriesByName(three, Locale.GERMAN) { names.getValue(it.country!!) }.map { it.country })
    }

    @Test fun aLanguageTogglesAllItsCountries() {
        val english = languageOptions(all).first().countries
        assertEquals(setOf("GB", "US"), toggled(setOf("GB"), english))       // partly: the rest too
        assertEquals(emptySet<String?>(), toggled(setOf("GB", "US"), english))
    }
}
