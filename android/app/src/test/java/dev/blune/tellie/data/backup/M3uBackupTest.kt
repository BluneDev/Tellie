package dev.blune.tellie.data.backup

import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.FavouriteEntity
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.model.StreamFormat
import dev.blune.tellie.data.db.inMemoryDb
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.repo.CatalogueSync
import dev.blune.tellie.data.repo.ProviderRepository
import dev.blune.tellie.data.settings.SettingsRepository
import dev.blune.tellie.data.source.M3uSource
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** An M3U entry's id is its address, and that often holds the login: a backup must not, and must still restore. */
@RunWith(RobolectricTestRunner::class)
class M3uBackupTest {
    @get:Rule val tmp = TemporaryFolder()
    private val server = MockWebServer().apply {
        dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest) = MockResponse().setBody(
                "#EXTM3U\n#EXTINF:-1 group-title=\"News\",BBC One\nhttp://h/live/bob/s3cret-pw/1.ts\n")
        }
    }
    private val dbs = mutableListOf<AppDatabase>()
    @After fun close() { dbs.forEach { it.close() }; server.shutdown() }

    private class Env(val db: AppDatabase, val providers: ProviderRepository, val backup: BackupRepository)

    private fun TestScope.env(): Env {
        val db = inMemoryDb().also { dbs += it }
        val prefs = PreferenceDataStoreFactory.create(scope = backgroundScope) { java.io.File(tmp.newFolder(), "s.preferences_pb") }
        val source = M3uSource(server.url("/list.m3u").toString(), emptyList(), OkHttpClient(), null)
        val providers = ProviderRepository(db, CatalogueSync(db), { source }, prefs)
        return Env(db, providers, BackupRepository(db, SettingsRepository(prefs), providers))
    }

    @Test fun theLoginStaysOutOfTheFileAndTheFavouriteComesBack() = runTest {
        val a = env()
        val p = a.providers.add(ProviderEntity(name = "List", type = ProviderType.M3U, url = "http://h/get.php?username=bob&password=s3cret-pw",
            username = null, password = null, userAgent = null, streamFormat = StreamFormat.TS, epgOverrideUrls = emptyList(), lastSync = null))
        a.providers.syncNow(p)
        val ch = a.db.channelDao().byProvider(p).single()
        a.db.favouriteDao().add(FavouriteEntity(p, Kind.LIVE, ch.id, 1))
        a.db.channelDao().setHidden(ch.id, true)

        val text = encodeBackup(a.backup.create())
        assertFalse(text, "s3cret-pw" in text)

        val b = env()
        b.backup.restore(decodeBackup(text), mapOf(0 to ("bob" to "s3cret-pw")), { false }, { it.toString() })
        val q = b.db.providerDao().all().single().id
        assertEquals(1, b.db.favouriteDao().list(q, Kind.LIVE).size)
        assertEquals(true, b.db.channelDao().byProvider(q).single().hidden)
    }
}
