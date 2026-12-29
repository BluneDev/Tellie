package dev.blune.tellie.data.sports

import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Test

/** Super League comes from the same scores data as darts, which holds every rugby league competition at once. */
class SuperLeagueTest {
    private val day = """
    { "eventGroups": [ { "secondaryGroups": [ { "events": [
      { "id": "a", "startDateTime": "2026-09-04T18:00:00.000+01:00", "status": "PostEvent", "tournament": { "urn": "urn:bbc:sportsdata:rugby-league:tournament:super-league", "name": "Betfred Super League" },
        "home": { "fullName": "Harbour Hawks", "score": "30" }, "away": { "fullName": "Meadow Bulls", "score": "12" } },
      { "id": "b", "startDateTime": "2026-09-04T18:00:00.000+01:00", "status": "PostEvent", "tournament": { "urn": "urn:bbc:sportsdata:rugby-league:tournament:womens-super-league" },
        "home": { "fullName": "Other Side", "score": "4" }, "away": { "fullName": "Another", "score": "6" } }
    ] } ] } ] }
    """

    @Test fun itIsOfferedAndOnlyItsOwnGamesAreListed() {
        val league = LEAGUES.single { it.name == "Super League" }
        val game = parseBbc(Json.parseToJsonElement(day), league).single()

        assertEquals("Harbour Hawks" to "30", game.home.name to game.home.score)
        assertEquals("Meadow Bulls" to "12", game.away.name to game.away.score)
        assertEquals(GameState.POST, game.state)
    }
}
