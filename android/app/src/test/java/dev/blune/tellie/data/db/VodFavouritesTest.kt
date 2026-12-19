package dev.blune.tellie.data.db

import dev.blune.tellie.data.model.Kind
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class VodFavouritesTest {
    private lateinit var db: AppDatabase
    @Before fun setUp() { db = inMemoryDb() }
    @After fun tearDown() { db.close() }

    @Test fun filmsAndSeriesOfEveryPlaylistButNotChannels() = runTest {
        val a = db.insertTestProvider("a"); val b = db.insertTestProvider("b")
        db.favouriteDao().add(FavouriteEntity(a, Kind.MOVIE, 1, 1))
        db.favouriteDao().add(FavouriteEntity(b, Kind.SERIES, 2, 2))
        db.favouriteDao().add(FavouriteEntity(a, Kind.LIVE, 3, 3))
        assertEquals(setOf(Kind.MOVIE to 1L, Kind.SERIES to 2L), db.favouriteDao().observeVod().first().map { it.kind to it.itemId }.toSet())
        db.favouriteDao().remove(a, Kind.MOVIE, 1)
        assertEquals(setOf(Kind.SERIES to 2L), db.favouriteDao().observeVod().first().map { it.kind to it.itemId }.toSet())
    }
}
