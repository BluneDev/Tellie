package dev.blune.tellie.ui.live

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.ui.Modifier
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.performClick
import androidx.compose.ui.unit.dp
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** The panel stays hidden while the button bar is open, so the football button has to close the bar or nothing seems to happen. */
@RunWith(RobolectricTestRunner::class)
class ScoreboardCogTest {
    @get:Rule val rule = createComposeRule()

    @Test fun theFootballButtonSwitchesTheScoreboardAndClosesTheBar() {
        val did = mutableListOf<String>()
        rule.setContent { Box(Modifier.size(100.dp)) { ScoreboardCog(toggle = { did += "toggle" }, close = { did += "close" }) } }
        rule.onNodeWithContentDescription("Scoreboard").performClick()
        assertEquals(listOf("toggle", "close"), did)
    }
}
