package dev.blune.tellie.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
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
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.nativeKeyCode
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.tv.material3.Text
import dev.blune.tellie.R
import dev.blune.tellie.data.parental.ParentalGate
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.ink
import dev.blune.tellie.ui.theme.onInk
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** How long the PIN is on Android; the fourth digit opens without another press. */
private const val PIN_LENGTH = 4

/**
 * Everything in front of the app while it is locked: a number pad for the remote and for touch, and the backup word for a
 * forgotten PIN. Its own window, so neither focus nor a tap can reach the screens behind. Back leaves the app.
 */
@Composable
fun LockScreen(gate: ParentalGate, onLeave: () -> Unit) {
    Dialog(onDismissRequest = onLeave, properties = DialogProperties(usePlatformDefaultWidth = false, dismissOnClickOutside = false)) {
        val scope = rememberCoroutineScope()
        var digits by remember { mutableStateOf("") }
        var wrong by remember { mutableStateOf(false) }
        var wait by remember { mutableStateOf(gate.door.waitSeconds()) }
        var word by remember { mutableStateOf<String?>(null) }
        LaunchedEffect(wait) { if (wait > 0) { delay(1_000); wait = gate.door.waitSeconds() } }
        fun tryIt(text: String) {
            scope.launch {
                val ok = gate.open(text)
                wrong = !ok; wait = gate.door.waitSeconds(); digits = ""; if (word != null) word = ""
            }
        }
        fun press(d: Char) {
            if (digits.length >= PIN_LENGTH) return
            wrong = false
            digits += d
            if (digits.length == PIN_LENGTH) tryIt(digits)
        }
        val first = remember { FocusRequester() }
        LaunchedEffect(word == null) { withFrameNanos { }; runCatching { first.requestFocus() } }
        Box(
            Modifier.fillMaxSize().background(Brush.linearGradient(LocalTheme.current.colors.bg)).onPreviewKeyEvent { e ->
                // Number keys on a remote or keyboard.
                val n = e.key.nativeKeyCode
                val digit = when (n) {
                    in android.view.KeyEvent.KEYCODE_0..android.view.KeyEvent.KEYCODE_9 -> n - android.view.KeyEvent.KEYCODE_0
                    in android.view.KeyEvent.KEYCODE_NUMPAD_0..android.view.KeyEvent.KEYCODE_NUMPAD_9 -> n - android.view.KeyEvent.KEYCODE_NUMPAD_0
                    else -> null
                }
                if (word != null || digit == null) false else { if (e.type == KeyEventType.KeyDown) press('0' + digit); true }
            },
            contentAlignment = Alignment.Center,
        ) {
            Column(Modifier.verticalScroll(rememberScrollState()).padding(16.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Image(painterResource(dev.blune.tellie.ui.theme.themeLogo(dev.blune.tellie.ui.theme.LocalTheme.current.logo).picture), contentDescription = null, modifier = Modifier.size(48.dp).clip(RoundedCornerShape(12.dp)))
                Text(stringResource(R.string.set_b_locked_title), fontSize = 20.sp, fontWeight = FontWeight.SemiBold, color = ink, modifier = Modifier.padding(top = 10.dp))
                val prompt = stringResource(if (word != null) R.string.live_parental_enter_word else R.string.live_parental_enter_pin)
                Text(if (word == null && digits.isNotEmpty()) "●".repeat(digits.length) else prompt, fontSize = 16.sp, color = ink, modifier = Modifier.padding(top = 10.dp))
                val problem = if (wait > 0) stringResource(R.string.set_b_lock_wait, wait)
                    else if (wrong) stringResource(if (word != null) R.string.live_parental_wrong_word else R.string.live_parental_wrong_pin) else ""
                Text(problem, fontSize = 13.sp, color = ink.copy(alpha = .8f), modifier = Modifier.padding(vertical = 6.dp))
                val typed = word
                if (typed == null) {
                    listOf("123", "456", "789", "⌫0").forEach { row ->
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(bottom = 8.dp)) {
                            row.forEach { c ->
                                Key(c.toString(), if (c == '5') Modifier.focusRequester(first) else Modifier) {
                                    if (c == '⌫') { digits = digits.dropLast(1); wrong = false } else press(c)
                                }
                            }
                            if (row.length < 3) Spacer(Modifier.width(64.dp))
                        }
                    }
                } else {
                    Box(Modifier.width(320.dp)) {
                        Field(stringResource(R.string.live_parental_word), typed, KeyboardType.Password, secret = true, modifier = Modifier.focusRequester(first)) { word = it; wrong = false }
                    }
                    Spacer(Modifier.height(8.dp))
                    Key(stringResource(R.string.live_parental_unlock), Modifier) { tryIt(typed) }
                }
                Spacer(Modifier.height(8.dp))
                Key(stringResource(if (word == null) R.string.live_parental_forgot else R.string.live_parental_use_pin), Modifier) {
                    word = if (word == null) "" else null; digits = ""; wrong = false
                }
            }
        }
    }
}

@Composable
private fun Key(label: String, modifier: Modifier, onClick: () -> Unit) {
    FocusBox(onClick, modifier) { f ->
        Box(
            Modifier.clip(RoundedCornerShape(12.dp)).background(if (f) ink else ink.copy(alpha = .12f))
                .then(if (label.length == 1) Modifier.size(width = 64.dp, height = 44.dp) else Modifier.padding(horizontal = 16.dp, vertical = 10.dp)),
            contentAlignment = Alignment.Center,
        ) { Text(label, fontSize = if (label.length == 1) 19.sp else 14.sp, color = if (f) onInk else ink) }
    }
}
