package dev.blune.tellie.data.sports

/** One game as a line on the picture: "Arsenal 2-1 Chelsea". [watching]: the game on the channel being watched. */
data class ScoreLine(val text: String, val detail: String, val live: Boolean, val final: Boolean, val watching: Boolean)

/** One row of the league table on the picture. [zone]: ESPN's colour for the place, "81D6AC". */
data class TableLine(val rank: Int, val name: String, val played: String, val diff: String, val points: String, val zone: String?, val watching: Boolean)

/** Everything the panel draws. [tableIsLive]: the table is the one the scores would make, not ESPN's own. */
data class ScoreboardView(val leagueName: String, val scores: List<ScoreLine>, val others: List<ScoreLine>, val table: List<TableLine>, val tableIsLive: Boolean = false) {
    val isEmpty get() = scores.isEmpty() && others.isEmpty() && table.isEmpty()
}

/** What the Scoreboard on the picture shows: pure, so it can be tested without a phone or a TV. */
object Scoreboard {
    private fun Side.label() = short.ifEmpty { name }

    /** "Arsenal 2-1 Chelsea" for a game under way or finished, "Arsenal v Chelsea" with the kick-off before it starts. */
    fun line(g: Game, watching: Boolean, kickOff: (Long) -> String = { "" }): ScoreLine {
        val h = g.home.score; val a = g.away.score
        val started = g.state != GameState.PRE && h != null && a != null
        val text = if (started) "${g.home.label()} $h-$a ${g.away.label()}" else "${g.home.label()} v ${g.away.label()}"
        val detail = when (g.state) { GameState.PRE -> kickOff(g.start); GameState.IN -> g.detail; GameState.POST -> g.detail.ifEmpty { "FT" } }
        return ScoreLine(text, detail, g.state == GameState.IN, g.state == GameState.POST, watching)
    }

    /** The game on [text] (a programme's title and description), if any of [games] is named in it. */
    fun gameOn(text: String, games: List<Game>): Game? = if (text.isBlank()) null else games.filter { it.race == null }
        .mapNotNull { g -> gameMatch(text, g.home, g.away)?.let { g to it } }.minByOrNull { it.second }?.first

    /** Live first, then by kick-off; the watched game on top of its group. */
    fun order(games: List<Game>, watched: Game?): List<Game> =
        games.sortedWith(compareBy({ it.id != watched?.id }, { it.state != GameState.IN }, { it.state == GameState.POST }, { it.start }))

    private fun number(s: String?) = s?.trim()?.removePrefix("+")?.toIntOrNull()

    /**
     * The table as it would stand if every football game now under way ended with the score it has: three points to the leader, one each for a draw;
     * played, won, drawn, lost and goal difference move with it. Places keep their meaning (a zone belongs to the place, not the club).
     * Ties are broken by points, then goal difference, then ESPN's own order, as the competition's rules are not known here.
     */
    fun liveTable(rows: List<TableRow>, games: List<Game>): List<TableRow> {
        val live = games.filter { it.state == GameState.IN && it.race == null && number(it.home.score) != null && number(it.away.score) != null }
        if (live.isEmpty() || rows.isEmpty() || rows.none { "points" in it.stats }) return rows
        val moved = rows.map { r ->
            var row = r
            for (g in live) {
                val home = number(g.home.score)!!; val away = number(g.away.score)!!
                val mine = when (r.team.id) { g.home.id -> home to away; g.away.id -> away to home; else -> continue }
                val won = mine.first > mine.second; val drawn = mine.first == mine.second
                val s = row.stats
                fun bump(key: String, by: Int) = number(s[key])?.let { (it + by).toString() } ?: s[key].orEmpty()
                val diff = (number(s["pointDifferential"]) ?: 0) + mine.first - mine.second
                row = row.copy(stats = s + mapOf(
                    "gamesPlayed" to bump("gamesPlayed", 1), "wins" to bump("wins", if (won) 1 else 0), "ties" to bump("ties", if (drawn) 1 else 0),
                    "losses" to bump("losses", if (!won && !drawn) 1 else 0), "points" to bump("points", if (won) 3 else if (drawn) 1 else 0),
                    "pointDifferential" to (if (diff > 0) "+$diff" else diff.toString()),
                ))
            }
            row
        }
        val ordered = moved.withIndex().sortedWith(compareBy({ -(number(it.value.stats["points"]) ?: 0) }, { -(number(it.value.stats["pointDifferential"]) ?: 0) }, { it.index })).map { it.value }
        val places = rows.sortedBy { if (it.rank == 0) Int.MAX_VALUE else it.rank }
        return ordered.mapIndexed { i, r -> r.copy(rank = places[i].rank, zone = places[i].zone) }
    }

    /** At most [max] rows, around the clubs in [watching] (their ESPN ids) when the table is longer; the top rows when none is named. */
    fun window(rows: List<TableRow>, watching: Set<String>, max: Int): List<TableRow> {
        if (max <= 0) return emptyList()
        if (rows.size <= max) return rows
        val at = rows.indices.filter { rows[it].team.id in watching }
        if (at.isEmpty()) return rows.take(max)
        val start = ((at.first() + at.last()) / 2 - max / 2).coerceIn(0, rows.size - max)
        return rows.subList(start, start + max)
    }

    fun tableLines(rows: List<TableRow>, watching: Set<String>) = rows.map { r ->
        TableLine(r.rank, r.team.label(), r.stats["gamesPlayed"].orEmpty(), r.stats["pointDifferential"].orEmpty(), r.stats["points"].orEmpty(), r.zone, r.team.id in watching)
    }
}
