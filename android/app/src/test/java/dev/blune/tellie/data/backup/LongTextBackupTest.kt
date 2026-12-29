package dev.blune.tellie.data.backup

import dev.blune.tellie.data.settings.AppSettings
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Appearance › Scroll long text: on unless turned off, and a backup keeps the choice. */
class LongTextBackupTest {
    private fun roundTrip(s: AppSettings) = decodeBackup(encodeBackup(Backup(playlists = emptyList(), settings = BSettings.of(s)))).settings.toAppSettings(null)

    @Test fun scrollsByDefault_andABackupKeepsItTurnedOff() {
        assertTrue(AppSettings().scrollLongText)
        assertFalse(roundTrip(AppSettings(scrollLongText = false)).scrollLongText)
        assertTrue(roundTrip(AppSettings()).scrollLongText)
    }
}
