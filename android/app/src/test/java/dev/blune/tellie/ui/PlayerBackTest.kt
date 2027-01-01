package dev.blune.tellie.ui

import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.viewinterop.AndroidView
import androidx.media3.ui.PlayerView
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class PlayerBackTest {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()

    private fun idle() {
        org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idleFor(java.time.Duration.ofSeconds(2))
        rule.waitForIdle()
    }
    private fun back() { rule.runOnUiThread { rule.activity.onBackPressedDispatcher.onBackPressed() }; idle() }

    /** On a film, Back puts the controls away first; only the next one leaves. */
    @Test
    fun backHidesTheControlsBeforeLeaving() {
        var left = 0
        var view: PlayerView? = null
        rule.setContent {
            BackHandler { left++ }
            var shownView by remember { mutableStateOf<PlayerView?>(null) }
            AndroidView(factory = { ctx -> PlayerView(ctx).also { view = it; shownView = it } })
            BackHidesControls(shownView)
        }
        rule.runOnUiThread { view!!.showController() }
        idle()

        back()
        assertEquals(0, left)
        assertFalse(view!!.isControllerFullyVisible)

        back()
        assertEquals(1, left)
    }
}
