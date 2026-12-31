package dev.blune.tellie.data.db

import dev.blune.tellie.ui.live.moveUserCategory
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Your categories from several playlists are one list: new ones go to its end and any of them can move past any other. */
@RunWith(RobolectricTestRunner::class)
class UserCategoryOrderTest {
    private lateinit var db: AppDatabase

    @Before fun setUp() { db = inMemoryDb() }
    @After fun tearDown() { db.close() }

    private suspend fun names(p: Long, global: Boolean = true) = db.customGroupDao().listed(p, global).first().map { it.name }

    @Test fun aNewCategoryGoesAfterThoseOfOtherPlaylists() = runTest {
        val one = db.insertTestProvider("one"); val two = db.insertTestProvider("two")
        db.customGroupDao().create(one, "Zebra")
        db.customGroupDao().create(two, "Apple")
        assertEquals(listOf("Zebra", "Apple"), names(one))
    }

    @Test fun aCategoryMovesPastOneFromAnotherPlaylist() = runTest {
        val one = db.insertTestProvider("one"); val two = db.insertTestProvider("two")
        db.customGroupDao().create(one, "A")
        db.customGroupDao().create(two, "B")
        val c = db.customGroupDao().create(one, "C")
        moveUserCategory(db, one, global = true, id = c, delta = -1) { true }
        assertEquals(listOf("A", "C", "B"), names(one))
        moveUserCategory(db, one, global = true, id = c, delta = -1) { true }
        assertEquals(listOf("C", "A", "B"), names(one))
    }

    /** A backup names channels by the provider's own ids, which repeat between playlists: another playlist's channel must not go in as one of this one's. */
    @Test fun aBackupNamesOnlyTheCategorysOwnPlaylistsChannels() = runTest {
        val one = db.insertTestProvider("one"); val two = db.insertTestProvider("two")
        fun ch(p: Long, r: String) = ChannelEntity(providerId = p, categoryId = null, remoteId = r, name = r, logo = null, number = null, tvgId = null, streamUrl = "http://s/$r")
        db.channelDao().upsert(listOf(ch(one, "1"), ch(two, "2")))
        val g = db.customGroupDao().create(one, "Mine")
        db.customGroupDao().addChannel(g, db.channelDao().byProvider(one).single().id)
        db.customGroupDao().addChannel(g, db.channelDao().byProvider(two).single().id)
        assertEquals(listOf("1"), db.customGroupDao().memberRemoteIds(g))
    }

    /** Saved before: every playlist numbered its own from 0, so the numbers clash. A move sorts them out. */
    @Test fun clashingNumbersFromBeforeStillMove() = runTest {
        val one = db.insertTestProvider("one"); val two = db.insertTestProvider("two")
        val a = db.customGroupDao().create(one, "A")
        val b = db.customGroupDao().create(two, "B")
        db.customGroupDao().setSortOrder(a, 0); db.customGroupDao().setSortOrder(b, 0)
        moveUserCategory(db, one, global = true, id = b, delta = -1) { true }
        assertEquals(listOf("B", "A"), names(one))
    }

    @Test fun withTheSwitchOffOnlyThisPlaylistsAreListedAndMoved() = runTest {
        val one = db.insertTestProvider("one"); val two = db.insertTestProvider("two")
        db.customGroupDao().create(one, "A")
        db.customGroupDao().create(two, "B")
        val c = db.customGroupDao().create(one, "C")
        moveUserCategory(db, one, global = false, id = c, delta = -1) { true }
        assertEquals(listOf("C", "A"), names(one, global = false))
    }

    @Test fun aMoveStepsOnlyOverCategoriesShownInTheSamePlace() = runTest {
        val one = db.insertTestProvider("one"); val two = db.insertTestProvider("two")
        val a = db.customGroupDao().create(one, "A")
        val hidden = db.customGroupDao().create(two, "Empty")
        val top = db.customGroupDao().create(two, "Top")
        val c = db.customGroupDao().create(one, "C")
        db.customGroupDao().setPlacement(top, GroupPlacement.TOP)
        moveUserCategory(db, one, global = true, id = c, delta = -1) { it != hidden }
        assertEquals(listOf(c, a), db.customGroupDao().listed(one, true).first().filter { it.id == a || it.id == c }.map { it.id })
    }
}
