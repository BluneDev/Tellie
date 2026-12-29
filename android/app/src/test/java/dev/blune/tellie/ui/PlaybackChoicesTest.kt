package dev.blune.tellie.ui

import androidx.media3.common.TrackSelectionParameters
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.player.audioParams
import dev.blune.tellie.ui.live.ChannelHistory
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Back to the last channel, starting on a favourite, and the language films are played in. */
@RunWith(RobolectricTestRunner::class)
class PlaybackChoicesTest {
    @Test fun theLastChannelIsTheOneWatchedBeforeThisOne() {
        val h = ChannelHistory<String> { it }
        h.played("a")
        h.played("a") // the same one again is not a change
        assertNull(h.last())
        h.played("b")
        assertEquals("a", h.last())
        h.played(h.last()!!) // flipping back
        assertEquals("b", h.last())
        h.played("c")
        h.step(1) // back to "a" with the arrows: the one just left is "c"
        assertEquals("c", h.last())
        h.clear()
        assertNull(h.last())
    }

    private fun channel(id: Long, provider: Long) = ChannelEntity(id = id, providerId = provider, categoryId = null, remoteId = "$id",
        name = "C$id", logo = null, number = null, tvgId = null, streamUrl = "http://h/$id")

    @Test fun startingOnTheFirstFavouriteNeedsTheSwitchAndAFavouriteOfThisPlaylist() {
        val s = AppSettings(lastLiveChannelId = 9, startOnFavourite = true)
        val favourites = listOf(channel(3, provider = 2), channel(4, provider = 1))

        assertEquals(4L, startingOn(s, favourites, active = 1).lastLiveChannelId)
        assertEquals("fav", startingOn(s, favourites, active = 1).lastLiveEntryKey) // Up and Down go through Favourites
        assertEquals(9L, startingOn(s, emptyList(), active = 1).lastLiveChannelId)
        assertEquals(9L, startingOn(s.copy(startOnFavourite = false), favourites, active = 1).lastLiveChannelId)
        assertEquals(9L, startingOn(s.copy(lastChannelOnStart = false), favourites, active = 1).lastLiveChannelId)
    }

    @Test fun filmsAskForTheChosenLanguageAndLiveChannelsDoNot() {
        val base = TrackSelectionParameters.Builder().build()

        assertEquals(listOf("fr"), audioParams(base, vod = true, language = "fr").preferredAudioLanguages.toList())
        assertEquals(emptyList<String>(), audioParams(base, vod = false, language = "fr").preferredAudioLanguages.toList())
        assertEquals(emptyList<String>(), audioParams(base, vod = true, language = null).preferredAudioLanguages.toList())
    }
}
