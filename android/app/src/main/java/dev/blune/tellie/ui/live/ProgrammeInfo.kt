package dev.blune.tellie.ui.live

import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.scrollBy
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.tv.material3.Text
import dev.blune.tellie.R
import dev.blune.tellie.data.repo.GuideProgramme
import dev.blune.tellie.ui.MenuItem
import dev.blune.tellie.ui.clockTime
import dev.blune.tellie.ui.dayDate
import dev.blune.tellie.ui.duration
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.ink
import kotlinx.coroutines.launch

/** [programme] null: the channel has no guide for that time. */
data class ProgrammeDetails(val channel: String, val programme: GuideProgramme?)

/** A programme's whole title and description (Info, or hold OK › Programme info). Up and Down scroll a long one. */
@Composable
fun ProgrammeInfoDialog(vm: LiveViewModel) {
    val shown = vm.info.collectAsState().value ?: return
    val close = { vm.info.value = null }
    val p = shown.programme
    val focus = remember { FocusRequester() }
    val scroll = rememberScrollState()
    val scope = rememberCoroutineScope()
    LaunchedEffect(Unit) { withFrameNanos { }; runCatching { focus.requestFocus() } }
    Dialog(onDismissRequest = close, properties = androidx.compose.ui.window.DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.onPreviewKeyEvent { e ->
                val step = when (e.key) { Key.DirectionDown -> 1; Key.DirectionUp -> -1; else -> 0 }
                when {
                    step != 0 -> { if (e.type == KeyEventType.KeyDown) scope.launch { scroll.scrollBy(step * 120f) }; true }
                    e.key == Key.Info -> { if (e.type == KeyEventType.KeyDown) close(); true } // Info again closes it
                    else -> false
                }
            }.width(620.dp).heightIn(max = (LocalConfiguration.current.screenHeightDp - 64).dp)
                .clip(RoundedCornerShape(12.dp)).background(Color(0xF2101A3A)).padding(24.dp),
        ) {
            val muted = LocalTheme.current.colors.muted
            Column(Modifier.weight(1f, fill = false).verticalScroll(scroll)) {
                Text(p?.title ?: shown.channel, fontSize = 22.sp, lineHeight = 28.sp, fontWeight = FontWeight.SemiBold, color = ink)
                if (p != null) {
                    val day = dayDate(p.start).takeIf { it != dayDate(System.currentTimeMillis()) }?.let { "$it  " }.orEmpty()
                    Text("${shown.channel}  ·  $day${clockTime(p.start)} – ${clockTime(p.stop)}  ·  ${duration(p.stop - p.start)}", fontSize = 13.sp, color = muted,
                        modifier = Modifier.padding(top = 6.dp))
                }
                Text(p?.desc?.takeIf { it.isNotBlank() } ?: stringResource(if (p == null) R.string.live_no_guide_info else R.string.live_info_none),
                    fontSize = 16.sp, lineHeight = 23.sp, color = ink, modifier = Modifier.padding(top = 14.dp))
            }
            MenuItem(stringResource(R.string.set_b_close), Modifier.padding(top = 16.dp).focusRequester(focus)) { close() }
        }
    }
}
