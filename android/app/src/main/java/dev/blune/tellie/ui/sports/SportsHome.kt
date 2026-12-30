package dev.blune.tellie.ui.sports

import dev.blune.tellie.data.sports.shortScore
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import dev.blune.tellie.R
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.sports.Game
import dev.blune.tellie.data.sports.GameState
import dev.blune.tellie.data.sports.Sport
import dev.blune.tellie.data.sports.Table
import dev.blune.tellie.data.sports.TableRow
import dev.blune.tellie.data.sports.favouriteName
import dev.blune.tellie.data.sports.favouriteTeamKey
import dev.blune.tellie.data.sports.followedOnly
import dev.blune.tellie.data.sports.spoilerFree
import dev.blune.tellie.data.sports.tableColumns
import dev.blune.tellie.data.sports.teamKey
import dev.blune.tellie.ui.FocusBox
import dev.blune.tellie.ui.Spinner
import dev.blune.tellie.ui.clockTime
import dev.blune.tellie.ui.dayDate
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.ink
import dev.blune.tellie.ui.theme.onInk

private fun ordinal(n: Int) = n.toString() + when { n % 100 in 11..13 -> "th"; n % 10 == 1 -> "st"; n % 10 == 2 -> "nd"; n % 10 == 3 -> "rd"; else -> "th" }

private fun dayHeading(t: Long) = java.time.Instant.ofEpochMilli(t).atZone(java.time.ZoneId.systemDefault()).toLocalDate()
    .format(java.time.format.DateTimeFormatter.ofPattern("EEEE d MMMM", dev.blune.tellie.ui.namesLocale))

/** "In 3 days · Sun 20 Dec 16:30": how long until it starts, then when. */
private fun whenLine(g: Game): String {
    val now = System.currentTimeMillis()
    val zone = java.time.ZoneId.systemDefault()
    val days = java.time.temporal.ChronoUnit.DAYS.between(java.time.Instant.ofEpochMilli(now).atZone(zone).toLocalDate(), java.time.Instant.ofEpochMilli(g.start).atZone(zone).toLocalDate())
    val rel = when {
        g.state == GameState.IN -> g.detail
        days <= 0 -> "Today"
        days == 1L -> "Tomorrow"
        else -> "In $days days"
    }
    val at = java.time.Instant.ofEpochMilli(g.start).atZone(zone).format(java.time.format.DateTimeFormatter.ofPattern("EEE d MMM", dev.blune.tellie.ui.namesLocale)) +
        if (g.timed) " " + clockTime(g.start) else ""
    return "$rel · $at"
}

/** One game as a line: time, the home side, v, the away side, the competition under. */
@Composable
internal fun GameLine(g: Game, favTeams: Set<String>, modifier: Modifier = Modifier,
                      time: String = if (g.state == GameState.PRE) startTime(g) else g.detail, onFocused: () -> Unit = {}, onClick: () -> Unit) {
    val colors = LocalTheme.current.colors
    FocusBox(onClick, modifier, onFocused) { f ->
        val fg = if (f) onInk else ink
        Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).background(if (f) ink else ink.copy(alpha = 0.10f)).padding(horizontal = 14.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically) {
            Text(time, fontSize = 12.sp, maxLines = 2, color = when { f -> onInk; g.state == GameState.IN -> colors.accent; else -> colors.muted }, modifier = Modifier.width(64.dp))
            Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                if (g.race != null) RaceCardLines(g, fg)
                else Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.Center) {
                    Text(g.home.name, fontSize = 14.sp, color = fg, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.End, modifier = Modifier.weight(1f),
                        fontWeight = if (favTeams.any { teamKey(g.league.sport, g.home.id) == it }) FontWeight.Bold else FontWeight.Normal)
                    Badge(g.home.logo, 20.dp)
                    Text(if (g.state == GameState.PRE || g.home.score == null) "v" else "${g.home.shortScore} - ${g.away.shortScore}", fontSize = 14.sp, fontWeight = FontWeight.Bold, color = fg, textAlign = TextAlign.Center, maxLines = 1, modifier = Modifier.widthIn(min = 56.dp).padding(horizontal = 4.dp))
                    Badge(g.away.logo, 20.dp)
                    Text(g.away.name, fontSize = 14.sp, color = fg, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f),
                        fontWeight = if (favTeams.any { teamKey(g.league.sport, g.away.id) == it }) FontWeight.Bold else FontWeight.Normal)
                }
                Text(g.leagueName, fontSize = 11.sp, color = if (f) onInk else colors.muted)
            }
        }
    }
}

