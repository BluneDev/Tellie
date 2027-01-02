package dev.blune.tellie.ui.vod

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.res.stringResource
import dev.blune.tellie.R

/** The button beside Play, while External Player is on. Its own function: the detail screen is near the size a device rejects. */
@Composable
internal fun ExternalButton(vm: VodViewModel, item: VodItem, url: String?, title: String, episode: String = "", startMs: Long = 0) {
    val on by vm.externalPlayer.collectAsState()
    if (on && url != null) Btn(stringResource(R.string.set_b_external_player)) { vm.play(url, item, episode, startMs, external = title) }
}
