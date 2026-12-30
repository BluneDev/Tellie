package dev.blune.tellie.ui.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Icon
import androidx.tv.material3.Text
import dev.blune.tellie.ui.FocusBox
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.ink
import dev.blune.tellie.ui.theme.onInk

// Sized so that all three boxes fit on a TV without scrolling.
private val TILE = 108.dp
private val GAP = 6.dp
private val PAD = 6.dp
private val NAME = 96.dp

/** The panels Settings opens on: a square for each group, those that belong together in a named box. */
@Composable
internal fun SettingsTiles(focus: Map<SettingsGroup, FocusRequester>, onFocused: (SettingsGroup) -> Unit, onOpen: (SettingsGroup) -> Unit, modifier: Modifier) {
    BoxWithConstraints(modifier) {
        val boxes = SettingsGroup.entries.groupBy { it.box }
        val longest = boxes.values.maxOf { it.size }
        fun fit(width: Dp) = ((width + GAP) / (TILE + GAP)).toInt().coerceIn(1, longest)
        // The name stands beside its panels when the longest box still fits on one line, as on a TV; on a phone it goes above.
        val beside = fit(maxWidth - PAD * 2 - NAME) == longest
        val columns = if (beside) longest else fit(maxWidth - PAD * 2)
        val shape = RoundedCornerShape(14.dp)
        val frame = Modifier.clip(shape).background(ink.copy(alpha = 0.06f)).border(1.dp, ink.copy(alpha = 0.18f), shape).padding(PAD)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            boxes.forEach { (box, groups) ->
                val name: @Composable (Modifier) -> Unit = { at ->
                    Text(stringResource(box.labelRes), fontSize = 14.sp, fontWeight = FontWeight.SemiBold, color = LocalTheme.current.colors.accent, modifier = at)
                }
                // The full width of a line in every box, so a short one stays under the first columns.
                val panels: @Composable () -> Unit = {
                    Column(Modifier.width(TILE * columns + GAP * (columns - 1)), verticalArrangement = Arrangement.spacedBy(GAP)) {
                        groups.chunked(columns).forEach { row ->
                            Row(horizontalArrangement = Arrangement.spacedBy(GAP)) {
                                row.forEach { g -> SettingsTile(g, focus.getValue(g), { onFocused(g) }, { onOpen(g) }) }
                            }
                        }
                    }
                }
                if (beside) Row(frame, verticalAlignment = Alignment.CenterVertically) { name(Modifier.width(NAME).padding(horizontal = 6.dp)); panels() }
                else Column(frame) { name(Modifier.padding(start = 4.dp, bottom = 6.dp)); panels() }
            }
        }
    }
}

@Composable
private fun SettingsTile(g: SettingsGroup, focus: FocusRequester, onFocused: () -> Unit, onOpen: () -> Unit) {
    FocusBox(onClick = onOpen, modifier = Modifier.focusRequester(focus), onFocused = onFocused) { f ->
        Column(
            Modifier.size(TILE).clip(RoundedCornerShape(14.dp)).background(if (f) ink else ink.copy(alpha = 0.08f)).padding(6.dp),
            horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center,
        ) {
            Icon(painterResource(g.icon), contentDescription = null, tint = if (f) onInk else ink, modifier = Modifier.size(28.dp))
            Spacer(Modifier.height(6.dp))
            Text(stringResource(g.labelRes), fontSize = 13.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center,
                color = if (f) onInk else ink, maxLines = 3)
        }
    }
}
