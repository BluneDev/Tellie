package dev.blune.tellie.ui.vod

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import dev.blune.tellie.R
import dev.blune.tellie.ui.ContextMenu
import dev.blune.tellie.ui.onLongOk

/**
 * Hold OK on a film's or series' poster: play it in another app. Gives the modifier for a poster, which does nothing while
 * External Player is off in Settings.
 */
@Composable
fun externalHold(vm: VodViewModel): (VodItem?) -> Modifier {
    val on by vm.externalPlayer.collectAsState()
    var menu by remember { mutableStateOf<VodItem?>(null) }
    menu?.let { item ->
        ContextMenu(item.name, listOf(stringResource(R.string.set_b_external_player) to { menu = null; vm.playExternally(item) })) { menu = null }
    }
    return { item -> if (on && item != null) Modifier.onLongOk { menu = item } else Modifier }
}

/** The button beside Play, while External Player is on. Its own function: the detail screen is near the size a device rejects. */
@Composable
internal fun ExternalButton(vm: VodViewModel, item: VodItem, url: String?, title: String, episode: String = "", startMs: Long = 0) {
    val on by vm.externalPlayer.collectAsState()
    if (on && url != null) Btn(stringResource(R.string.set_b_external_player)) { vm.play(url, item, episode, startMs, external = title) }
}
