package dev.blune.tellie.ui.theme

import dev.blune.tellie.data.backup.BSettings
import dev.blune.tellie.data.backup.Backup
import dev.blune.tellie.data.backup.decodeBackup
import dev.blune.tellie.data.backup.encodeBackup
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.SettingsRepository
import dev.blune.tellie.data.settings.ThemeId
import kotlinx.coroutines.flow.first
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Appearance › Logo Matches Theme: on unless turned off; off keeps the purple logo with every theme. */
@RunWith(RobolectricTestRunner::class)
class LogoChoiceTest {
    @get:Rule val tmp = TemporaryFolder()

    @Test fun theLogoCanStayPurpleWithAnyTheme() {
        val red = AppSettings(theme = ThemeId.RED)
        assertTrue(red.logoMatchesTheme)
        assertEquals(ThemeId.RED, red.logoTheme)
        assertEquals(ThemeId.PURPLE, red.copy(logoMatchesTheme = false).logoTheme)
    }

    @Test fun aThemesLogoIsItsOwnUnlessToldOtherwise() {
        assertEquals(ThemeId.GREEN, themeOf(ThemeId.GREEN).logo)
        assertEquals(ThemeId.PURPLE, themeOf(ThemeId.GREEN).copy(logo = ThemeId.PURPLE).logo)
    }

    @Test fun purplesLogoHasTheAppIconsColours() {
        val purple = themeLogo(ThemeId.PURPLE) // the opening animations light it in these
        assertEquals(androidx.compose.ui.graphics.Color(0xFFEC4899), purple.light)
        assertEquals(androidx.compose.ui.graphics.Color(0xFF8B5CF6), purple.deep)
    }

    @Test fun theChoiceIsKept() = kotlinx.coroutines.test.runTest {
        val prefs = androidx.datastore.preferences.core.PreferenceDataStoreFactory.create(scope = backgroundScope) { java.io.File(tmp.newFolder(), "s.preferences_pb") }
        val settings = SettingsRepository(prefs)
        settings.update { it.copy(logoMatchesTheme = false) }
        assertEquals(false, settings.settings.first().logoMatchesTheme)
    }

    @Test fun aBackupKeepsTheChoice() {
        for (matches in listOf(true, false)) {
            val s = AppSettings(logoMatchesTheme = matches)
            val back = decodeBackup(encodeBackup(Backup(playlists = emptyList(), settings = BSettings.of(s)))).settings.toAppSettings(null)
            assertEquals(matches, back.logoMatchesTheme)
        }
    }
}