/** Home: the first followed team (place, points, form), its next game, this week's games and the competition's table. */
@Composable
internal fun HomePage(vm: SportsViewModel, s: AppSettings, sport: Sport, onMatch: (Game) -> Unit) {
    val colors = LocalTheme.current.colors
    val favs = s.sportsTeams.filter { it.startsWith(sport.key + ":") }
    val favKeys = s.sportsTeams.map(::favouriteTeamKey).toSet()
    val fav = favs.firstOrNull()
    val favKey = fav?.let(::favouriteTeamKey)
    val candidates = vm.leagues(sport).filter { it.table && (!it.optIn || it.id in s.sportsLeagues) && !it.cup }
    // The competition whose table has the team (or the first one followed), with its tables.
    data class Found(val league: dev.blune.tellie.data.sports.League, val tables: List<Table>, val row: TableRow?)
    val found by produceState<Found?>(null, sport, fav, s.sportsLeagues) {
        value = null
        for (l in candidates.take(5)) {
            val t = vm.standings(l)?.value ?: continue
            val row = favKey?.let { k -> t.firstNotNullOfOrNull { tb -> tb.rows.firstOrNull { teamKey(sport, it.team.id) == k } } }
            if (row != null || favKey == null) { value = Found(l, t, row); return@produceState }
        }
        value = candidates.firstOrNull()?.let { Found(it, emptyList(), null) }
    }
    val fetched by produceState<List<Game>?>(null, sport) { value = null; value = vm.week(listOf(sport)).let { if (s.spoilerFree) it.map { g -> g.spoilerFree() } else it } }
    val week = fetched?.let { followedOnly(it, sport, s.sportsLeagues, s.sportsTeams) }
    val form by produceState("", found, s.spoilerFree) {
        value = ""
        val f = found ?: return@produceState
        val id = f.row?.team?.id ?: return@produceState
        if (sport == Sport.FOOTBALL && !s.spoilerFree) value = vm.form(f.league, setOf(id))[id].orEmpty()
    }
    val now = System.currentTimeMillis()
    val mine = week.orEmpty().filter { g -> favKey != null && (teamKey(sport, g.home.id) == favKey || teamKey(sport, g.away.id) == favKey) }
    val next = mine.firstOrNull { it.state != GameState.POST } ?: week.orEmpty().firstOrNull { it.state != GameState.POST && it.start > now - 3 * 3_600_000L }
    val featured = week.orEmpty().filter { it.state != GameState.POST || dayHeading(it.start) == dayHeading(now) }.take(12)
    val table = found?.tables?.firstOrNull { tb -> favKey == null || tb.rows.any { teamKey(sport, it.team.id) == favKey } } ?: found?.tables?.firstOrNull()
    val cols = if (sport == Sport.FOOTBALL) listOf("gamesPlayed", "pointDifferential", "points") else tableColumns(sport).let { listOfNotNull(it.firstOrNull(), it.getOrNull(it.size / 2), it.lastOrNull()) }

    Column(Modifier.padding(start = 24.dp, top = 104.dp, end = 24.dp, bottom = 12.dp).fillMaxSize().clip(RoundedCornerShape(22.dp)).background(ink.copy(alpha = 0.05f)).padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)) {
        // The team
        if (fav != null) Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(colors.accent.copy(alpha = 0.30f)).padding(horizontal = 20.dp, vertical = 14.dp), verticalAlignment = Alignment.CenterVertically) {
            Badge(found?.row?.team?.logo, 64.dp)
            Column(Modifier.padding(start = 18.dp).weight(1f)) {
                Text(favouriteName(fav), fontSize = 26.sp, fontWeight = FontWeight.SemiBold, color = ink, maxLines = 1)
                val row = found?.row
                if (row != null) Text(stringResource(R.string.sports_place_in, ordinal(row.rank), found?.league?.name.orEmpty()), fontSize = 13.sp, color = ink.copy(alpha = 0.85f))
                if (form.isNotEmpty()) Row(Modifier.padding(top = 6.dp), horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                    form.forEach { r ->
                        val bg = when (r) { 'W' -> Color(0xFF16A34A); 'L' -> Color(0xFFC62828); else -> Color(0xFF8A8A93) }
                        Text(r.toString(), fontSize = 11.sp, fontWeight = FontWeight.Bold, color = Color.White, textAlign = TextAlign.Center, modifier = Modifier.size(20.dp).clip(RoundedCornerShape(5.dp)).background(bg).padding(top = 2.dp))
                    }
                }
            }
            found?.row?.let { row ->
                val st = row.stats
                val stats = if (sport == Sport.FOOTBALL) listOf(
                    ordinal(row.rank) to R.string.sports_stat_position, st["points"].orEmpty() to R.string.sports_stat_points,
                    listOf("wins", "ties", "losses").joinToString("-") { st[it].orEmpty() } to R.string.sports_stat_wdl,
                    (st["pointsFor"].orEmpty() + ":" + st["pointsAgainst"].orEmpty()) to R.string.sports_stat_goals,
                    st["pointDifferential"].orEmpty() to R.string.sports_stat_diff,
                ) else listOf(ordinal(row.rank) to R.string.sports_stat_position)
                Row(horizontalArrangement = Arrangement.spacedBy(22.dp)) {
                    stats.forEach { (v, l) -> Column(horizontalAlignment = Alignment.CenterHorizontally) {
                        Text(v, fontSize = 24.sp, fontWeight = FontWeight.SemiBold, color = ink)
                        Text(stringResource(l), fontSize = 11.sp, color = ink.copy(alpha = 0.75f))
                    } }
                }
            }
        } else Text(stringResource(R.string.sports_follow_hint), fontSize = 13.sp, color = colors.muted, modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp))

        Row(Modifier.weight(1f), horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            LazyColumn(Modifier.weight(1f).fillMaxSize(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                item { Text(stringResource(R.string.sports_next_game), fontSize = 17.sp, fontWeight = FontWeight.SemiBold, color = ink) }
                item {
                    if (week == null) Spinner(Modifier.padding(12.dp), 20.dp, colors.muted)
                    else if (next == null) Text(stringResource(R.string.sports_no_upcoming), fontSize = 13.sp, color = colors.muted)
                    else FocusBox({ onMatch(next) }) { f ->
                        Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(if (f) ink else colors.accent.copy(alpha = 0.30f)).padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
                            Badge(next.home.logo, 44.dp); Spacer(Modifier.width(6.dp)); Badge(next.away.logo, 44.dp)
                            Column(Modifier.padding(start = 18.dp)) {
                                val fg = if (f) onInk else ink
                                Text(next.home.name + " v " + next.away.name, fontSize = 18.sp, fontWeight = FontWeight.SemiBold, color = fg, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(whenLine(next), fontSize = 13.sp, fontWeight = FontWeight.Medium, color = fg)
                                Text(next.leagueName, fontSize = 12.sp, color = if (f) onInk else ink.copy(alpha = 0.8f))
                            }
                        }
                    }
                }
                item { Text(stringResource(R.string.sports_featured), fontSize = 17.sp, fontWeight = FontWeight.SemiBold, color = ink, modifier = Modifier.padding(top = 8.dp)) }
                items(featured, key = { it.id }) { g ->
                    val day = dayHeading(g.start)
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        if (featured.firstOrNull { dayHeading(it.start) == day } == g) Text(day, fontSize = 12.sp, color = colors.muted)
                        GameLine(g, favKeys) { onMatch(g) }
                    }
                }
            }
            Column(Modifier.weight(1f).fillMaxSize()) {
                Text(found?.league?.name.orEmpty(), fontSize = 17.sp, fontWeight = FontWeight.SemiBold, color = ink, modifier = Modifier.padding(bottom = 6.dp))
                if (table == null) { if (found == null) Spinner(Modifier.padding(12.dp), 20.dp, colors.muted) }
                else {
                    val heads = if (sport == Sport.FOOTBALL) listOf("P", "GD", "Pts") else cols.map { c -> table.abbr[c] ?: c }
                    TableLine("#", null, "", heads, header = true)
                    val rows = table.rows.let { all ->
                        val i = all.indexOfFirst { favKey != null && teamKey(sport, it.team.id) == favKey }
                        if (i > 9) all.take(8) + all[i] else all.take(10)
                    }
                    LazyColumn(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        items(rows, key = { it.team.id }) { r ->
                            FocusBox({}) { f ->
                                TableLine(r.rank.toString(), r.team.logo, r.team.name, cols.map { c -> r.stats[c].orEmpty() }, focused = f,
                                    fav = favKey != null && teamKey(sport, r.team.id) == favKey, zone = r.zone?.let(::colour), bold = cols.lastIndex)
                            }
                        }
                    }
                }
            }
        }
    }
}

