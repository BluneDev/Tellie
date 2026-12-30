package dev.blune.tellie.ui.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.layout.Placeable
import androidx.compose.ui.layout.layoutId
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import dev.blune.tellie.ui.theme.ink

/** Inside a [SettingsColumn]: true once the page has a heading, and its rows then sit flat in their group's box. */
internal val LocalGrouped = compositionLocalOf<MutableState<Boolean>?> { null }

/** The layout id a heading carries, so the column knows where each group starts. */
internal const val GROUP_HEADING = "settings-heading"

/**
 * A settings page's rows: each heading and what is under it sit in a box of their own, so a long page reads as a few short
 * lists. A page with no heading is an ordinary column. [key] is the page shown, so one page's headings don't outlast it.
 */
@Composable
internal fun SettingsColumn(modifier: Modifier, key: Any? = null, content: @Composable () -> Unit) {
    val grouped = remember(key) { mutableStateOf(false) }
    var boxes by remember { mutableStateOf(emptyList<IntRange>()) }
    val fill = ink.copy(alpha = 0.06f)
    val edge = ink.copy(alpha = 0.18f)
    CompositionLocalProvider(LocalGrouped provides grouped) {
        Layout(content, modifier.drawBehind {
            val radius = CornerRadius(14.dp.toPx())
            for (box in boxes) {
                val top = Offset(0f, box.first.toFloat())
                val area = Size(size.width, (box.last - box.first).toFloat())
                drawRoundRect(fill, top, area, radius)
                drawRoundRect(edge, top, area, radius, style = Stroke(1.dp.toPx()))
            }
        }) { measurables, constraints ->
            val width = constraints.maxWidth
            val inset = 6.dp.roundToPx()     // a row, in from the box's edge
            val headingX = 24.dp.roundToPx() // the heading, level with the text in the rows
            val gap = 6.dp.roundToPx()       // between rows
            val between = 16.dp.roundToPx()  // between boxes
            val above = 10.dp.roundToPx()    // inside a box, over its heading
            val found = mutableListOf<IntRange>()
            val placed = mutableListOf<Triple<Placeable, Int, Int>>()
            var y = 0
            var top: Int? = null
            for (measurable in measurables) {
                val heading = measurable.layoutId == GROUP_HEADING
                if (heading) {
                    top?.let { y += inset; found += it..y }
                    if (placed.isNotEmpty()) y += between
                    top = y
                    y += above
                } else if (placed.isNotEmpty()) y += gap
                val x = if (heading) headingX else if (top != null) inset else 0
                val placeable = measurable.measure(Constraints(maxWidth = (width - 2 * x).coerceAtLeast(0)))
                placed += Triple(placeable, x, y)
                y += placeable.height
            }
            top?.let { y += inset; found += it..y }
            boxes = found
            layout(width, constraints.constrainHeight(y)) { for ((placeable, x, at) in placed) placeable.placeRelative(x, at) }
        }
    }
}

private fun Constraints.constrainHeight(height: Int) = height.coerceIn(minHeight, maxHeight)
