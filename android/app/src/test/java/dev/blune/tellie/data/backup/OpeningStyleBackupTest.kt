package dev.blune.tellie.data.backup

import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.OpeningSound
import dev.blune.tellie.data.settings.OpeningStyle
import org.junit.Assert.assertEquals
import org.junit.Test

/** Appearance › Opening animation: Switch-on unless another is picked, and a backup keeps the choice. */
class OpeningStyleBackupTest {
    private fun roundTrip(s: AppSettings) = decodeBackup(encodeBackup(Backup(playlists = emptyList(), settings = BSettings.of(s)))).settings.toAppSettings(null)

    @Test fun switchOnByDefault_andABackupKeepsAnother() {
        assertEquals(OpeningStyle.SWITCH_ON, AppSettings().openingStyle)
        for (style in OpeningStyle.entries) assertEquals(style, roundTrip(AppSettings(openingStyle = style)).openingStyle)
    }

    @Test fun theSoundIsOffUntilTurnedOn_andIsThenSwell() {
        assertEquals(false, AppSettings().openingSoundOn)
        assertEquals(OpeningSound.SWELL, AppSettings().openingTune)
    }

    @Test fun aBackupKeepsTheSoundAndWhetherItIsOn() {
        for (sound in OpeningSound.entries) {
            val back = roundTrip(AppSettings(openingSoundOn = true, openingTune = sound))
            assertEquals(true, back.openingSoundOn)
            assertEquals(sound, back.openingTune)
        }
    }

    @Test fun everySoundHasItsOwnRecording() = assertEquals(OpeningSound.entries.size, OpeningSound.entries.map { it.raw }.distinct().size)
}
