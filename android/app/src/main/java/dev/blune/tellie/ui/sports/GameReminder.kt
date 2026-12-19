package dev.blune.tellie.ui.sports

import dev.blune.tellie.ui.theme.ink
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import dev.blune.tellie.R
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.sports.Game
import dev.blune.tellie.ui.live.LiveViewModel

/** #96: a followed team's game is about to start. Watch plays the channel showing it (when the guide has one), Match opens its page. */
@Composable
fun GameReminderPrompt(vm: SportsViewModel, live: LiveViewModel, onWatch: (ChannelEntity) -> Unit, onMatch: (Game) -> Unit) {
    val g = vm.dueGame.collectAsState().value ?: return
    val strip = live.strip.value
    // Looked up before the popup shows, so focus starts on Watch when there is a channel.
    val looked by produceState<Pair<Game?, ChannelEntity?>>(null to null, g) { value = g to vm.whereToWatch(g, strip).firstOrNull()?.ch }
    if (looked.first != g) return
    val ch = looked.second
    val title = "${g.home.name} v ${g.away.name}"
    val time = dev.blune.tellie.ui.clockTime(g.start)
    fun close() { vm.dueGame.value = null }
    dev.blune.tellie.ui.MenuFrame(stringResource(R.string.live_reminder_title), onDismiss = ::close) { first ->
        Text(if (ch != null) stringResource(R.string.live_reminder_body, title, time, ch.displayName(strip)) else stringResource(R.string.sports_reminder_body, title, time),
            fontSize = 15.sp, color = ink, modifier = Modifier.padding(bottom = 10.dp))
        if (ch != null) dev.blune.tellie.ui.MenuItem(stringResource(R.string.set_b_watch), Modifier.focusRequester(first)) { close(); onWatch(ch) }
        dev.blune.tellie.ui.MenuItem(stringResource(R.string.sports_reminder_match), if (ch == null) Modifier.focusRequester(first) else Modifier) { close(); onMatch(g) }
        dev.blune.tellie.ui.MenuItem(stringResource(R.string.live_reminder_dismiss), Modifier) { close() }
    }
}
