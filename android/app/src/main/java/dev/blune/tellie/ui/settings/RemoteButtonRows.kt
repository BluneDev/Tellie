package dev.blune.tellie.ui.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import dev.blune.tellie.R
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.RemoteAction
import dev.blune.tellie.data.settings.RemoteCapture
import dev.blune.tellie.data.settings.assignableKey
import dev.blune.tellie.data.settings.encodeRemoteButtons
import dev.blune.tellie.data.settings.keyName
import dev.blune.tellie.data.settings.parseRemoteButtons
import dev.blune.tellie.data.settings.suggestedAction

/** The buttons the user gave an action (colour buttons, Guide, Record…), and Add a Button. */
@Composable
internal fun RemoteButtonRows(vm: SettingsViewModel, s: AppSettings) {
    val buttons = parseRemoteButtons(s.remoteButtons).filterKeys { assignableKey(it, s.numberButtonsForChannels) }
    var waiting by remember { mutableStateOf(false) }
    val addRow = remember { FocusRequester() }
    var refocus by remember { mutableIntStateOf(0) }
    LaunchedEffect(refocus) { if (refocus > 0) { withFrameNanos { }; runCatching { addRow.requestFocus() } } }
    fun save(m: Map<Int, RemoteAction>) = vm.update { it.copy(remoteButtons = encodeRemoteButtons(m)) }
    DisposableEffect(Unit) { onDispose { RemoteCapture.listener = null } }

    SettingsHeading(R.string.set_h_remote_buttons)
    SwitchRow(stringResource(R.string.set_b_number_buttons), stringResource(R.string.set_b_number_buttons_expl), s.numberButtonsForChannels) { on ->
        vm.update { it.copy(numberButtonsForChannels = on) }
    }
    buttons.forEach { (code, action) ->
        // null = Remove
        ChoiceRow(keyName(code), stringResource(R.string.set_b_btn_expl), RemoteAction.entries + listOf<RemoteAction?>(null), action,
            { it?.let { a -> stringResource(a.labelRes) } ?: stringResource(R.string.set_b_btn_remove) }) { picked ->
            // A removed row goes: focus moves to Add a Button first, or it falls to the section list.
            if (picked == null) { runCatching { addRow.requestFocus() }; refocus++ }
            save(if (picked == null) buttons - code else buttons + (code to picked))
        }
    }
    SettingRow(stringResource(R.string.set_b_btn_add), stringResource(if (waiting) R.string.set_b_btn_press else R.string.set_b_btn_add_expl), null,
        Modifier.focusRequester(addRow)) {
        waiting = true
        RemoteCapture.listener = { code ->
            RemoteCapture.listener = null; waiting = false
            if (code >= 0 && code !in buttons) save(buttons + (code to suggestedAction(code)))
        }
    }
}
