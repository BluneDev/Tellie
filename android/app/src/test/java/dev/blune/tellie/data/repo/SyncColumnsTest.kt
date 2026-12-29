package dev.blune.tellie.data.repo

import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.inMemoryDb
import dev.blune.tellie.data.db.insertTestProvider
import dev.blune.tellie.data.model.Category
import dev.blune.tellie.data.model.Channel
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.Movie
import dev.blune.tellie.data.model.Series
import dev.blune.tellie.data.source.Drm
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** New rows are written by hand-built statements, so every column is checked to arrive, over more rows than one statement takes. */
@RunWith(RobolectricTestRunner::class)
class SyncColumnsTest {
    private lateinit var db: AppDatabase

    @Before fun setUp() { db = inMemoryDb() }
    @After fun tearDown() { db.close() }

    @Test fun everyColumnOfANewItemIsStored() = runTest {
        val p = db.insertTestProvider()
        val channels = (1..250).map { Channel("c$it", "1", "Channel '$it' \"HD\"", "http://l/$it", it, "tv$it", "http://h/$it.ts", Drm("clearkey", "k$it"), 3, "shift|x$it") } +
            Channel("bare", null, "Bare", null, null, null, "http://h/bare.ts")
        val movies = (1..250).map { Movie("m$it", "2", "Film $it", "http://p/$it", 2000 + it % 20, 6.5, "http://h/$it.mkv", 1_000L + it) }
        val series = (1..250).map { Series("s$it", "3", "Show $it", "http://s/$it", 1999, 8.0, 2_000L + it) }
        CatalogueSync(db, now = { 77L }).sync(p, FakeSource(liveCats = listOf(Category("1", "UK", Kind.LIVE)), channels = channels,
            vodCats = listOf(Category("2", "Films", Kind.MOVIE)), movieList = movies + Movie("undated", null, "Undated", null, null, null, null),
            seriesCats = listOf(Category("3", "Shows", Kind.SERIES)), seriesList = series))

        val c = db.channelDao().byProvider(p).associateBy { it.remoteId }
        assertEquals(251, c.size)
        val one = c.getValue("c1")
        assertEquals(listOf("Channel '1' \"HD\"", "http://l/1", 1, "tv1", "http://h/1.ts", "clearkey", "k1", 3, "shift|x1", false),
            listOf(one.name, one.logo, one.number, one.tvgId, one.streamUrl, one.drmType, one.drmKey, one.archiveDays, one.catchupSource, one.hidden))
        assertEquals(db.categoryDao().byRemoteIds(p, Kind.LIVE).single { it.remoteId == "1" }.id, one.categoryId)
        assertEquals(listOf(null, null, null, null, null), c.getValue("bare").let { listOf(it.logo, it.number, it.tvgId, it.drmType, it.archiveDays) })

        val m = db.movieDao().byProvider(p).associateBy { it.remoteId }
        assertEquals(251, m.size)
        assertEquals(listOf("Film 1", "http://p/1", 2001, 6.5, "http://h/1.mkv", 1_001L), m.getValue("m1").let { listOf(it.name, it.poster, it.year, it.rating, it.streamUrl, it.addedAt) })
        assertEquals(listOf(null, null, null, null, 77L), m.getValue("undated").let { listOf(it.poster, it.year, it.rating, it.streamUrl, it.addedAt) })

        val s = db.seriesDao().byProvider(p).associateBy { it.remoteId }
        assertEquals(250, s.size)
        assertEquals(listOf("Show 1", "http://s/1", 1999, 8.0, 2_001L), s.getValue("s1").let { listOf(it.name, it.poster, it.year, it.rating, it.addedAt) })
    }
}
