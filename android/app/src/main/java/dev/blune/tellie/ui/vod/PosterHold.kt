package dev.blune.tellie.ui.vod

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import dev.blune.tellie.R
import dev.blune.tellie.ui.ContextMenu
import dev.blune.tellie.ui.onLongOk

/** What holding OK on a poster does: [on] gives the modifier, [onGone] is told when the menu takes the title off this list. */
class PosterHold(private val open: (VodItem, () -> Unit) -> Unit) {
    fun on(item: VodItem?, onGone: () -> Unit = {}): Modifier = if (item != null) Modifier.onLongOk { open(item, onGone) } else Modifier
}

/** Hold OK on a film's or series' poster: favourite it, hide it (or show it again), or play it in another app. */
@Composable
fun posterHold(vm: VodViewModel): PosterHold {
    val external by vm.externalPlayer.collectAsState()
    var menu by remember { mutableStateOf<Pair<VodItem, () -> Unit>?>(null) }
    menu?.let { (item, onGone) ->
        val hidden = vm.isHidden(item)
        val fav = vm.favourites.collectAsState().value.any { it.id == item.id && it.kind == item.kind }
        ContextMenu(item.name, listOfNotNull(
            if (hidden) stringResource(R.string.vod_btn_unhide) to { menu = null; onGone(); vm.setHidden(item, false) }
            else stringResource(R.string.vod_btn_hide) to { menu = null; onGone(); vm.setHidden(item, true) },
            if (hidden) null else stringResource(if (fav) R.string.live_menu_fav_remove else R.string.live_menu_fav_add) to { menu = null; vm.toggleFavourite(item) },
            if (external) stringResource(R.string.set_b_external_player) to { menu = null; vm.playExternally(item) } else null,
        )) { menu = null }
    }
    return remember { PosterHold { item, onGone -> menu = item to onGone } }
}

/**
 * A hidden poster leaves its list from under the highlight: the highlight goes to the one that takes its place.
 * [at] goes on every poster of the list and [gone] is called for the one being hidden.
 */
class Landing(private val requester: FocusRequester, private val ids: List<Long>, private val wanted: androidx.compose.runtime.MutableState<Pair<Long, Int>?>) {
    fun at(index: Int): Modifier {
        val (_, slot) = wanted.value ?: return Modifier
        return if (index == slot.coerceAtMost(ids.lastIndex)) Modifier.focusRequester(requester) else Modifier
    }
    fun gone(item: VodItem, index: Int) { wanted.value = item.id to index }
}

@Composable
fun rememberLanding(items: List<VodItem>?): Landing {
    val requester = remember { FocusRequester() }
    val wanted = remember { mutableStateOf<Pair<Long, Int>?>(null) }
    val ids = items.orEmpty().map { it.id }
    LaunchedEffect(ids, wanted.value) {
        val (gone, _) = wanted.value ?: return@LaunchedEffect
        if (gone in ids) return@LaunchedEffect // the list has not caught up yet
        withFrameNanos { }
        if (ids.isNotEmpty()) runCatching { requester.requestFocus() }
        wanted.value = null
    }
    return Landing(requester, ids, wanted)
}
