package dev.blune.tellie.data.tmdb

import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import dev.blune.tellie.data.catalogue.CastMember
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.inMemoryDb
import dev.blune.tellie.data.settings.SettingsRepository
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runTest
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

private const val CREDITS = """{"cast":[
    {"name":"Bo Lee","character":"","order":1,"profile_path":null},
    {"name":"Ann Shore","character":"Captain","order":0,"profile_path":"/a.jpg"}]}"""

@RunWith(RobolectricTestRunner::class)
class TmdbCastTest {
    @get:Rule val tmp = TemporaryFolder()
    private lateinit var db: AppDatabase
    private val asked = mutableListOf<String>()
    private val ann = CastMember("Ann Shore", "Captain", "https://image.tmdb.org/t/p/w185/a.jpg")

    @Before fun setUp() { db = inMemoryDb() }
    @After fun tearDown() { db.close() }

    private fun TestScope.tmdb(key: String = "k", on: Boolean = true): Pair<TmdbRepository, SettingsRepository> {
        val settings = SettingsRepository(PreferenceDataStoreFactory.create(scope = backgroundScope) { tmp.newFile("s$key$on.preferences_pb") })
        val http = OkHttpClient.Builder().addInterceptor { chain ->
            val path = chain.request().url.encodedPath
            asked += path
            val body = if (path.endsWith("/credits")) CREDITS else """{"results":[{"id":7,"title":"Harbour Lights","release_date":"2024-01-01"}]}"""
            Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1).code(200).message("OK").body(body.toResponseBody("application/json".toMediaType())).build()
        }.build()
        return TmdbRepository(db, settings, http, backgroundScope) to settings
    }

    @Test fun creditsComeInTmdbsOrderTwelveAtMost() {
        assertEquals(listOf(ann, CastMember("Bo Lee")), parseCredits(CREDITS))
        val many = (1..30).joinToString(",", "{\"cast\":[", "]}") { """{"name":"N$it","order":$it}""" }
        assertEquals(12, parseCredits(many).size)
    }

    @Test fun aFilmsCastIsFoundByItsNameAndYearOnce() = runTest {
        val (tmdb, settings) = tmdb()
        settings.update { it.copy(tmdbKey = "k") }
        assertEquals(listOf(ann, CastMember("Bo Lee")), tmdb.cast("EN - Harbour Lights (2024)", null))
        tmdb.cast("Harbour Lights", 2024)
        assertEquals(listOf("/3/search/movie", "/3/movie/7/credits"), asked)
    }

    @Test fun nothingIsAskedWithoutAKeyOrWithCastPhotosOff() = runTest {
        val (none, _) = tmdb("")
        assertEquals(emptyList<CastMember>(), none.cast("Harbour Lights", 2024))
        val (off, settings) = tmdb("k", on = false)
        settings.update { it.copy(tmdbKey = "k", tmdbCast = false) }
        assertEquals(emptyList<CastMember>(), off.cast("Harbour Lights", 2024))
        assertEquals(emptyList<String>(), asked)
    }

    @Test fun aFilmInALockedOrHiddenCategoryMayNotBeSent() = runTest {
        val p = db.providerDao().insert(dev.blune.tellie.data.db.ProviderEntity(name = "p", type = dev.blune.tellie.data.db.ProviderType.M3U, url = "u", username = null,
            password = null, userAgent = null, streamFormat = dev.blune.tellie.data.model.StreamFormat.TS, epgOverrideUrls = emptyList(), lastSync = null))
        val vod = dev.blune.tellie.data.repo.FakeSource(vodCats = listOf("open", "locked", "hidden").map { dev.blune.tellie.data.model.Category(it, it, dev.blune.tellie.data.model.Kind.MOVIE) },
            movieList = listOf("open", "locked", "hidden").map { dev.blune.tellie.data.model.Movie(it, it, "$it film", null, null, null, "http://s/$it") })
        dev.blune.tellie.data.repo.CatalogueSync(db).sync(p, vod)
        val sql = db.openHelper.writableDatabase
        sql.execSQL("UPDATE category SET parentalLock = 1 WHERE remoteId = 'locked'")
        sql.execSQL("UPDATE category SET hidden = 1 WHERE remoteId = 'hidden'")
        val ids = db.movieDao().byProvider(p).associate { it.remoteId to it.id }
        val (tmdb, _) = tmdb()
        assertEquals("open film", tmdb.nameToSend(ids.getValue("open")))
        assertNull(tmdb.nameToSend(ids.getValue("locked")))
        assertNull(tmdb.nameToSend(ids.getValue("hidden")))
    }
}
