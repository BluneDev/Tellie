package dev.blune.tellie.ui.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import dev.blune.tellie.R
import dev.blune.tellie.data.parental.AgeLimit
import dev.blune.tellie.data.parental.Pin
import dev.blune.tellie.data.parental.UnlockFor
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.ui.TextPrompt

/** App behaviour › Parental controls (opened only after the PIN once it's on). Turning on: PIN, confirm it, then a backup word. */
@Composable
fun ParentalRows(vm: SettingsViewModel, first: FocusRequester) {
    val s by vm.settings.collectAsState()
    /** 0 = new PIN, 1 = confirm it, 2 = backup word; null = no prompt. */
    var step by remember { mutableStateOf<Int?>(null) }
    var pin by remember { mutableStateOf("") }
    val badPin = stringResource(R.string.set_b_parental_bad_pin)
    val mismatch = stringResource(R.string.set_b_parental_mismatch)
    SwitchRow(stringResource(R.string.set_b_parental), stringResource(R.string.set_b_parental_switch_expl), s.parentalOn, Modifier.focusRequester(first)) { on ->
        if (on) step = 0 else vm.update { it.copy(parentalOn = false, parentalPin = null, parentalWord = null) }
    }
    if (s.parentalOn) {
        SwitchRow(stringResource(R.string.set_b_lock_app), stringResource(R.string.set_b_lock_app_expl), s.lockApp) { on ->
            if (on) vm.parental.opened.value = true // not to shut out whoever is switching it on
            vm.update { it.copy(lockApp = on) }
        }
        if (s.lockApp) SettingRow(stringResource(R.string.set_b_lock_now), stringResource(R.string.set_b_lock_now_expl), null) { vm.parental.relock() }
        SettingsHeading(R.string.set_h_whats_locked)
        ChoiceRow(stringResource(R.string.set_b_age_limit), stringResource(R.string.set_b_age_limit_expl), AgeLimit.entries, s.ageLimit, { stringResource(it.labelRes) },
            default = AppSettings().ageLimit) { v -> vm.update { it.copy(ageLimit = v) } }
        ChoiceRow(stringResource(R.string.set_b_unlock_for), stringResource(R.string.set_b_unlock_for_expl), UnlockFor.entries, s.unlockFor, { stringResource(it.labelRes) },
            default = AppSettings().unlockFor) { v -> vm.update { it.copy(unlockFor = v) } }
        SwitchRow(stringResource(R.string.set_b_lock_unrated), stringResource(R.string.set_b_lock_unrated_expl), s.lockUnrated) { on -> vm.update { it.copy(lockUnrated = on) } }
        SwitchRow(stringResource(R.string.set_b_lock_settings), stringResource(R.string.set_b_lock_settings_expl), s.lockSettings) { on -> vm.update { it.copy(lockSettings = on) } }
        SwitchRow(stringResource(R.string.set_b_hide_adult), stringResource(R.string.set_b_hide_adult_expl), s.hideAdult) { on -> vm.update { it.copy(hideAdult = on) } }
        SettingsHeading(R.string.set_h_pin)
        SettingRow(stringResource(R.string.set_b_change_pin), stringResource(R.string.set_b_change_pin_expl), null) { step = 0 }
    }
    when (step) {
        0 -> TextPrompt(stringResource(R.string.set_b_parental_new_pin), "", stringResource(R.string.live_parental_pin), onSave = { p ->
            if (p.length == 4 && p.all(Char::isDigit)) { pin = p; step = 1 } else { vm.notice.value = badPin; step = null }
        }, keyboard = KeyboardType.NumberPassword, secret = true) { step = null }
        1 -> TextPrompt(stringResource(R.string.set_b_parental_confirm_pin), "", stringResource(R.string.live_parental_pin), onSave = { p ->
            if (p == pin) step = 2 else { vm.notice.value = mismatch; step = null }
        }, keyboard = KeyboardType.NumberPassword, secret = true) { step = null }
        2 -> TextPrompt(stringResource(R.string.set_b_parental_word), "", stringResource(R.string.set_b_parental_word_hint), onSave = { w ->
            // Hash now: update runs later, after `pin = ""` below (it saved the hash of an empty PIN).
            if (w.isNotBlank()) { val p = Pin.hash(pin); val h = Pin.hash(w); vm.update { it.copy(parentalOn = true, parentalPin = p, parentalWord = h) } }
            step = null; pin = ""
        }) { step = null; pin = "" }
    }
}
