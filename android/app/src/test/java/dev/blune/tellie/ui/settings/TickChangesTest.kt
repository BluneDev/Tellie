package dev.blune.tellie.ui.settings

import org.junit.Assert.assertEquals
import org.junit.Test

/** Manage channels, select mode: a tick means shown; Save writes only what differs. */
class TickChangesTest {
    private val channels = listOf(1L to false, 2L to false, 3L to true) // id to hidden now

    @Test
    fun untickingHidesAndTickingShows() =
        assertEquals(listOf(1L) to listOf(3L), tickChanges(channels, mapOf(1L to false, 3L to true)))

    @Test
    fun unselectAllHidesEveryShownChannel() =
        assertEquals(listOf(1L, 2L) to emptyList<Long>(), tickChanges(channels, mapOf(1L to false, 2L to false, 3L to false)))

    /** A channel never ticked or unticked (one that arrived while selecting, say) is left alone. */
    @Test
    fun untouchedChannelsStayAsTheyAre() = assertEquals(emptyList<Long>() to emptyList<Long>(), tickChanges(channels, emptyMap()))
}
