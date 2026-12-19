package dev.blune.tellie.ui.sports

import dev.blune.tellie.data.sports.Game
import dev.blune.tellie.data.sports.GameState
import dev.blune.tellie.data.sports.League
import dev.blune.tellie.data.sports.Side
import dev.blune.tellie.data.sports.Sport
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class RemindableTest {
    private fun g(state: GameState, timed: Boolean = true) = Game("g", League(Sport.FOOTBALL, "eng.1", "Premier League"), "Premier League", null, 0, state, "",
        Side("362", "Aston Villa", "Villa", "AVL", null, null), Side("1", "B", "B", "B", null, null), emptyList(), timed = timed)
    private val villa = setOf("soccer:362")

    @Test fun followedTeamBeforeKickOff() = assertTrue(remindable(g(GameState.PRE), villa))
    @Test fun notFollowed() = assertFalse(remindable(g(GameState.PRE), setOf("soccer:9")))
    @Test fun alreadyOn() = assertFalse(remindable(g(GameState.IN), villa))
    @Test fun timeUnknown() = assertFalse(remindable(g(GameState.PRE, timed = false), villa))
}
