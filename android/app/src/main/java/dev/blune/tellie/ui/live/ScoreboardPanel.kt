package dev.blune.tellie.ui.live

import dev.blune.tellie.ui.theme.ink
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import dev.blune.tellie.data.sports.ScoreLine
import dev.blune.tellie.data.sports.ScoreboardView
import dev.blune.tellie.data.sports.TableLine

private val Muted = Color(0xFFB8BED0)
private val Watching: Color @androidx.compose.runtime.Composable get() = ink.copy(alpha = 0.2f)

/** Scores and the league table over the live picture. Never takes focus: the remote keeps zapping underneath it. [scale]: 0.7 to 1.5. */
@Composable
fun ScoreboardPanel(view: ScoreboardView, scale: Float, modifier: Modifier = Modifier) {
    fun sp(x: Float) = (x * scale).sp
    Column(modifier.width((236 * scale).dp).background(Color(0x99000000), RoundedCornerShape(10.dp)).padding((8 * scale).dp), verticalArrangement = Arrangement.spacedBy((2 * scale).dp)) {
        Text(view.leagueName, fontSize = sp(11f), fontWeight = FontWeight.SemiBold, color = Muted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        view.scores.forEach { Line(it, scale) }
        if (view.others.isNotEmpty()) {
            Text("Other games", fontSize = sp(10.5f), color = Muted, modifier = Modifier.padding(top = (4 * scale).dp))
            view.others.forEach { Line(it, scale) }
        }
        if (view.table.isNotEmpty()) {
            Text(if (view.tableIsLive) "Live table, as the scores stand" else "Table", fontSize = sp(10.5f), color = Muted, modifier = Modifier.padding(top = (6 * scale).dp, bottom = (2 * scale).dp))
            TableHeader(scale)
            view.table.forEach { Row(it, scale) }
        }
    }
}

@Composable
private fun Line(l: ScoreLine, scale: Float) {
    Row(Modifier.background(if (l.watching) Watching else Color.Transparent, RoundedCornerShape(4.dp)).padding(horizontal = (3 * scale).dp, vertical = (1 * scale).dp), verticalAlignment = Alignment.CenterVertically) {
        Text(l.text, fontSize = (12 * scale).sp, fontWeight = if (l.watching) FontWeight.SemiBold else FontWeight.Normal, color = ink, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
        Text(l.detail, fontSize = (10.5f * scale).sp, color = if (l.live) ink else Muted, fontWeight = if (l.live) FontWeight.Bold else FontWeight.Normal, maxLines = 1, modifier = Modifier.padding(start = (6 * scale).dp))
    }
}

@Composable
private fun TableHeader(scale: Float) = Row(Modifier.padding(horizontal = (3 * scale).dp), verticalAlignment = Alignment.CenterVertically) {
    val f = (10 * scale).sp
    Text("#", fontSize = f, color = Muted, modifier = Modifier.width((20 * scale).dp))
    Text("Club", fontSize = f, color = Muted, modifier = Modifier.weight(1f))
    Text("P", fontSize = f, color = Muted, modifier = Modifier.width((24 * scale).dp))
    Text("GD", fontSize = f, color = Muted, modifier = Modifier.width((30 * scale).dp))
    Text("Pts", fontSize = f, color = Muted, modifier = Modifier.width((28 * scale).dp))
}

@Composable
private fun Row(t: TableLine, scale: Float) {
    val f = (11.5f * scale).sp
    // Only as tall as its text: the zone bar fills the row, and unbounded it filled the panel, leaving the first club alone on it.
    Row(Modifier.height(IntrinsicSize.Min).background(if (t.watching) Watching else Color.Transparent, RoundedCornerShape(4.dp)).padding(horizontal = (3 * scale).dp, vertical = (1 * scale).dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.width((3 * scale).dp).fillMaxHeight().background(zoneColour(t.zone)))
        Text(t.rank.toString(), fontSize = f, color = Muted, modifier = Modifier.width((17 * scale).dp).padding(start = (3 * scale).dp))
        Text(t.name, fontSize = f, color = ink, fontWeight = if (t.watching) FontWeight.SemiBold else FontWeight.Normal, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
        Text(t.played, fontSize = f, color = Muted, modifier = Modifier.width((24 * scale).dp))
        Text(t.diff, fontSize = f, color = Muted, modifier = Modifier.width((30 * scale).dp))
        Text(t.points, fontSize = f, color = ink, fontWeight = FontWeight.SemiBold, modifier = Modifier.width((28 * scale).dp))
    }
}

/** ESPN's colour for a place ("81D6AC"); clear when the place is worth nothing. */
internal fun zoneColour(hex: String?): Color = hex?.trim()?.trimStart('#')?.takeIf { it.length == 6 }?.toLongOrNull(16)?.let { Color(0xFF000000 or it) } ?: Color.Transparent
