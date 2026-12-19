package dev.blune.tellie.ui.theme

import androidx.compose.ui.graphics.Color
import dev.blune.tellie.data.settings.ThemeColour
import dev.blune.tellie.data.settings.ThemeId
import dev.blune.tellie.data.settings.themeIdOf
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ThemesTest {
    @Test fun purpleIsTheDefaultAndWhatUnknownNamesRead() {
        listOf("nonsense", "SKY_GLASS", "CELESTIAL_GLASS", null).forEach { assertEquals(it, ThemeId.PURPLE, themeIdOf(it)) }
    }

    @Test fun namesFromTheOldLayoutsMapToTheColourTheyCarried() {
        assertEquals(ThemeId.MIDNIGHT, themeIdOf("CELESTIAL_Q"))
        assertEquals(ThemeId.OCEAN, themeIdOf("CELESTIAL_PLUS"))
        assertEquals(ThemeId.NEON, themeIdOf("CELESTIAL_RETRO"))
        assertEquals(ThemeId.DAYLIGHT, themeIdOf("TV_FRIEND"))
        assertEquals(ThemeId.TERMINAL, themeIdOf("TELETEXT"))
        assertEquals(ThemeId.FROST, themeIdOf("LIQUID_GLASS"))
        assertEquals(ThemeId.LIME, themeIdOf("XCUBE_180"))
        assertEquals(ThemeId.INDIGO, themeIdOf("GAMESTATION"))
    }

    /** The same fifteen themes as Windows Tellie, in its order. */
    @Test fun fifteenThemesInWindowsOrder() = assertEquals(
        listOf("BLUE", "GREEN", "RED", "BLACK", "WHITE", "PURPLE", "SLATE", "MIDNIGHT", "OCEAN", "NEON", "DAYLIGHT", "TERMINAL", "FROST", "LIME", "INDIGO"),
        ThemeId.entries.map { it.name })

    @Test fun purpleIsWindowsPurple() {
        val c = colorsOf(ThemeId.PURPLE)
        assertEquals(Color(0xFF160833), c.bg[0])
        assertEquals(Color(0xFF290F52), c.bg[1])
        assertEquals(Color(0xFF431454), c.bg[2])
    }

    @Test fun onlyWhiteAndDaylightAreLight() =
        assertEquals(setOf(ThemeId.WHITE, ThemeId.DAYLIGHT), ThemeId.entries.filter { !colorsOf(it).dark }.toSet())

    @Test fun everyThemeHasColours() = ThemeId.entries.forEach { assertTrue(it.name, colorsOf(it).bg.isNotEmpty()) }

    /** Accent colour changes the accent only: the page and cells stay the theme's. */
    @Test fun accentColourChangesOnlyTheAccent() {
        val base = colorsOf(ThemeId.PURPLE)
        val red = colorsOf(ThemeId.PURPLE, ThemeColour.RED)
        assertEquals(Color(0xFFEF4444), red.accent)
        assertEquals(base.bg, red.bg)
        assertEquals(base.cell, red.cell)
        assertEquals(base, colorsOf(ThemeId.PURPLE, ThemeColour.DEFAULT))
    }

    @Test fun customAccentWithNothingTypedIsTheThemesOwn() =
        assertEquals(colorsOf(ThemeId.BLUE), colorsOf(ThemeId.BLUE, ThemeColour.CUSTOM))

    @Test fun customAccentIsUsed() {
        val c = colorsOf(ThemeId.BLUE, ThemeColour.CUSTOM, custom = dev.blune.tellie.data.settings.CustomColours(0xFFE5A00D, null, null, null))
        assertEquals(Color(0xFFE5A00D), c.accent)
    }

    /** Dark variant: only Daylight (a light theme with no palette of its own) has one. */
    @Test fun darkVariantOnlyForDaylight() {
        assertFalse(colorsOf(ThemeId.DAYLIGHT).dark)
        assertTrue(colorsOf(ThemeId.DAYLIGHT, dark = true).bg.all { it.alpha == 1f })
        assertEquals(colorsOf(ThemeId.WHITE), colorsOf(ThemeId.WHITE, dark = true))
        assertEquals(colorsOf(ThemeId.PURPLE), colorsOf(ThemeId.PURPLE, dark = true))
    }

    @Test fun fonts() {
        assertEquals(Inter, themeFont(ThemeId.PURPLE))
        assertEquals(androidx.compose.ui.text.font.FontFamily.Monospace, themeFont(ThemeId.TERMINAL))
        assertNull(themeFont(ThemeId.OCEAN))
    }
}
