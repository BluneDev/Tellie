package dev.blune.tellie.data.db

import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.repo.ChannelSort
import dev.blune.tellie.data.repo.RailEntry
import dev.blune.tellie.data.settings.SettingsRepository
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ChannelOrderTest {
    private lateinit var db: AppDatabase
    @get:Rule val tmp = TemporaryFolder()

    @Before fun setUp() { db = inMemoryDb() }
    @After fun tearDown() { db.close() }

    private suspend fun channels(p: Long): List<ChannelEntity> {
        db.channelDao().upsert((1..3).map { ChannelEntity(providerId = p, categoryId = null, remoteId = "$it", name = "$it", logo = null,
            number = null, tvgId = null, streamUrl = "http://s/$it") })
        return db.channelDao().byProvider(p).sortedBy { it.remoteId }
    }

    @Test fun groupMembersFollowSavedOrder() = runTest {
        val p = db.insertTestProvider()
        val (a, b, c) = channels(p)
        val g = db.customGroupDao().create(p, "Mine")
        listOf(a, b, c).forEach { db.customGroupDao().addChannel(g, it.id) }
        listOf(c, a, b).forEachIndexed { n, ch -> db.customGroupDao().setMemberOrder(g, ch.id, n) }
        assertEquals(listOf("3", "1", "2"), db.customGroupDao().observeChannels(g).first().map { it.remoteId })
    }

    @Test fun favouritesAreListedAsAddedNewOnesAtTheBottom() = runTest {
        val p = db.insertTestProvider()
        val (a, b, c) = channels(p)
        listOf(b, a, c).forEachIndexed { i, ch -> db.favouriteDao().add(FavouriteEntity(p, Kind.LIVE, ch.id, i + 1L)) }
        assertEquals(listOf("2", "1", "3"), db.channelDao().observeFavourites(p).first().map { it.remoteId })
        // With no Sort by chosen, the screen keeps that order rather than the playlist's.
        val settings = SettingsRepository(PreferenceDataStoreFactory.create(scope = backgroundScope) { tmp.newFile("f.preferences_pb") })
        assertEquals(SortBy.MANUAL, ChannelSort.observe(db, settings, p, RailEntry.Favourites).first())
    }

    @Test fun aFavouriteAddedAfterMovingOthersGoesToTheBottom() = runTest {
        val p = db.insertTestProvider()
        val (a, b, c) = channels(p)
        listOf(a, b).forEachIndexed { i, ch -> db.favouriteDao().add(FavouriteEntity(p, Kind.LIVE, ch.id, i + 1L)) }
        listOf(b, a).forEachIndexed { n, ch -> db.favouriteDao().setSortOrder(p, Kind.LIVE, ch.id, n) }
        db.favouriteDao().add(FavouriteEntity(p, Kind.LIVE, c.id, 3))
        assertEquals(listOf("2", "1", "3"), db.channelDao().observeFavourites(p).first().map { it.remoteId })
    }

    @Test fun theFirstFavouriteIsTheOneAtTheTopOfTheListAsSorted() = runTest {
        val p = db.insertTestProvider()
        val (a, b, c) = channels(p)
        listOf(c, b, a).forEachIndexed { i, ch -> db.favouriteDao().add(FavouriteEntity(p, Kind.LIVE, ch.id, i + 1L)) }
        val settings = SettingsRepository(PreferenceDataStoreFactory.create(scope = backgroundScope) { tmp.newFile("g.preferences_pb") })
        assertEquals("3", ChannelSort.shownFavourites(db, settings, p, emptyList()).first().remoteId)
        settings.update { it.copy(favouritesSortBy = SortBy.AZ) }
        assertEquals("1", ChannelSort.shownFavourites(db, settings, p, emptyList()).first().remoteId)
    }
}
