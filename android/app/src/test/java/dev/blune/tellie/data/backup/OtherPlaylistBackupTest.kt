package dev.blune.tellie.data.backup

import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.db.inMemoryDb
import dev.blune.tellie.data.model.StreamFormat
import dev.blune.tellie.data.repo.CatalogueSync
import dev.blune.tellie.data.repo.FakeSource
import dev.blune.tellie.data.repo.ProviderRepository
import dev.blune.tellie.data.repo.channel
import dev.blune.tellie.data.repo.live
import dev.blune.tellie.data.settings.SettingsRepository
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/**
 * A category of yours may hold channels of other playlists. A channel id repeats between playlists, so a backup names the
 * playlist of each of those, and a restore or a follower puts them back.
 */
@RunWith(RobolectricTestRunner::class)
class OtherPlaylistBackupTest {
    @get:Rule val tmp = TemporaryFolder()
    private val dbs = mutableListOf<AppDatabase>()

    @After fun tearDown() { dbs.forEach { it.close() } }

    // Every playlist here has the same ids, "1" and "2".
    private val catalogue = FakeSource(
        liveCats = listOf(live("5", "News")),
        channels = listOf(channel("1", "News", cat = "5"), channel("2", "Sport", cat = "5")),
    )

    private class Env(val db: AppDatabase, val providers: ProviderRepository, val backup: BackupRepository)

    private fun TestScope.env(): Env {
        val db = inMemoryDb().also { dbs += it }
        val prefs = PreferenceDataStoreFactory.create(scope = backgroundScope) { java.io.File(tmp.newFolder(), "s.preferences_pb") }
        val providers = ProviderRepository(db, CatalogueSync(db), { catalogue }, prefs)
        return Env(db, providers, BackupRepository(db, SettingsRepository(prefs), providers))
    }

    private suspend fun Env.add(name: String): Long {
        val id = providers.add(ProviderEntity(name = name, type = ProviderType.XTREAM, url = "http://$name", username = "u", password = "p",
            userAgent = null, streamFormat = StreamFormat.TS, epgOverrideUrls = emptyList(), lastSync = null))
        providers.syncNow(id)
        return id
    }

    private suspend fun Env.channelId(provider: Long, remote: String) = db.channelDao().byProvider(provider).single { it.remoteId == remote }.id

    /** "Mine" belongs to "one" and holds, in this order: two's Sport, one's News, two's News. */
    private suspend fun Env.original() {
        val one = add("one")
        val two = add("two")
        val g = db.customGroupDao().create(one, "Mine")
        listOf(channelId(two, "2"), channelId(one, "1"), channelId(two, "1")).forEach { db.customGroupDao().addChannel(g, it) }
    }

    private val wanted = listOf("two:2", "one:1", "two:1")

    private suspend fun Env.members(): List<String> {
        val names = db.providerDao().all().associate { it.id to it.name }
        val g = db.providerDao().all().flatMap { db.customGroupDao().observe(it.id).first() }.single { it.name == "Mine" }
        return db.customGroupDao().observeChannels(g.id).first().map { "${names[it.providerId]}:${it.remoteId}" }
    }

    @Test fun anotherPlaylistsChannelIsNotListedAsOneOfTheCategorysOwn() = runTest {
        val a = env().apply { original() }
        val one = a.backup.create().playlists.single { it.name == "one" }
        assertEquals(listOf("1"), one.groups.single().channels)
    }

    @Test fun aRestoreBringsThemBackInTheirPlaces() = runTest {
        val a = env().apply { original() }
        val decoded = decodeBackup(encodeBackup(a.backup.create()))
        val b = env()
        val result = b.backup.restore(decoded, mapOf(0 to ("u" to "p"), 1 to ("u" to "p")), { false }, { it.message.orEmpty() })
        assertEquals(wanted, b.members())
        assertEquals(0, result.skipped)
    }

    @Test fun restoringAgainOverTheSameBoxChangesNothing() = runTest {
        val a = env().apply { original() }
        val decoded = decodeBackup(encodeBackup(a.backup.create()))
        a.backup.restore(decoded, mapOf(0 to ("u" to "p"), 1 to ("u" to "p")), { true }, { it.message.orEmpty() })
        assertEquals(wanted, a.members())
    }

    @Test fun aFollowerGetsThemAndKeepsThem() = runTest {
        val a = env().apply { original() }
        val b = env()
        b.backup.mirror(a.backup.syncSnapshot()) {}
        assertEquals(wanted, b.members())
        b.backup.mirror(a.backup.syncSnapshot()) {} // a mirror replaces the categories each time
        assertEquals(wanted, b.members())
    }

    @Test fun aPlaylistThatWasNotRestoredCostsOnlyItsOwnChannels() = runTest {
        val a = env().apply { original() }
        val whole = a.backup.create()
        val b = env()
        b.backup.restore(whole.copy(playlists = whole.playlists.filter { it.name == "one" }), mapOf(0 to ("u" to "p")), { false }, { it.message.orEmpty() })
        assertEquals(listOf("one:1"), b.members())
    }

    @Test fun aCategoryMadeOnlyOfAnotherPlaylistsChannelsComesBack() = runTest {
        val a = env()
        val one = a.add("one")
        val two = a.add("two")
        val g = a.db.customGroupDao().create(one, "Mine")
        a.db.customGroupDao().addChannel(g, a.channelId(two, "2"))
        val b = env()
        b.backup.restore(decodeBackup(encodeBackup(a.backup.create())), mapOf(0 to ("u" to "p"), 1 to ("u" to "p")), { false }, { it.message.orEmpty() })
        assertEquals(listOf("two:2"), b.members())
    }
}
