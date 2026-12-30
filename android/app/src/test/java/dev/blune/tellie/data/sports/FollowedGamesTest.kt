package dev.blune.tellie.data.sports

import org.junit.Assert.assertEquals
import org.junit.Test

class FollowedGamesTest {
    private fun league(id: String) = LEAGUES.first { it.id == id }
    private fun game(id: String, league: String, home: String, away: String) = Game(
        id, league(league), league(league).name, null, 0L, GameState.PRE, "",
        Side(home, home, home, home, null, null), Side(away, away, away, away, null, null), emptyList(),
    )

    private val england = game("epl", "soccer/eng.1", "1", "2")
    private val portugal = game("liga", "soccer/por.1", "3", "4")
    private val europe = game("ucl", "soccer/uefa.champions", "1929", "5") // the followed team, in a competition not followed
    private val all = listOf(england, portugal, europe)

    @Test fun followedCompetitionsAndTheFollowedTeamAreAllThatShows() {
        val shown = followedOnly(all, Sport.FOOTBALL, setOf("soccer/por.1"), setOf("soccer:1929:Benfica"))
        assertEquals(listOf("liga", "ucl"), shown.map { it.id })
    }

    @Test fun withNoCompetitionFollowedForTheSportEverythingShows() {
        val shown = followedOnly(all, Sport.FOOTBALL, setOf("basketball/nba"), setOf("soccer:1929:Benfica"))
        assertEquals(listOf("epl", "liga", "ucl"), shown.map { it.id })
    }
}
