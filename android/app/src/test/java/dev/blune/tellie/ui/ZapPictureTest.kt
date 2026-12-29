package dev.blune.tellie.ui

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.media3.common.Player
import dev.blune.tellie.player.isLoading
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** A channel change keeps the old picture, so the spinner only comes up when loading takes a while. */
@RunWith(RobolectricTestRunner::class)
class ZapPictureTest {
    @get:Rule val rule = createComposeRule()

    private var buffering by mutableStateOf(false)
    private var channel by mutableStateOf(1L)
    private var shown = false

    /** The change just made is announced first, so the wait starts now and not after the clock has moved on. */
    private fun after(ms: Long) { androidx.compose.runtime.snapshots.Snapshot.sendApplyNotifications(); rule.mainClock.advanceTimeBy(ms); rule.waitForIdle() }

    private fun start() {
        rule.mainClock.autoAdvance = false
        rule.setContent { shown = slowLoading(buffering, channel) }
    }

    @Test
    fun spinnerWaitsForAQuickChange() {
        start()
        buffering = true; after(1_000)
        assertFalse(shown)
        buffering = false; after(1_000)
        assertFalse(shown)
    }

    @Test
    fun spinnerComesUpWhenLoadingIsSlowAndGoesWhenDone() {
        start()
        buffering = true; after(1_700)
        assertTrue(shown)
        buffering = false; after(100)
        assertFalse(shown)
    }

    @Test
    fun eachChannelGetsItsOwnWait() {
        start()
        buffering = true; after(1_000)
        channel = 2L; after(1_000)
        assertFalse(shown)
        after(700)
        assertTrue(shown)
    }

    /** Between a live channel's automatic retries the player is idle: still loading, or the old picture just sits there. */
    @Test
    fun aRetryWaitCountsAsLoading() {
        assertTrue(isLoading(Player.STATE_BUFFERING, live = true, failed = false))
        assertTrue(isLoading(Player.STATE_IDLE, live = true, failed = true))
        assertFalse(isLoading(Player.STATE_IDLE, live = true, failed = false)) // stopped
        assertFalse(isLoading(Player.STATE_IDLE, live = false, failed = true)) // films as before
        assertFalse(isLoading(Player.STATE_READY, live = true, failed = false))
    }
}
