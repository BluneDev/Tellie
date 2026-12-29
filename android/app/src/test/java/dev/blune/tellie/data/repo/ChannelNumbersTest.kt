package dev.blune.tellie.data.repo

import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.CategoryEntity
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.SortBy
import dev.blune.tellie.data.db.inMemoryDb
import dev.blune.tellie.data.db.insertTestProvider
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.parental.AdultFilter

/** Sort by channel number, numbers from 1 in each category, and the All Channels category. */
@RunWith(RobolectricTestRunner::class)
class ChannelNumbersTest {
    private lateinit var db: AppDatabase
    private lateinit var repo: RailRepository

    @Before fun setUp() { db = inMemoryDb(); repo = RailRepository(db) }
    @After fun tearDown() { AdultFilter.hide.value = false; db.close() }

    private fun channel(name: String, number: Int?, custom: Int? = null, id: Long = 0, category: Long? = null, provider: Long = 1) =
        ChannelEntity(id = id, providerId = provider, categoryId = category, remoteId = name, name = name, logo = null, number = number,
            tvgId = null, streamUrl = "http://s/$name", customNumber = custom)

    private suspend fun cat(p: Long, name: String, order: Int, hidden: Boolean = false): Long {
        db.categoryDao().upsert(listOf(CategoryEntity(providerId = p, kind = Kind.LIVE, remoteId = name, name = name, sortOrder = order, hidden = hidden)))
        return db.categoryDao().byRemoteIds(p, Kind.LIVE).single { it.remoteId == name }.id
    }

    private suspend fun add(p: Long, category: Long, vararg channels: ChannelEntity) =
        db.channelDao().upsert(channels.map { it.copy(providerId = p, categoryId = category) })

    @Test
    fun sortByNumberUsesTheNumberYouGaveThenThePlaylists() {
        val list = listOf(channel("c", 30, id = 1), channel("none", null, id = 2), channel("a", 90, custom = 5, id = 3), channel("b", 10, id = 4))

        val sorted = ChannelSort.sorted(list, SortBy.NUMBER, emptyList())

        assertEquals(listOf("a", "b", "c", "none"), sorted.map { it.name })
    }

    @Test
    fun numberedByPlaceCountsFromOneWhateverThePlaylistSays() {
        val list = listOf(channel("a", 501), channel("b", null), channel("c", 7, custom = 90))

        val numbered = numberedByPlace(list)

        assertEquals(listOf(1, 2, 3), numbered.map { it.customNumber ?: it.number })
        assertEquals(listOf("a", "b", "c"), numbered.map { it.name })
    }

    @Test
    fun aDialledNumberIsThePlaceInTheListWhenCountingFromOne() {
        val list = listOf(channel("a", 501), channel("b", 1))

        assertEquals("b", channelAtPlace(list, 2)?.name)
        assertEquals(null, channelAtPlace(list, 0))
        assertEquals(null, channelAtPlace(list, 3))
    }

    @Test
    fun theChannelOnShowTakesTheNumberTheListGivesIt() {
        val playing = channel("b", 502, id = 2)
        val list = numberedByPlace(listOf(channel("a", 501, id = 1), playing))

        assertEquals(2, numberAsIn(playing, list).customNumber)
        assertEquals(null, numberAsIn(numberAsIn(playing, list), listOf(playing)).customNumber) // counting from 1 turned off again
        assertEquals(playing, numberAsIn(playing, listOf(channel("x", 9, id = 9))))           // not in the list shown: left alone
    }

    @Test
    fun allChannelsIsOnlyListedWhenAskedFor() = runTest {
        val p = db.insertTestProvider()
        add(p, cat(p, "News", 0), channel("a", 1), channel("b", 2))
        add(p, cat(p, "Sport", 1), channel("c", 3))

        assertEquals(false, repo.rail(p).first().any { it.entry == RailEntry.All })

        val rail = repo.rail(p, all = true).first()
        assertEquals(listOf(RailEntry.All.key, "News", "Sport"), rail.map { (it.entry as? RailEntry.Provider)?.category?.name ?: it.entry.key })
        assertEquals(3, rail.first().count)
    }

    @Test
    fun allChannelsHoldsTheShownCategoriesInOrder() = runTest {
        val p = db.insertTestProvider()
        add(p, cat(p, "Sport", 1), channel("s", 1))
        add(p, cat(p, "News", 0), channel("n2", 8), channel("n1", 4))
        add(p, cat(p, "Gone", 2, hidden = true), channel("g", 2))
        add(p, cat(p, "XXX", 3), channel("x", 3))
        AdultFilter.hide.value = true

        val channels = repo.channels(p, RailEntry.All).first()

        assertEquals(listOf("n1", "n2", "s"), channels.map { it.name })
        assertEquals(3, repo.rail(p, all = true).first().single { it.entry == RailEntry.All }.count)
    }
}