/** Upcoming: the next week's games for the sport, a heading for each day. */
@Composable
internal fun UpcomingPage(vm: SportsViewModel, s: AppSettings, sport: Sport, onMatch: (Game) -> Unit) {
    val colors = LocalTheme.current.colors
    val favKeys = s.sportsTeams.map(::favouriteTeamKey).toSet()
    val fetched by produceState<List<Game>?>(null, sport) { value = null; value = vm.week(listOf(sport), 14).let { if (s.spoilerFree) it.map { g -> g.spoilerFree() } else it } }
    val week = fetched?.let { followedOnly(it, sport, s.sportsLeagues, s.sportsTeams) }
    Box(Modifier.padding(start = 24.dp, top = 104.dp, end = 24.dp, bottom = 12.dp).fillMaxSize().clip(RoundedCornerShape(22.dp)).background(ink.copy(alpha = 0.05f)).padding(12.dp)) {
        val list = week?.filter { it.state == GameState.PRE }
        when {
            list == null -> Spinner(Modifier.align(Alignment.Center), 22.dp, colors.muted)
            list.isEmpty() -> Text(stringResource(R.string.sports_no_upcoming), fontSize = 14.sp, color = colors.muted, modifier = Modifier.align(Alignment.Center))
            else -> LazyColumn(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                items(list, key = { it.id }) { g ->
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        if (list.first { dayHeading(it.start) == dayHeading(g.start) } == g) Text(dayHeading(g.start), fontSize = 13.sp, fontWeight = FontWeight.Medium, color = colors.muted, modifier = Modifier.padding(top = 8.dp))
                        GameLine(g, favKeys) { onMatch(g) }
                    }
                }
            }
        }
    }
}
