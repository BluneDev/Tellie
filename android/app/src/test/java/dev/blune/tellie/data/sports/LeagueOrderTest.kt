package dev.blune.tellie.data.sports

import org.junit.Assert.assertEquals
import org.junit.Test

class LeagueOrderTest {
    private val football = LEAGUES.filter { it.sport == Sport.FOOTBALL }.take(4)
    private val ids = football.map { it.id }

    @Test fun withNoSavedOrderFollowedLeaguesComeFirstInTheUsualOrder() {
        val shown = orderLeagues(football, emptyList(), setOf(ids[2], ids[1]))
        assertEquals(listOf(ids[1], ids[2], ids[0], ids[3]), shown.map { it.id })
    }

    @Test fun aSavedOrderWinsAndTheRestFollow() {
        val shown = orderLeagues(football, listOf(ids[3], ids[0]), setOf(ids[2]))
        assertEquals(listOf(ids[3], ids[0], ids[2], ids[1]), shown.map { it.id })
    }

    @Test fun movingPutsTheLeagueAtThatPlace() {
        assertEquals(listOf("c", "a", "b", "d"), moveLeague(emptyList(), listOf("a", "b", "c", "d"), "c", 0))
        assertEquals(listOf("b", "c", "a", "d"), moveLeague(emptyList(), listOf("a", "b", "c", "d"), "a", 2))
        assertEquals(listOf("b", "c", "d", "a"), moveLeague(emptyList(), listOf("a", "b", "c", "d"), "a", 99))
        assertEquals(listOf("d", "a", "b", "c"), moveLeague(emptyList(), listOf("a", "b", "c", "d"), "d", -5))
    }

    @Test fun movingKeepsOtherSportsLeaguesAfterTheShownOnes() {
        assertEquals(listOf("b", "a", "x", "y"), moveLeague(listOf("x", "a", "y", "b"), listOf("a", "b"), "b", 0))
    }

    @Test fun aLeagueThatIsNotShownChangesNothing() {
        assertEquals(listOf("a", "b"), moveLeague(emptyList(), listOf("a", "b"), "zzz", 0))
    }
}
