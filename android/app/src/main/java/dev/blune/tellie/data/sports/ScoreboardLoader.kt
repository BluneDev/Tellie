package dev.blune.tellie.data.sports

import dev.blune.tellie.data.settings.AppSettings
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter

/**
 * Builds what the Scoreboard on the picture shows for the channel being watched: today's football scores from ESPN (cached there),
 * the game the channel's programme names, and that league's table (worked out from the live scores when [AppSettings.scoreboardLiveTable] is on).
 */
class ScoreboardLoader(private val espn: EspnClient) {
    private val football get() = LEAGUES.filter { it.sport == Sport.FOOTBALL && !it.optIn }

    /** [programme]: the title and description of what the channel is showing now; blank when the guide has nothing. */
    suspend fun load(programme: String, s: AppSettings, now: Long = System.currentTimeMillis()): ScoreboardView? {
        val chosen = leagueById(s.scoreboardLeague)
        val followed = football.filter { it.id in s.sportsLeagues }
        val first = chosen?.let { listOf(it) } ?: followed.ifEmpty { football }
        var games = espn.day(first, LocalDate.now())?.value.orEmpty()
        var watched = Scoreboard.gameOn(programme, games)
        // The game is in a league that is not followed: look in every football league once (ESPN's answers are cached).
        if (watched == null && chosen == null && first.size != football.size && programme.isNotBlank()) {
            games = (games + espn.day(football, LocalDate.now())?.value.orEmpty()).distinctBy { it.id }
            watched = Scoreboard.gameOn(programme, games)
        }
        val league = chosen ?: watched?.league ?: games.firstOrNull { it.state == GameState.IN }?.league ?: first.first()
        val inLeague = games.filter { it.league == league }
        val showScores = s.scoreboardShow != "Table"
        val showTable = s.scoreboardShow != "Scores"
        val zone = ZoneId.systemDefault(); val clock = DateTimeFormatter.ofPattern("HH:mm")
        fun kickOff(t: Long) = clock.format(Instant.ofEpochMilli(t).atZone(zone))

        val scores = if (!showScores) emptyList() else Scoreboard.order(inLeague, watched).take(8).map { Scoreboard.line(it, it.id == watched?.id, ::kickOff) }
        val others = if (!showScores || !s.scoreboardOtherLeagues) emptyList() else Scoreboard.order(
            games.filter { it.league != league && (it.state == GameState.IN || (it.state == GameState.PRE && it.start - now in 0..3 * 3_600_000L)) }, null,
        ).take(6).map { Scoreboard.line(it, false, ::kickOff) }

        var live = false
        val table = if (!showTable || !league.table) emptyList() else runCatching {
            val tables = espn.standings(league).value
            val watching = listOfNotNull(watched?.home?.id, watched?.away?.id).toSet()
            val t = tables.firstOrNull { tb -> tb.rows.any { it.team.id in watching } } ?: tables.firstOrNull() ?: return@runCatching emptyList()
            val rows = if (s.scoreboardLiveTable && inLeague.any { it.state == GameState.IN }) { live = true; Scoreboard.liveTable(t.rows, inLeague) } else t.rows
            Scoreboard.tableLines(Scoreboard.window(rows, watching, s.scoreboardRows), watching)
        }.getOrDefault(emptyList())
        val view = ScoreboardView(league.name, scores, others, table, live && table.isNotEmpty())
        return view.takeUnless { it.isEmpty }
    }
}
