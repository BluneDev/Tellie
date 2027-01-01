package dev.blune.tellie.data.backup

import dev.blune.tellie.data.settings.AppSettings
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AlternativeUiBackupTest {
    private fun roundTrip(s: AppSettings) = decodeBackup(encodeBackup(Backup(playlists = emptyList(), settings = BSettings.of(s)))).settings.toAppSettings(null)

    @Test fun theAlternativeUiIsOffUnlessTurnedOnAndTravelsInABackup() {
        assertFalse(AppSettings().alternativeUi)
        assertTrue(roundTrip(AppSettings(alternativeUi = true)).alternativeUi)
        assertFalse(roundTrip(AppSettings()).alternativeUi)
    }

    @Test fun resetAppearancePutsTheClassicLookBack() = assertFalse(AppSettings(alternativeUi = true).resetAppearance().alternativeUi)
}
