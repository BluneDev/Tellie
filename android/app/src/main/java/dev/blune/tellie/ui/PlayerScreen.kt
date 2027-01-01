package dev.blune.tellie.ui

import kotlinx.coroutines.withTimeoutOrNull
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.ui.input.pointer.pointerInput
import dev.blune.tellie.data.settings.delta
import dev.blune.tellie.ui.hasCatchUp
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.ui.viewinterop.AndroidView
import android.view.ViewGroup
import androidx.core.view.updateLayoutParams
import androidx.media3.ui.PlayerView
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import dev.blune.tellie.data.settings.VideoAspect
import kotlinx.coroutines.delay
import dev.blune.tellie.R
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.player.PlayerManager
import androidx.tv.material3.Text
import dev.blune.tellie.ui.live.LiveOverlay
import dev.blune.tellie.ui.live.LiveViewModel

private val OK = setOf(Key.DirectionCenter, Key.Enter, Key.NumPadEnter)

/** Full-screen playback. Live ([liveVm] set) adds the info overlay (OK opens, Back closes, 5s auto-hide) and Up/Down (or Left/Right) zapping. */
@Composable
fun PlayerScreen(player: PlayerManager, title: String, liveVm: LiveViewModel? = null, onGuide: () -> Unit = {}, matchFrameRate: Boolean = false, showClock: Boolean = false, clockCorner: dev.blune.tellie.data.settings.PlayerClockCorner = dev.blune.tellie.data.settings.PlayerClockCorner.TOP_RIGHT,
                 aspect: VideoAspect = VideoAspect.AUTO, onCategories: () -> Unit = onGuide, onSettings: () -> Unit = {},
                 /** Where the episode's intro is, in ms: Skip intro shows while inside it (#71). */ intro: LongRange? = null,
                 /** The episode playing has one after it (#71): its button shows near the end. */ next: NextUp? = null) {
    val live = liveVm != null
    val context = androidx.compose.ui.platform.LocalContext.current
    if (matchFrameRate) MatchFrameRate(player, context as? android.app.Activity)
    val zapLeftRight = liveVm?.settings?.collectAsState()?.value?.zapLeftRight == true
    val dpadKeys = liveVm?.settings?.collectAsState()?.value?.dpadKeys.orEmpty()
    val dpad = remember(dpadKeys) { dev.blune.tellie.data.settings.parseDpadKeys(dpadKeys) }
    val focused = liveVm?.focused?.collectAsState()?.value
    val name = focused?.displayName(liveVm.strip.collectAsState().value) ?: title
    // Kept with the channel it is for: a stream that fails inside play() reports before a zap's effects run.
    var failure by remember { mutableStateOf<Pair<Long?, String>?>(null) }
    val shownName by androidx.compose.runtime.rememberUpdatedState(if (live) name else title) // the zapped-to channel, not the first
    // The view model's value, not the composed one: a zap sets it, then plays, before the next recomposition.
    LaunchedEffect(Unit) { player.errors.collect { failure = liveVm?.focused?.value?.id to context.getString(R.string.live_err_cant_play, shownName, dev.blune.tellie.player.playErrorText(context, it)) } }
    val error = failure?.takeIf { it.first == focused?.id }?.second
    // The stream came back (another source of the channel, or a later try): the message goes.
    LaunchedEffect(failure) {
        while (failure != null) { delay(1_000); if (player.player.playbackState == androidx.media3.common.Player.STATE_READY) failure = null }
    }

    var overlay by remember { mutableStateOf(false) }
    var lastKey by remember { mutableLongStateOf(0L) }
    var menuOpen by remember { mutableStateOf(false) }
    val keys = remember { FocusRequester() }
    val leftHeld = remember { BooleanArray(1) }
    val backHeld = remember { BooleanArray(1) }
    BackHandler(enabled = overlay) { overlay = false }
    // In the small picture-in-picture window the overlay would cover the picture: close it, and keep it closed.
    LaunchedEffect(PipState.active) { if (PipState.active) overlay = false }
    LaunchedEffect(overlay, lastKey, menuOpen) {
        if (overlay) { if (!menuOpen) { delay(5_000); overlay = false } }
        else if (live) { withFrameNanos { }; runCatching { keys.requestFocus() } }
    }

    var inIntro by remember { mutableStateOf(false) }
    LaunchedEffect(intro) {
        inIntro = false
        if (intro != null) while (true) { inIntro = player.player.currentPosition.let { it >= intro.first && it < intro.last - 1_000 }; delay(500) }
    }
    // Read while drawing only: the shade moves ten times a second.
    var shade by remember { androidx.compose.runtime.mutableFloatStateOf(0f) }
    var nextShown by remember { mutableStateOf(false) }
    var stayed by remember(next?.url) { mutableStateOf(false) }
    LaunchedEffect(next?.url) {
        nextShown = false
        if (next != null) while (true) {
            val at = dev.blune.tellie.player.nextShade(player.player.currentPosition, player.player.duration)
            shade = at ?: 0f
            nextShown = at != null
            delay(if (at == null) 500 else 100)
        }
    }
    val offerNext = next != null && nextShown && !stayed && error == null
    BackHandler(enabled = offerNext) { stayed = true; next?.onStay?.invoke() }
    val skip = androidx.compose.runtime.rememberUpdatedState(if (inIntro && intro != null) ({ player.player.seekTo(intro.last); inIntro = false }) else if (offerNext) next!!.onPlay else null)

    // Live pause (#79): the remote's media keys; without them, the overlay's buttons.
    val shifting = player.shifting.collectAsState().value && live
    val held = remember { ScanHold() }
    fun mediaKey(e: androidx.compose.ui.input.key.KeyEvent): Boolean {
        if (e.key == Key.MediaRewind || e.key == Key.MediaFastForward) return held.key(e, if (e.key == Key.MediaRewind) -1 else 1, player)
        val act: () -> Unit = when (e.key) {
            Key.MediaPlayPause -> ({ player.shiftPause(player.player.playWhenReady) })
            Key.MediaPause -> ({ player.shiftPause(true) })
            Key.MediaPlay -> ({ player.shiftPause(false) })
            else -> return false
        }
        if (e.type == KeyEventType.KeyDown) act()
        return true
    }
    // Leaving full screen: the channel plays on (behind live) in the guide's preview.
    androidx.compose.runtime.DisposableEffect(live) { onDispose { if (live) player.shiftPause(false) } }

    Box(
        Modifier.fillMaxSize().background(Color.Black)
            .onPreviewKeyEvent { lastKey = System.nanoTime(); (shifting || live && it.key == Key.MediaRewind) && mediaKey(it) || liveVm?.numberKey(it, true) == true },
    ) {
        // 16:9 / 4:3: the view is boxed to that shape and the picture stretched to fill it; Fill zooms and crops.
        val box = when (aspect) { VideoAspect.WIDE -> 16f / 9; VideoAspect.STANDARD -> 4f / 3; else -> null }
        var filmView by remember { mutableStateOf<PlayerView?>(null) }
        if (!live) BackHidesControls(filmView)
        AndroidView(
            factory = { ctx -> VodPlayerView(ctx, { player.isCatchUp }) { skip.value }.also {
                it.useController = !live
                if (!live) { insetControls(it); it.setShowSubtitleButton(true); filmView = it } // shown beside the cog only when the file has subtitles
                player.attach(it)
                if (live) it.isFocusable = false else it.requestFocus()
            } },
            update = {
                // A channel change keeps the last picture up until the new one draws, not black.
                it.setKeepContentOnPlayerReset(live)
                it.resizeMode = when (aspect) {
                    VideoAspect.AUTO -> AspectRatioFrameLayout.RESIZE_MODE_FIT
                    VideoAspect.FILL -> AspectRatioFrameLayout.RESIZE_MODE_ZOOM
                    else -> AspectRatioFrameLayout.RESIZE_MODE_FILL
                }
            },
            onRelease = { player.detach(it) },
            modifier = if (box == null) Modifier.fillMaxSize() else Modifier.align(Alignment.Center).fillMaxHeight().aspectRatio(box, matchHeightConstraintsFirst = true),
        )
        if (liveVm != null) PictureCover(player, liveVm, failed = error != null)
        if (!live) SkipTotal(player, Modifier.align(Alignment.Center))
        if (inIntro && intro != null) Text(androidx.compose.ui.res.stringResource(dev.blune.tellie.R.string.vod_skip_intro), fontSize = 15.sp, color = Color.Black,
            modifier = Modifier.align(Alignment.BottomEnd).padding(end = 48.dp, bottom = 110.dp).background(Color.White, RoundedCornerShape(8.dp))
                .onTouchTap { skip.value?.invoke() }.padding(horizontal = 18.dp, vertical = 9.dp))
        // A lighter shade sweeps across as the last seconds run out; with Auto-play off there's nothing to count down to.
        else if (offerNext) Text(androidx.compose.ui.res.stringResource(R.string.vod_next_episode), fontSize = 15.sp, color = Color.Black,
            modifier = Modifier.align(Alignment.BottomEnd).padding(end = 48.dp, bottom = 110.dp).clip(RoundedCornerShape(8.dp))
                .drawBehind {
                    drawRect(if (next!!.countdown) Color(0xFFA6ACB8) else Color.White)
                    if (next.countdown) drawRect(Color.White, size = androidx.compose.ui.geometry.Size(size.width * shade, size.height))
                }
                .onTouchTap { skip.value?.invoke() }.padding(horizontal = 18.dp, vertical = 9.dp))
        if (liveVm != null) {
            // Key target while the overlay is closed. OK opens on key-up, so the same press can't also click the TV guide card.
            // An arrow's action (#21): zaps repeat while held; the others act once, on the first press.
            // #151: actions that leave the player wait for the key-up, as Back does, so the release can't land on the next page.
            // #170: keys call this on press and release; zaps act on the press (or a swipe / single-shot call with first), not the release.
            fun arrow(k: dev.blune.tellie.data.settings.Dpad, first: Boolean, up: Boolean = true) {
                when (dev.blune.tellie.data.settings.dpadAction(k, zapLeftRight, dpad)) {
                    dev.blune.tellie.data.settings.DpadAction.CHANNEL_PREV -> if (!up || first) liveVm.zapBy(-1)
                    dev.blune.tellie.data.settings.DpadAction.CHANNEL_NEXT -> if (!up || first) liveVm.zapBy(1)
                    dev.blune.tellie.data.settings.DpadAction.WATCHED_BACK -> if (!up || first) liveVm.toPreviousChannel(1)
                    dev.blune.tellie.data.settings.DpadAction.WATCHED_FORWARD -> if (!up || first) liveVm.toPreviousChannel(-1)
                    dev.blune.tellie.data.settings.DpadAction.GUIDE -> if (up) onGuide()
                    dev.blune.tellie.data.settings.DpadAction.CATEGORIES -> if (up) onCategories()
                    dev.blune.tellie.data.settings.DpadAction.INFO -> if (first && !up) overlay = true
                    dev.blune.tellie.data.settings.DpadAction.SETTINGS -> if (up) onSettings()
                    dev.blune.tellie.data.settings.DpadAction.MULTI_WATCH -> if (first && !up) focused?.let { liveVm.multiWatch.tryEmit(it) }
                    else -> Unit
                }
            }
            Box(Modifier.fillMaxSize().focusRequester(keys).focusable().pointerInput(focused, overlay) {
                // Touch (#29): tap = OK (the overlay; again closes it), swipe = that arrow's action, long press on catch-up = hold Left.
                awaitEachGesture {
                    val down = awaitFirstDown()
                    var last = down.position
                    fun moved() = (last - down.position).getDistance() > viewConfiguration.touchSlop
                    var lastEv: androidx.compose.ui.input.pointer.PointerEvent? = null
                    val lifted = withTimeoutOrNull(viewConfiguration.longPressTimeoutMillis) {
                        do { val e = awaitPointerEvent(); lastEv = e; e.changes.firstOrNull()?.let { last = it.position } } while (e.changes.any { it.pressed })
                        true
                    }
                    val long = lifted == null && !moved()
                    if (lifted == null) do { val e = awaitPointerEvent(); lastEv = e; e.changes.firstOrNull()?.let { last = it.position } } while (e.changes.any { it.pressed })
                    val d = last - down.position
                    // The system took this touch for its Back gesture (an edge swipe): Compose ends it with a consumed release at the same instant.
                    // It is not a tap. Acting on it opened this overlay, and the Back that follows a moment later only closed the overlay again,
                    // so the gesture never left the channel.
                    if (lastEv?.changes?.all { it.isConsumed && it.uptimeMillis == it.previousUptimeMillis } == true) return@awaitEachGesture
                    val swipe = 48.dp.toPx()
                    when {
                        long -> if (focused?.hasCatchUp == true) liveVm.jumpBack(focused)
                        overlay -> overlay = false
                        kotlin.math.abs(d.y) > swipe && kotlin.math.abs(d.y) > kotlin.math.abs(d.x) ->
                            arrow(if (d.y < 0) dev.blune.tellie.data.settings.Dpad.UP else dev.blune.tellie.data.settings.Dpad.DOWN, first = true)
                        kotlin.math.abs(d.x) > swipe -> arrow(if (d.x < 0) dev.blune.tellie.data.settings.Dpad.LEFT else dev.blune.tellie.data.settings.Dpad.RIGHT, first = true)
                        !moved() -> liveVm.lockedChannel.value?.let { liveVm.preview(it) } ?: run { overlay = true }
                    }
                }
            }.onKeyEvent { e ->
                if (overlay) return@onKeyEvent false
                val k = when (e.key) {
                    Key.DirectionUp -> dev.blune.tellie.data.settings.Dpad.UP; Key.DirectionDown -> dev.blune.tellie.data.settings.Dpad.DOWN
                    Key.DirectionLeft -> dev.blune.tellie.data.settings.Dpad.LEFT; Key.DirectionRight -> dev.blune.tellie.data.settings.Dpad.RIGHT
                    else -> null
                }
                when {
                    // A parental-locked channel: OK asks for the PIN again instead of opening the overlay.
                    // Blue: the Scoreboard on and off.
                    e.key == Key.ProgramBlue -> { if (e.type == KeyEventType.KeyDown) liveVm.toggleScoreboard(); true }
                    e.key in OK -> { if (e.type == KeyEventType.KeyUp) liveVm.lockedChannel.value?.let { liveVm.preview(it) } ?: run { overlay = true }; true }
                    // Catch-up channel: Left acts on key-up, and held it jumps 30 s back into catch-up of the programme on now.
                    e.key == Key.DirectionLeft && focused?.hasCatchUp == true -> {
                        if (e.type == KeyEventType.KeyDown && e.nativeKeyEvent.repeatCount > 0) { if (!leftHeld[0]) { leftHeld[0] = true; liveVm.jumpBack(focused) } }
                        else if (e.type == KeyEventType.KeyUp) {
                            if (!leftHeld[0]) arrow(dev.blune.tellie.data.settings.Dpad.LEFT, first = true)
                            leftHeld[0] = false
                        }
                        true
                    }
                    // By default one pair zaps and the other steps through the channels watched before (Playback › View Previous Channel With).
                    k != null -> { if (e.type == KeyEventType.KeyDown) arrow(k, e.nativeKeyEvent.repeatCount == 0, up = false) else if (e.type == KeyEventType.KeyUp) arrow(k, first = false); true }
                    // Back set to Last channel: a tap flips, held it leaves. With no channel before this one it leaves too.
                    e.key == Key.Back && liveVm.settings.value.backLastChannel -> when (e.type) {
                        KeyEventType.KeyDown -> { backHeld[0] = e.nativeKeyEvent.repeatCount > 0; false }
                        else -> !backHeld[0] && liveVm.lastChannel()
                    }
                    // #145: Back held stops the stream; its release still goes back to the guide.
                    e.key == Key.Back && e.type == KeyEventType.KeyDown && e.nativeKeyEvent.repeatCount == 1 -> { player.stop(); false }
                    // The remote's Channel Up/Down zap whatever the arrow setting (Up = next channel).
                    e.key == Key.ChannelUp || e.key == Key.ChannelDown -> { if (e.type == KeyEventType.KeyDown) liveVm.zapBy(if (e.key == Key.ChannelUp) 1 else -1); true }
                    else -> false
                }
            })
            if (overlay && !PipState.active) LiveOverlay(liveVm, onGuide = onGuide, onPick = { liveVm.switchTo(it); overlay = false }, onClose = { overlay = false }, onMenuOpen = { menuOpen = it })
        }
        val buffering = player.buffering.collectAsState().value
        val slow = slowLoading(buffering, focused?.id)
        if (buffering && (!live || slow) && error == null) Spinner(Modifier.align(Alignment.Center), size = 40.dp)
        // Playing behind live, the badge shows only for a while after a key or the overlay (#79): the overlay's LIVE button still tells.
        var recent by remember { mutableStateOf(true) }
        LaunchedEffect(lastKey, overlay) { recent = true; delay(5_000); recent = false }
        if (shifting && !overlay) ShiftBadge(player, recent, Modifier.align(Alignment.TopStart).padding(top = 27.dp, start = 48.dp))
        if (player.showStats.collectAsState().value && !overlay) StatsPanel(player, Modifier.align(Alignment.TopStart).padding(top = 64.dp, start = 48.dp))
        // The info overlay has its own clock in the same place.
        if (showClock && !overlay) PlayerClock(when (clockCorner) {
            dev.blune.tellie.data.settings.PlayerClockCorner.TOP_RIGHT -> Modifier.align(Alignment.TopEnd).padding(top = 27.dp, end = 48.dp)
            dev.blune.tellie.data.settings.PlayerClockCorner.TOP_LEFT -> Modifier.align(Alignment.TopStart).padding(top = 27.dp, start = 48.dp)
            dev.blune.tellie.data.settings.PlayerClockCorner.BOTTOM_RIGHT -> Modifier.align(Alignment.BottomEnd).padding(bottom = 27.dp, end = 48.dp)
            dev.blune.tellie.data.settings.PlayerClockCorner.BOTTOM_LEFT -> Modifier.align(Alignment.BottomStart).padding(bottom = 27.dp, start = 48.dp)
        })
        // #117: a zap (also Previous, or a pick in the overlay) shows the channel and what's on for 4 s; keys keep zapping.
        if (liveVm != null) {
            var zapBanner by remember { mutableStateOf(false) }
            var bannerFor by remember { mutableStateOf(focused?.id) } // not for the channel full screen opened on
            LaunchedEffect(focused?.id) {
                val id = focused?.id
                if (id == null || id == bannerFor) return@LaunchedEffect
                bannerFor = id; zapBanner = true; delay(4_000); zapBanner = false
            }
            if (zapBanner && !overlay) dev.blune.tellie.ui.live.ZapBanner(liveVm, Modifier.align(Alignment.BottomStart))
        }
        // Scoreboard on the picture: scores and the league table, on the right (or left); never takes focus. Blue on the remote toggles it.
        if (liveVm != null) {
            val sb = liveVm.settings.collectAsState().value
            if (sb.scoreboardOn) {
                val view = liveVm.scoreboard.collectAsState().value
                LaunchedEffect(focused?.id) {
                    liveVm.scoreboard.value = null
                    liveVm.refreshScoreboard(); delay(5_000); liveVm.refreshScoreboard() // the second look: the guide for a new channel can arrive late
                    while (true) { delay(60_000); liveVm.refreshScoreboard() }
                }
                if (view != null && !overlay) dev.blune.tellie.ui.live.ScoreboardPanel(view, sb.scoreboardSizePercent / 100f,
                    Modifier.align(if (sb.scoreboardSide == "Left") Alignment.CenterStart else Alignment.CenterEnd).padding(horizontal = 24.dp, vertical = 60.dp))
            }
        }
        error?.let {
            Text(it, color = Color.White, modifier = Modifier.align(Alignment.Center).background(Color(0xCC000000)).padding(24.dp))
        }
        liveVm?.lockedChannel?.collectAsState()?.value?.let { ch ->
            val app = liveVm.settings.collectAsState().value.unlockFor == dev.blune.tellie.data.parental.UnlockFor.APP
            Text(androidx.compose.ui.res.stringResource(dev.blune.tellie.R.string.live_parental_locked, ch.displayName(liveVm.strip.collectAsState().value)) +
                (if (app) "\n" + androidx.compose.ui.res.stringResource(dev.blune.tellie.R.string.live_parental_locked_app) else "") +
                "\n" + androidx.compose.ui.res.stringResource(dev.blune.tellie.R.string.live_parental_locked_ok),
                color = Color.White, textAlign = androidx.compose.ui.text.style.TextAlign.Center,
                modifier = Modifier.align(Alignment.Center).background(Color(0xCC000000), androidx.compose.foundation.shape.RoundedCornerShape(12.dp)).padding(24.dp))
        }
    }
}

