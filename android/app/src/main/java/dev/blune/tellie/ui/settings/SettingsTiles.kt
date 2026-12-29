package dev.blune.tellie.ui.settings

import androidx.compose.foundation.background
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
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Icon
import androidx.tv.material3.Text
import dev.blune.tellie.ui.FocusBox
import dev.blune.tellie.ui.theme.ink
import dev.blune.tellie.ui.theme.onInk

private val TILE = 120.dp
private val GAP = 10.dp

/** The panels Settings opens on: a square for each group, in as many columns as fit (six at most). */
@Composable
internal fun SettingsTiles(focus: Map<SettingsGroup, FocusRequester>, onFocused: (SettingsGroup) -> Unit, onOpen: (SettingsGroup) -> Unit, modifier: Modifier) {
    BoxWithConstraints(modifier) {
        val columns = ((maxWidth + GAP) / (TILE + GAP)).toInt().coerceIn(1, 6)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(GAP), horizontalAlignment = Alignment.CenterHorizontally) {
            SettingsGroup.entries.chunked(columns).forEach { row ->
                // The full width of a row, so a short last row stays under the first columns.
                Row(Modifier.width(TILE * columns + GAP * (columns - 1)), horizontalArrangement = Arrangement.spacedBy(GAP)) {
                    row.forEach { g ->
                        FocusBox(onClick = { onOpen(g) }, modifier = Modifier.focusRequester(focus.getValue(g)), onFocused = { onFocused(g) }) { f ->
                            Column(
                                Modifier.size(TILE).clip(RoundedCornerShape(14.dp)).background(if (f) ink else ink.copy(alpha = 0.08f)).padding(8.dp),
                                horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center,
                            ) {
                                Icon(painterResource(g.icon), contentDescription = null, tint = if (f) onInk else ink, modifier = Modifier.size(32.dp))
                                Spacer(Modifier.height(10.dp))
                                Text(stringResource(g.labelRes), fontSize = 13.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center,
                                    color = if (f) onInk else ink, maxLines = 3)
                            }
                        }
                    }
                }
            }
        }
    }
}
