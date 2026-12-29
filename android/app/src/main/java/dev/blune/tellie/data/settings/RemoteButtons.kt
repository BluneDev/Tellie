package dev.blune.tellie.data.settings

import android.view.KeyEvent
import androidx.annotation.StringRes
import dev.blune.tellie.R

/** What a remote button the user assigned does. */
enum class RemoteAction(@StringRes val labelRes: Int) {
    LAST_CHANNEL(R.string.set_b_btn_last_channel), LIVE_TV(R.string.live_tab_live), HOME(R.string.v13_tab_home),
    MOVIES(R.string.live_tab_movies), SERIES(R.string.live_tab_series), SPORTS(R.string.live_tab_sports), SEARCH(R.string.live_tab_search),
    RECORDINGS(R.string.live_tab_recordings), RECORD(R.string.set_b_btn_record), SETTINGS(R.string.live_tab_settings),
    PROGRAMME_INFO(R.string.live_menu_info), GUIDE(R.string.live_tv_guide),
}

/** [AppSettings.remoteButtons]: "keycode:ACTION,…"; unknown actions are dropped. */
fun parseRemoteButtons(s: String): Map<Int, RemoteAction> = s.split(',').mapNotNull { part ->
    val (code, action) = part.split(':').takeIf { it.size == 2 } ?: return@mapNotNull null
    code.toIntOrNull()?.let { c -> RemoteAction.entries.find { it.name == action }?.let { c to it } }
}.toMap()

/** The buttons that act now: number buttons typing channel numbers keep doing that. */
fun activeRemoteButtons(s: AppSettings): Map<Int, RemoteAction> = parseRemoteButtons(s.remoteButtons).filterKeys { assignableKey(it, s.numberButtonsForChannels) }

fun encodeRemoteButtons(m: Map<Int, RemoteAction>): String = m.entries.joinToString(",") { "${it.key}:${it.value.name}" }

private fun digitKey(code: Int) = code in KeyEvent.KEYCODE_0..KeyEvent.KEYCODE_9 || code in KeyEvent.KEYCODE_NUMPAD_0..KeyEvent.KEYCODE_NUMPAD_9

/** Buttons that move around the app, play, change channel or belong to the system: never taken over. */
private val KEPT = setOf(
    KeyEvent.KEYCODE_DPAD_UP, KeyEvent.KEYCODE_DPAD_DOWN, KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent.KEYCODE_DPAD_CENTER,
    KeyEvent.KEYCODE_ENTER, KeyEvent.KEYCODE_NUMPAD_ENTER, KeyEvent.KEYCODE_BACK, KeyEvent.KEYCODE_ESCAPE, KeyEvent.KEYCODE_HOME, KeyEvent.KEYCODE_POWER,
    KeyEvent.KEYCODE_VOLUME_UP, KeyEvent.KEYCODE_VOLUME_DOWN, KeyEvent.KEYCODE_VOLUME_MUTE, KeyEvent.KEYCODE_UNKNOWN,
    KeyEvent.KEYCODE_CHANNEL_UP, KeyEvent.KEYCODE_CHANNEL_DOWN, KeyEvent.KEYCODE_MEDIA_PLAY, KeyEvent.KEYCODE_MEDIA_PAUSE,
    KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE, KeyEvent.KEYCODE_MEDIA_STOP, KeyEvent.KEYCODE_MEDIA_FAST_FORWARD, KeyEvent.KEYCODE_MEDIA_REWIND,
)

/** Number buttons only with [numbersForChannels] off. */
fun assignableKey(code: Int, numbersForChannels: Boolean = true): Boolean = !(numbersForChannels && digitKey(code)) && code !in KEPT

/** A first guess for a newly pressed button; the user can change it. */
fun suggestedAction(code: Int): RemoteAction = when (code) {
    KeyEvent.KEYCODE_LAST_CHANNEL -> RemoteAction.LAST_CHANNEL
    KeyEvent.KEYCODE_DVR, KeyEvent.KEYCODE_MEDIA_RECORD -> RemoteAction.RECORD
    KeyEvent.KEYCODE_SEARCH -> RemoteAction.SEARCH
    KeyEvent.KEYCODE_SETTINGS -> RemoteAction.SETTINGS
    KeyEvent.KEYCODE_INFO -> RemoteAction.PROGRAMME_INFO
    KeyEvent.KEYCODE_GUIDE -> RemoteAction.GUIDE
    else -> RemoteAction.LIVE_TV
}

/** The button's name as Android knows it ("KEYCODE_PROG_RED" → "Prog Red"). shortcut: English only; translate the common ones if asked. */
fun keyName(code: Int): String = when (code) {
    KeyEvent.KEYCODE_PROG_RED -> "Red"; KeyEvent.KEYCODE_PROG_GREEN -> "Green"; KeyEvent.KEYCODE_PROG_YELLOW -> "Yellow"; KeyEvent.KEYCODE_PROG_BLUE -> "Blue"
    else -> KeyEvent.keyCodeToString(code).removePrefix("KEYCODE_").split('_').joinToString(" ") { w -> w.lowercase().replaceFirstChar { it.uppercase() } }
}

/** While Settings waits for "press the button", the next key press goes here instead of the screen. */
object RemoteCapture { @Volatile var listener: ((Int) -> Unit)? = null }