/** The next episode: [url] is the one playing. [countdown]: it starts by itself at the end. */
class NextUp(val url: String, val countdown: Boolean, val onPlay: () -> Unit, val onStay: () -> Unit)

/** One press of rewind or fast forward on live TV. */
/**
 * Rewind / fast-forward keys (#79): held = 2x until let go; a press (acted on when let go) = 2x, 3x, 4x.
 * Repeats come while held, so the first press can't tell yet.
 */
internal class ScanHold {
    private var holding = false
    fun key(e: androidx.compose.ui.input.key.KeyEvent, dir: Int, player: PlayerManager): Boolean {
        // Set to skip: each press, and each repeat while held, is one jump.
        if (dev.blune.tellie.player.SkipStep.ffSkips && player.shifting.value) {
            if (e.type == KeyEventType.KeyDown) player.shiftBy(dir * dev.blune.tellie.player.SkipStep.liveMs)
            return true
        }
        when (e.type) {
            KeyEventType.KeyDown -> if (e.nativeKeyEvent.repeatCount > 0 && !holding) { holding = true; player.setScan(2 * dir) }
            KeyEventType.KeyUp -> if (holding) { holding = false; player.setScan(0) } else player.shiftScan(dir)
        }
        return true
    }
}

/** "◀◀ 2x" / "2x ▶▶"; null at normal speed. */
internal fun scanLabel(speed: Int): String? = when { speed < 0 -> "◀◀ ${-speed}x"; speed > 0 -> "${speed}x ▶▶"; else -> null }
/** Nearer live than this counts as live. */
internal const val SHIFT_LIVE = 10_000L

