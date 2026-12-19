package dev.blune.tellie.data.sports

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ScoreboardTest {
    private val league = LEAGUES.first { it.id == "soccer/eng.1" }
    private fun side(id: String, name: String, score: String? = null) = Side(id, name, name, name.take(3).uppercase(), null, score)
    private fun game(home: Side, away: Side, state: GameState = GameState.IN, id: String = "g") =
        Game(id, league, "League", null, 1_000L, state, "63'", home, away, emptyList())
    private fun row(rank: Int, id: String, name: String, p: Int, w: Int, d: Int, l: Int, gd: String, pts: Int, zone: String? = null) =
        TableRow(rank, side(id, name), mapOf("gamesPlayed" to "$p", "wins" to "$w", "ties" to "$d", "losses" to "$l", "pointDifferential" to gd, "points" to "$pts"), zone)
    private fun table() = listOf(
        row(1, "1", "Alpha", 10, 8, 1, 1, "+12", 25, "81D6AC"), row(2, "2", "Bravo", 10, 7, 2, 1, "+9", 23),
        row(3, "3", "Charlie", 10, 6, 3, 1, "+5", 21), row(4, "4", "Delta", 10, 1, 1, 8, "-14", 4, "FF7F84"),
    )

    @Test fun lineShowsTheScoreOnceStarted() {
        assertEquals("Alpha 2-1 Bravo", Scoreboard.line(game(side("1", "Alpha", "2"), side("2", "Bravo", "1")), false).text)
        val pre = Scoreboard.line(game(side("1", "Alpha"), side("2", "Bravo"), GameState.PRE), false) { "15:00" }
        assertEquals("Alpha v Bravo", pre.text); assertEquals("15:00", pre.detail); assertFalse(pre.live)
        assertTrue(Scoreboard.line(game(side("1", "A", "0"), side("2", "B", "0")), true).let { it.live && it.watching })
    }

    @Test fun aGoalMovesTheTable() {
        val t = Scoreboard.liveTable(table(), listOf(game(side("3", "Charlie", "1"), side("2", "Bravo", "0"))))
        assertEquals(listOf("Alpha", "Charlie", "Bravo", "Delta"), t.map { it.team.name })
        assertEquals(listOf(1, 2, 3, 4), t.map { it.rank })
        val c = t.single { it.team.name == "Charlie" }
        assertEquals(listOf("11", "7", "24", "+6"), listOf("gamesPlayed", "wins", "points", "pointDifferential").map { c.stats[it] })
        val b = t.single { it.team.name == "Bravo" }
        assertEquals(listOf("11", "2", "23", "+8"), listOf("gamesPlayed", "losses", "points", "pointDifferential").map { b.stats[it] })
    }

    @Test fun aDrawGivesAPointEachAndZonesStayWithThePlace() {
        val t = Scoreboard.liveTable(table(), listOf(game(side("1", "Alpha", "2"), side("4", "Delta", "2"))))
        assertEquals("26", t[0].stats["points"]); assertEquals("5", t.last().stats["points"])
        assertEquals("81D6AC", t.first().zone); assertEquals("FF7F84", t.last().zone)
    }

    @Test fun gamesNotUnderWayOrNotInTheTableChangeNothing() {
        val before = table()
        assertEquals(before, Scoreboard.liveTable(before, listOf(game(side("3", "Charlie", "1"), side("2", "Bravo", "0"), GameState.POST))))
        assertEquals(before, Scoreboard.liveTable(before, listOf(game(side("90", "Zulu", "3"), side("91", "Yankee", "0")))))
        assertTrue(Scoreboard.liveTable(emptyList(), listOf(game(side("3", "C", "1"), side("2", "B", "0")))).isEmpty())
    }

    @Test fun windowCentresOnTheWatchedClubs() {
        val rows = (1..20).map { row(it, "$it", "Club$it", 10, 5, 0, 5, "0", 30 - it) }
        assertEquals((1..5).toList(), Scoreboard.window(rows, emptySet(), 5).map { it.rank })
        assertEquals((8..12).toList(), Scoreboard.window(rows, setOf("9", "11"), 5).map { it.rank })
        assertEquals((16..20).toList(), Scoreboard.window(rows, setOf("20"), 5).map { it.rank })
        assertEquals(4, Scoreboard.window(table(), setOf("2"), 10).size)
    }

    @Test fun gameOnFindsTheFixtureNamedInTheProgramme() {
        val a = game(side("1", "Arsenal"), side("2", "Chelsea"), id = "a"); val b = game(side("3", "Everton"), side("4", "Fulham"), id = "b")
        assertEquals("a", Scoreboard.gameOn("Premier League Football: Arsenal v Chelsea", listOf(b, a))?.id)
        assertEquals(null, Scoreboard.gameOn("Gardening Today", listOf(a, b)))
    }

    @Test fun orderPutsTheWatchedGameFirstThenLive() {
        val live = game(side("1", "A"), side("2", "B"), id = "live"); val done = game(side("3", "C"), side("4", "D"), GameState.POST, "done"); val pre = game(side("5", "E"), side("6", "F"), GameState.PRE, "pre")
        assertEquals(listOf("live", "pre", "done"), Scoreboard.order(listOf(done, pre, live), null).map { it.id })
        assertEquals(listOf("done", "live", "pre"), Scoreboard.order(listOf(done, pre, live), done).map { it.id })
    }
}
