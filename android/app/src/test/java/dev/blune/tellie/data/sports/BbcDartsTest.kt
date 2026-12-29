package dev.blune.tellie.data.sports

import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** The shape of BBC Sport's scores answer, cut down: a finished match, one to come, and one with no start time. */
class BbcDartsTest {
    private val darts = leagueById("darts/4554")!!
    private val answer = Json.parseToJsonElement("""
    {"eventGroups":[{"displayLabel":"Saturday 19th December 2026","secondaryGroups":[{"displayLabel":"World Darts Championship - Round of 128","events":[
      {"id":"EVP1","startDateTime":"2026-12-19T12:45:00.000+00:00","status":"PostEvent",
       "tournament":{"name":"PDC World Championship"},"round":{"fullName":"Round of 128"},
       "home":{"id":"PP1","fullName":"Brendan Dolan","score":"2","runningScores":{"fulltime":{"value":"2"}}},
       "away":{"id":"PP2","fullName":"Ryuta Arihara","score":"3","runningScores":{"fulltime":{"value":"3"}}}},
      {"id":"EVP2","startDateTime":"2026-12-19T19:15:00.000+00:00","status":"PreEvent",
       "tournament":{"name":"PDC World Championship"},"round":{"fullName":"Round of 128"},
       "home":{"id":"PP3","fullName":"Mickey Mansell","score":"-"},
       "away":{"id":"PP4","fullName":"Cameron Crabtree","score":"-"}},
      {"id":"EVP3","status":"PreEvent","home":{"fullName":"No"},"away":{"fullName":"Time"}}
    ]}]}]}
    """)

    @Test fun matchesBecomeGamesWithScoresOnlyOncePlayed() {
        val games = parseBbc(answer, darts)
        assertEquals(listOf("bbcEVP1", "bbcEVP2"), games.map { it.id }) // the one without a start is dropped, not guessed
        val played = games[0]
        assertEquals(GameState.POST, played.state)
        assertEquals("FT", played.detail)
        assertEquals(listOf("Brendan Dolan", "Ryuta Arihara"), listOf(played.home.name, played.away.name))
        assertEquals(listOf("2", "3"), listOf(played.home.score, played.away.score))
        assertEquals("PDC World Championship · Round of 128", played.leagueName)
        assertEquals(java.time.Instant.parse("2026-12-19T12:45:00Z").toEpochMilli(), played.start)

        val coming = games[1]
        assertEquals(GameState.PRE, coming.state)
        assertNull(coming.home.score) // "-" is no score
        assertEquals("", coming.detail) // the screen shows the local kick-off time
    }

    @Test fun anythingElseGivesNoGamesInsteadOfAnError() {
        assertTrue(parseBbc(Json.parseToJsonElement("{}"), darts).isEmpty())
        assertTrue(parseBbc(Json.parseToJsonElement("""{"eventGroups":null}"""), darts).isEmpty())
    }

    @Test fun onlyDartsIsFedByBbc() {
        assertEquals(listOf("darts/4554"), LEAGUES.filter { it.bbc && it.sport == Sport.DARTS }.map { it.id })
    }
}
