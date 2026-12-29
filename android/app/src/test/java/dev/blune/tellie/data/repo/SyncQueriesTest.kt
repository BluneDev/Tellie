package dev.blune.tellie.data.repo

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.insertTestProvider
import dev.blune.tellie.data.model.Category
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.Movie
import dev.blune.tellie.data.model.Series
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SyncQueriesTest {
    /** The playlist's settings were read once for every film and series: most of the time of a big playlist's update. */
    @Test fun thePlaylistIsNotReadForEveryTitle() = runTest {
        val reads = java.util.concurrent.atomic.AtomicInteger()
        val db = Room.inMemoryDatabaseBuilder(ApplicationProvider.getApplicationContext(), AppDatabase::class.java).allowMainThreadQueries()
            .setQueryCallback({ sql, _ -> if ("FROM provider" in sql) reads.incrementAndGet() }, { it.run() }).build()
        val p = db.insertTestProvider()
        CatalogueSync(db).sync(p, FakeSource(vodCats = listOf(Category("2", "Films", Kind.MOVIE)), movieList = (1..200).map { Movie("m$it", "2", "Film $it", null, null, null, null) },
            seriesCats = listOf(Category("3", "Shows", Kind.SERIES)), seriesList = (1..200).map { Series("s$it", "3", "Show $it", null, null, null) }))
        assertTrue("${reads.get()} reads of the playlist", reads.get() < 20)
        db.close()
    }
}
