package dev.blune.tellie.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SleepTimerTest {
    private var now = 1_000_000L
    private fun timer() = SleepTimer { now }
    private val minute = 60_000L

    @Test fun poll_is_false_before_the_time() { val t = timer(); t.start(15 * minute); now += 14 * minute; assertFalse(t.poll()) }
    @Test fun poll_is_true_once_at_the_time_then_false() { val t = timer(); t.start(15 * minute); now += 15 * minute; assertTrue(t.poll()); assertFalse(t.poll()); assertNull(t.remainingMs()) }
    @Test fun warns_once_in_the_last_minute() {
        val t = timer(); t.start(15 * minute); now += 14 * minute - 1; assertFalse(t.warn()); now += 1
        assertTrue(t.warn()); assertFalse(t.warn())
        t.start(minute); assertTrue(t.warn())
        t.start(5 * minute); now += 6 * minute; assertFalse(t.warn())
    }
    @Test fun cancel_stops_it() { val t = timer(); t.start(15 * minute); t.cancel(); now += 60 * minute; assertFalse(t.poll()) }
    @Test fun starting_again_replaces_the_old_time() { val t = timer(); t.start(15 * minute); t.start(60 * minute); now += 30 * minute; assertFalse(t.poll()); assertEquals(30 * minute, t.remainingMs()) }
    @Test fun remaining_counts_down() { val t = timer(); t.start(15 * minute); now += minute; assertEquals(14 * minute, t.remainingMs()) }
}