/** (paused, ms behind live), twice a second; null = no live pause on this channel. */
@Composable
internal fun shiftNow(player: PlayerManager): Pair<Boolean, Long>? = androidx.compose.runtime.produceState(shiftRead(player), player) {
    while (true) { delay(500); value = shiftRead(player) }
}.value

private fun shiftRead(player: PlayerManager) = player.shiftState()?.let { (behind, _) -> !player.player.playWhenReady to behind / 1000 * 1000 }

/** "-2:35", "-1:02:35". */
internal fun shiftLabel(ms: Long): String = (ms / 1000).let { s -> if (s >= 3600) "-%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "-%d:%02d".format(s / 60, s % 60) }

/** Paused, scanning, or behind live and [recent]. */
internal fun shiftBadgeShown(paused: Boolean, behind: Long, scanning: Boolean, recent: Boolean) = paused || scanning || recent && behind >= SHIFT_LIVE

/** Full screen while paused or scanning, and for a few seconds after a key while behind live. */
@Composable
private fun ShiftBadge(player: PlayerManager, recent: Boolean, modifier: Modifier) {
    val (paused, behind) = shiftNow(player) ?: return
    val scan = scanLabel(player.scan.collectAsState().value)
    if (!shiftBadgeShown(paused, behind, scan != null, recent)) return
    Text((scan?.let { "$it  " } ?: if (paused) androidx.compose.ui.res.stringResource(R.string.live_paused) + "  " else "") + shiftLabel(behind), fontSize = 14.sp, color = Color.White,
        modifier = modifier.background(Color(0x99000000), RoundedCornerShape(50)).padding(horizontal = 14.dp, vertical = 4.dp))
}

/** #139: refreshed every second while shown. */
@Composable
private fun StatsPanel(player: PlayerManager, modifier: Modifier) {
    var lines by remember { mutableStateOf(player.stats()) }
    LaunchedEffect(player) { while (true) { delay(1_000); lines = player.stats() } }
    Text(lines.joinToString("\n"), fontSize = 11.sp, lineHeight = 15.sp, color = Color.White, fontFamily = androidx.compose.ui.text.font.FontFamily.Monospace,
        modifier = modifier.clip(RoundedCornerShape(8.dp)).background(Color(0xB3000000)).padding(horizontal = 10.dp, vertical = 6.dp))
}

/** Its own composable, so the minute tick recomposes only this Text. */
@Composable
private fun PlayerClock(modifier: Modifier) {
    val now by androidx.compose.runtime.produceState(System.currentTimeMillis()) {
        while (true) { delay(60_000 - System.currentTimeMillis() % 60_000); value = System.currentTimeMillis() }
    }
    // No backing, as the guide's ping; the shadow keeps it readable on bright pictures.
    Text(clockTime(now), fontSize = 14.sp, color = Color.White, modifier = modifier.padding(horizontal = 14.dp, vertical = 4.dp),
        style = androidx.compose.ui.text.TextStyle(shadow = androidx.compose.ui.graphics.Shadow(Color.Black, blurRadius = 6f)))
}

/** Moves the controller's bottom bar (cog, time) and time bar into the TV-safe area; the dark backdrop stays full-screen. */
private fun insetControls(view: PlayerView) {
    val d = view.resources.displayMetrics.density
    val side = (48 * d).toInt(); val bottom = (27 * d).toInt()
    listOf(androidx.media3.ui.R.id.exo_bottom_bar, androidx.media3.ui.R.id.exo_progress).forEach { id ->
        view.findViewById<android.view.View>(id)?.updateLayoutParams<ViewGroup.MarginLayoutParams> {
            leftMargin += side; rightMargin += side; bottomMargin += bottom
        }
    }
}

/** A film's controls (play, time bar): Back puts them away; only with them gone does it leave. */
@Composable
internal fun BackHidesControls(view: PlayerView?) {
    if (view == null) return
    var shown by remember(view) { mutableStateOf(view.isControllerFullyVisible) }
    androidx.compose.runtime.LaunchedEffect(view) { keepFocusWhenControlsHide(view) { shown = it } }
    BackHandler(enabled = shown) { view.hideController() }
}

/** When the controls hide with focus on one of their buttons (subtitles, cog), Android drops focus and the D-pad goes
 *  nowhere; hand it back to the player view so the next key shows the controls again. */
fun keepFocusWhenControlsHide(view: PlayerView, onShown: (Boolean) -> Unit = {}) {
    view.isFocusable = true
    view.setControllerVisibilityListener(PlayerView.ControllerVisibilityListener { v ->
        onShown(v == android.view.View.VISIBLE)
        if (v != android.view.View.VISIBLE && !view.isFocused) view.requestFocus()
    })
}



/** "+30 s" in the middle of a film while back or forward is pressed, whether on the remote or the player's own buttons. */
@Composable
private fun SkipTotal(player: PlayerManager, modifier: Modifier) {
    var total by remember { mutableStateOf<Int?>(null) }
    androidx.compose.runtime.DisposableEffect(player) {
        val tally = dev.blune.tellie.player.SkipTally(android.os.SystemClock::uptimeMillis)
        val on = player.player
        val listener = object : androidx.media3.common.Player.Listener {
            override fun onPositionDiscontinuity(oldPosition: androidx.media3.common.Player.PositionInfo, newPosition: androidx.media3.common.Player.PositionInfo, reason: Int) {
                if (reason != androidx.media3.common.Player.DISCONTINUITY_REASON_SEEK) return
                val step = if (player.isCatchUp) dev.blune.tellie.player.SkipStep.catchUpMs else dev.blune.tellie.player.SkipStep.ms
                total = tally.add(dev.blune.tellie.player.skipSeconds(newPosition.positionMs - oldPosition.positionMs, step) ?: return)
            }
        }
        on.addListener(listener)
        onDispose { on.removeListener(listener) }
    }
    LaunchedEffect(total) { if (total != null) { delay(dev.blune.tellie.player.SKIP_SHOWN_MS); total = null } }
    total?.let {
        Text(if (it < 0) "−${-it} s" else "+$it s", fontSize = 22.sp, color = Color.White,
            modifier = modifier.background(Color(0xB0000000), RoundedCornerShape(10.dp)).padding(horizontal = 18.dp, vertical = 9.dp))
    }
}

/** OK presses [skip] while it's offered and the controls are hidden: the view keeps the focus, which the D-pad needs to bring the controls back. */
private class VodPlayerView(context: android.content.Context, private val catchUp: () -> Boolean, private val skip: () -> (() -> Unit)?) : PlayerView(context) {
    private var swallowUp = false
    private var lastSkip = 0L
    override fun dispatchKeyEvent(event: android.view.KeyEvent): Boolean {
        // Left and Right skip 10 s as they do on a keyboard in Tellie for Windows. With the controls up they move between its buttons,
        // so for a few seconds after a skip they keep skipping (several presses in a row), then go back to moving the focus.
        val side = event.keyCode == android.view.KeyEvent.KEYCODE_DPAD_LEFT || event.keyCode == android.view.KeyEvent.KEYCODE_DPAD_RIGHT
        val p = player
        if (side && useController && p != null && p.playbackState != androidx.media3.common.Player.STATE_ENDED
            && (!isControllerFullyVisible || event.eventTime - lastSkip < 3_000)) {
            if (event.action == android.view.KeyEvent.ACTION_DOWN) {
                val step = if (catchUp()) dev.blune.tellie.player.SkipStep.catchUpMs else dev.blune.tellie.player.SkipStep.ms // Settings: Skip step
                val back = event.keyCode == android.view.KeyEvent.KEYCODE_DPAD_LEFT
                p.seekTo((p.currentPosition + if (back) -step else step).coerceIn(0L, if (p.duration > 0) p.duration else Long.MAX_VALUE))
                lastSkip = event.eventTime
                showController() // the time bar says where it went
            }
            return true
        }
        val ok = event.keyCode == android.view.KeyEvent.KEYCODE_DPAD_CENTER || event.keyCode == android.view.KeyEvent.KEYCODE_ENTER || event.keyCode == android.view.KeyEvent.KEYCODE_NUMPAD_ENTER
        if (ok && event.action == android.view.KeyEvent.ACTION_DOWN && event.repeatCount == 0) {
            swallowUp = false
            // At the end the player shows its controls by itself (focus on replay): OK still takes the button.
            if (!isControllerFullyVisible || player?.playbackState == androidx.media3.common.Player.STATE_ENDED) skip()?.let { it(); swallowUp = true; return true }
        }
        if (ok && swallowUp) { if (event.action == android.view.KeyEvent.ACTION_UP) swallowUp = false; return true }
        return super.dispatchKeyEvent(event)
    }
}

/** Playback › Match frame rate (#100): full screen sets the display mode to the stream's rate. It stays when full screen closes
 *  (the guide's mini player, the next channel is usually the same rate); MainActivity hands it back when playback stops. */
@Composable
private fun MatchFrameRate(player: PlayerManager, activity: android.app.Activity?) {
    val fps = player.formats.collectAsState().value.let { it.frameRate ?: it.measuredFrameRate }
    androidx.compose.runtime.LaunchedEffect(fps, activity) {
        val window = activity?.window
        val display = window?.decorView?.display
        if (fps == null || window == null || display == null) return@LaunchedEffect
        val mode = pickMode(display.supportedModes.toList(), display.mode, fps)
        android.util.Log.i("IptvPlayer", "match frame rate: $fps fps, display ${display.mode.physicalWidth}x${display.mode.physicalHeight}@${display.mode.refreshRate}" +
            " → ${mode?.refreshRate ?: "stay"}; modes ${display.supportedModes.joinToString { "${it.physicalWidth}x${it.physicalHeight}@${it.refreshRate}" }}")
        if (mode != null) window.attributes = window.attributes.apply { preferredDisplayModeId = mode.modeId }
    }
}

/** Hands the display mode back to the TV (Match frame rate off, or nothing playing). */
fun releaseFrameRate(activity: android.app.Activity) {
    val window = activity.window
    if (window.attributes.preferredDisplayModeId != 0) window.attributes = window.attributes.apply { preferredDisplayModeId = 0 }
}

/** The mode to switch to for [fps], or null to stay on [current]: same size, the rate [bestRate] picks. */
internal fun pickMode(modes: List<android.view.Display.Mode>, current: android.view.Display.Mode, fps: Float): android.view.Display.Mode? {
    val same = modes.filter { it.physicalWidth == current.physicalWidth && it.physicalHeight == current.physicalHeight }
    val rate = bestRate(same.map { it.refreshRate }, current.refreshRate, fps) ?: return null
    return same.firstOrNull { it.refreshRate == rate }?.takeIf { it.modeId != current.modeId }
}

/** A refresh rate that is a whole multiple of [fps] (25 fps → 50 Hz, 23.976 → 23.976 or 47.95 Hz): the closest match, then the highest;
 *  null when [current] already matches or none does. */
internal fun bestRate(rates: List<Float>, current: Float, fps: Float): Float? {
    fun err(rate: Float): Float { val k = kotlin.math.round(rate / fps).coerceAtLeast(1f); return kotlin.math.abs(rate - k * fps) / rate }
    if (fps < 10f || err(current) < 0.0005f) return null
    return rates.filter { err(it) < 0.002f }.sortedWith(compareBy<Float> { kotlin.math.round(err(it) * 10_000) }.thenByDescending { it }).firstOrNull()
}

/** True while the app is in the small picture-in-picture window; set by MainActivity. */
object PipState {
    var active by androidx.compose.runtime.mutableStateOf(false)
}
