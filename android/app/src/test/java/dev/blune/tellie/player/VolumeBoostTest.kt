package dev.blune.tellie.player

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import dev.blune.tellie.data.backup.BSettings
import dev.blune.tellie.data.backup.Backup
import dev.blune.tellie.data.backup.decodeBackup
import dev.blune.tellie.data.backup.encodeBackup
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.AudioDecoder
import dev.blune.tellie.data.settings.SettingsRepository
import dev.blune.tellie.data.settings.VolumeBoost
import kotlinx.coroutines.flow.first
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Picture & Sound › Volume Boost: louder than the TV's own volume, for quiet channels and films. */
@RunWith(RobolectricTestRunner::class)
class VolumeBoostTest {
    @get:Rule val tmp = TemporaryFolder()

    private class Fake(val session: Int) : VolumeBooster {
        var level = 0
        var released = false
        override fun setGain(millibels: Int) { level = millibels }
        override fun release() { released = true }
    }

    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val made = mutableListOf<Fake>()
    private val manager = PlayerManager(context) { Fake(it).also(made::add) }

    @After fun release() = manager.release()

    private fun inUse() = made.filterNot { it.released }

    @Test fun offUntilChosen_andNothingIsAttached() {
        assertEquals(VolumeBoost.OFF, AppSettings().volumeBoost)
        manager.play("http://x/1.ts", null)
        assertTrue(made.isEmpty())
    }

    @Test fun eachLevelIsLouderThanTheLast() {
        assertEquals(0, VolumeBoost.OFF.millibels)
        assertEquals(VolumeBoost.entries.map { it.millibels }.sorted().distinct(), VolumeBoost.entries.map { it.millibels })
    }

    @Test fun aLevelIsAttachedToThePlayersOwnSound() {
        manager.setVolumeBoost(VolumeBoost.HIGH)
        val boost = inUse().single()
        assertEquals(manager.player.audioSessionId, boost.session)
        assertEquals(VolumeBoost.HIGH.millibels, boost.level)
    }

    @Test fun anotherLevelChangesTheOneAttached() {
        manager.setVolumeBoost(VolumeBoost.LOW)
        manager.setVolumeBoost(VolumeBoost.MEDIUM)
        assertEquals(VolumeBoost.MEDIUM.millibels, inUse().single().level)
    }

    @Test fun turningItOffLetsGo() {
        manager.setVolumeBoost(VolumeBoost.HIGH)
        manager.setVolumeBoost(VolumeBoost.OFF)
        assertTrue(inUse().isEmpty())
    }

    @Test fun aRebuiltPlayerIsBoostedToo() {
        manager.setVolumeBoost(VolumeBoost.LOW)
        manager.setAudioDecoder(AudioDecoder.HARDWARE)
        val boost = inUse().single()
        assertEquals(manager.player.audioSessionId, boost.session)
        assertEquals(VolumeBoost.LOW.millibels, boost.level)
    }

    @Test fun releasingThePlayerReleasesTheBoost() {
        manager.setVolumeBoost(VolumeBoost.LOW)
        manager.release()
        assertTrue(inUse().isEmpty())
    }

    @Test fun aBoxThatRefusesTheEffectStillPlays() {
        val refused = PlayerManager(context) { error("no effects on this box") }
        refused.setVolumeBoost(VolumeBoost.HIGH)
        refused.play("http://x/1.ts", null)
        assertTrue(refused.player.playWhenReady)
        refused.release()
    }

    @Test fun theChoiceIsKept() = kotlinx.coroutines.test.runTest {
        val prefs = androidx.datastore.preferences.core.PreferenceDataStoreFactory.create(scope = backgroundScope) { java.io.File(tmp.newFolder(), "s.preferences_pb") }
        val settings = SettingsRepository(prefs)
        settings.update { it.copy(volumeBoost = VolumeBoost.MEDIUM) }
        assertEquals(VolumeBoost.MEDIUM, settings.settings.first().volumeBoost)
    }

    @Test fun aBackupKeepsTheChoice() {
        for (level in VolumeBoost.entries) {
            val s = AppSettings(volumeBoost = level)
            val back = decodeBackup(encodeBackup(Backup(playlists = emptyList(), settings = BSettings.of(s)))).settings.toAppSettings(null)
            assertEquals(level, back.volumeBoost)
        }
    }
}
