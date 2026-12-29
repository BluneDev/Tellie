package dev.blune.tellie.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import dev.blune.tellie.player.PlayerManager
import dev.blune.tellie.ui.live.LiveViewModel
import kotlinx.coroutines.delay

/** How long a live channel may load, over the last picture, before the spinner comes up (as "Loading…" on Windows). */
private const val SPINNER_WAIT_MS = 1_500L

/** True once [buffering] has lasted [SPINNER_WAIT_MS]; each [channel] gets its own wait. */
@Composable
internal fun slowLoading(buffering: Boolean, channel: Any?): Boolean {
    var slow by remember(buffering, channel) { mutableStateOf(false) }
    LaunchedEffect(buffering, channel) { if (buffering) { delay(SPINNER_WAIT_MS); slow = true } }
    return slow
}

/**
 * The live picture is kept from one channel to the next, so black goes over it wherever the old one must not be seen:
 * a failed channel, a stopped stream, or a channel parental controls kept from playing.
 */
@Composable
internal fun PictureCover(player: PlayerManager, liveVm: LiveViewModel, failed: Boolean) {
    val stopped = player.playingUrl.collectAsState().value == null
    val locked = liveVm.lockedChannel.collectAsState().value != null
    val dead = player.failedUnseen.collectAsState().value
    if (failed || dead || stopped || locked) Box(Modifier.fillMaxSize().background(Color.Black))
}
