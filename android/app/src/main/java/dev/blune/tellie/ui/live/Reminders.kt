package dev.blune.tellie.ui.live

import dev.blune.tellie.ui.theme.ink
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.foundation.layout.padding
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import dev.blune.tellie.R
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.db.ReminderEntity

/** The reminder popup shows this long before the programme starts (#18). */
const val REMIND_BEFORE = 2 * 60_000L
/** A reminder nobody saw (the app wasn't in front) is dropped this long after the start; the row has no stop time. */
const val REMIND_LATE = 15 * 60_000L

fun ReminderEntity.dueAt() = programmeStart - REMIND_BEFORE
fun ReminderEntity.gone(now: Long) = now >= programmeStart + REMIND_LATE

/** The reminder to show now: the earliest one that is due and not gone. */
fun firstDue(rows: List<ReminderEntity>, now: Long) = rows.filter { it.dueAt() <= now && !it.gone(now) }.minByOrNull { it.programmeStart }

/** When the next reminder falls due, or null when none is waiting. */
fun nextDue(rows: List<ReminderEntity>, now: Long) = rows.filter { it.dueAt() > now }.minOfOrNull { it.dueAt() }

/** The reminder popup over every screen: Watch plays the channel full screen, Dismiss (or Back) drops the reminder. */
@androidx.compose.runtime.Composable
fun ReminderPrompt(vm: LiveViewModel, onWatch: (dev.blune.tellie.data.db.ChannelEntity) -> Unit) {
    val r = vm.dueReminder.collectAsState().value ?: return
    // Looked up before the popup shows, so focus starts on Watch rather than on Dismiss.
    val looked by androidx.compose.runtime.produceState<Pair<ReminderEntity?, dev.blune.tellie.data.db.ChannelEntity?>>(null to null, r) { value = r to vm.reminderChannel(r) }
    // Unanswered (the app was in the background): it closes once the programme counts as gone.
    androidx.compose.runtime.LaunchedEffect(r) { kotlinx.coroutines.delay((r.programmeStart + REMIND_LATE - System.currentTimeMillis()).coerceAtLeast(0)); vm.answerReminder(r) }
    // With "Switch channel for reminders" on: when the programme starts and the popup is still up, go to the channel (not over a film or episode).
    val switchOn = vm.settings.collectAsState().value.reminderSwitchesChannel
    androidx.compose.runtime.LaunchedEffect(r, switchOn) {
        if (!switchOn) return@LaunchedEffect
        kotlinx.coroutines.delay((r.programmeStart - System.currentTimeMillis()).coerceAtLeast(0))
        val ch = vm.reminderChannel(r) ?: return@LaunchedEffect // removed in a later update: the popup alone
        if (vm.player.isVodPlaying) return@LaunchedEffect
        vm.answerReminder(r); onWatch(ch)
    }
    if (looked.first != r) return
    val c = looked.second
    dev.blune.tellie.ui.MenuFrame(stringResource(R.string.live_reminder_title), onDismiss = { vm.answerReminder(r) }) { first ->
        Text(stringResource(R.string.live_reminder_body, r.title, dev.blune.tellie.ui.clockTime(r.programmeStart), c?.displayName(vm.strip.value).orEmpty()),
            fontSize = 15.sp, color = ink, modifier = Modifier.padding(bottom = 10.dp))
        if (c != null) dev.blune.tellie.ui.MenuItem(stringResource(R.string.set_b_watch), Modifier.focusRequester(first)) { vm.answerReminder(r); onWatch(c) }
        dev.blune.tellie.ui.MenuItem(stringResource(R.string.live_reminder_dismiss), if (c == null) Modifier.focusRequester(first) else Modifier) { vm.answerReminder(r) }
    }
}
