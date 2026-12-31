package dev.blune.tellie.data.backup

import dev.blune.tellie.data.settings.AppSettings
import kotlinx.coroutines.flow.first
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.junit.Test
import java.lang.reflect.Modifier

/** A new setting is easy to forget here: then restoring a backup silently puts it back to its default. */
@RunWith(RobolectricTestRunner::class)
class BackupSettingsTest {
    @get:Rule val tmp = TemporaryFolder()

    /** Left out on purpose: secrets, things tied to this box, and lists keyed by database row numbers. */
    private val leftOut = setOf(
        "smbPassword", "tmdbKey", "onlineSubsKey",
        "tmdbGenres", "tmdbRatings", "tmdbTrending", "tmdbAllPlaylists", "tmdbCast", // chosen with the key, so they stay with it
        "audioDelayMs", "restartVideoFullScreen", "channelAudioDelays", "backupFolder", "recordUsbPath", "seenThemes",
        "lastLiveChannelId", "lastLiveEntryKey", "nameGuideChannels", "recordingRules", "recordingSkips",
    )

    private fun fields(c: Class<*>) = c.declaredFields.filterNot { Modifier.isStatic(it.modifiers) }.map { it.name }.toSet()

    @Test fun everySettingIsEitherSavedOrLeftOutOnPurpose() {
        assertEquals(emptySet<String>(), fields(AppSettings::class.java) - fields(BSettings::class.java) - leftOut)
    }

    @Test fun theNewerSettingsComeBack() {
        val s = AppSettings(
            homePage = true, homeRows = "recent,live", hiddenHomeRows = setOf("live"), hiddenTabs = setOf("SPORTS"), tabNames = setOf("MOVIES=Films"),
            showRecentlyAdded = false, interfaceSizePercent = 90, skipSeconds = 30, skipSecondsLive = 60, skipSecondsCatchUp = 15, liveFfSkips = true,
            wrapChannelList = false, showNavHints = false, showChannelCount = false, timeshiftMinutes = 30, bufferSeconds = 5,
            reminderSwitchesChannel = true,
        )
        val back = decodeBackup(encodeBackup(Backup(playlists = emptyList(), settings = BSettings.of(s)))).settings.toAppSettings(null)
        assertEquals(s, back)
    }

    @Test fun restoringKeepsWhatABackupDoesNotCarry() = kotlinx.coroutines.test.runTest {
        val db = dev.blune.tellie.data.db.inMemoryDb()
        val prefs = androidx.datastore.preferences.core.PreferenceDataStoreFactory.create(scope = backgroundScope) { java.io.File(tmp.newFolder(), "s.preferences_pb") }
        val settings = dev.blune.tellie.data.settings.SettingsRepository(prefs)
        val providers = dev.blune.tellie.data.repo.ProviderRepository(db, dev.blune.tellie.data.repo.CatalogueSync(db), { error("no playlists") }, prefs)
        settings.update { it.copy(recordingRules = setOf("rule"), recordingSkips = setOf("skip"), onlineSubsKey = "key", audioDelayMs = 150, nameGuideChannels = setOf("1:a")) }
        val before = settings.settings.first()
        BackupRepository(db, settings, providers).restoreSettings(BSettings.of(AppSettings()))
        val after = settings.settings.first()
        assertEquals(before.recordingRules, after.recordingRules)
        assertEquals(before.recordingSkips, after.recordingSkips)
        assertEquals(before.onlineSubsKey, after.onlineSubsKey)
        assertEquals(before.audioDelayMs, after.audioDelayMs)
        assertEquals(before.nameGuideChannels, after.nameGuideChannels)
        db.close()
    }
}
