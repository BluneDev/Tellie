package dev.blune.tellie.ui.vod

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.media3.ui.PlayerView
import androidx.tv.material3.Text
import dev.blune.tellie.R
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.player.PlayerManager
import dev.blune.tellie.ui.FocusBox
import dev.blune.tellie.ui.onTouchTap
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.LocalGlassBackdrop
import dev.blune.tellie.ui.live.backgroundBitmap
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.drawscope.CanvasDrawScope
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.layout.findRootCoordinates
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.unit.toSize

/** The film or episode left playing after Back, for the screens that show it. */
class KeptPicture(val player: PlayerManager, val kind: Kind, val onFull: () -> Unit, val onStop: () -> Unit)

/** Null while nothing is kept playing. */
val LocalKeptPicture = compositionLocalOf<KeptPicture?> { null }

/** The kept picture itself, as the guide shows a live channel: top right of Movies, Series and a title's page. */
@Composable
fun KeptVodPreview(kept: KeptPicture, modifier: Modifier, /** On Full screen, so a screen can send the remote there. */ focus: FocusRequester? = null) {
    val colors = LocalTheme.current.colors
    val glass = LocalGlassBackdrop.current
    // Where this sits on the screen, to fade the picture into the very patch of background behind it.
    var origin by remember { mutableStateOf(Offset.Zero) }
    var screen by remember { mutableStateOf(Size.Zero) }
    Box(modifier.onGloballyPositioned { origin = it.positionInRoot(); screen = it.findRootCoordinates().size.toSize() }) {
        AndroidView(
            factory = { ctx -> PlayerView(ctx).apply {
                useController = false
                resizeMode = AspectRatioFrameLayout.RESIZE_MODE_FIT
                setShutterBackgroundColor(android.graphics.Color.TRANSPARENT)
                kept.player.attach(this)
            } },
            onRelease = { kept.player.detach(it) },
            modifier = Modifier.fillMaxSize(),
        )
        // The picture fades into the page at its left and foot, as the guide's does; the video surface is under these.
        Box(Modifier.fillMaxSize().drawWithCache {
            val bg = if (glass == null) backgroundBitmap(colors, this, size, origin, screen) else null
            fun faded(mask: Brush) = ImageBitmap(size.width.toInt().coerceAtLeast(1), size.height.toInt().coerceAtLeast(1)).also { patch ->
                CanvasDrawScope().draw(this, layoutDirection, androidx.compose.ui.graphics.Canvas(patch), size) {
                    if (bg != null) drawImage(bg) else translate(-origin.x, -origin.y) { drawImage(glass!!.sharp) }
                    drawRect(mask, blendMode = BlendMode.DstIn)
                }
            }
            val left = faded(Brush.horizontalGradient(0f to Color.Black, .45f to Color.Transparent))
            val foot = faded(Brush.verticalGradient(.6f to Color.Transparent, 1f to Color.Black))
            // The top too, as on Windows: a wide film's black bar showed there, and the menu lies over it.
            val head = faded(Brush.verticalGradient(0f to Color.Black, .13f to Color.Black.copy(alpha = .92f), .4f to Color.Transparent))
            onDrawBehind { drawImage(left); drawImage(foot); drawImage(head) }
        })
        Box(Modifier.fillMaxSize().onTouchTap { kept.onFull() })
        KeptControls(kept, Modifier.align(Alignment.BottomEnd).padding(end = 30.dp, bottom = 10.dp), focus)
    }
}

/** MOVIE or SERIES, Full screen and Stop. */
@Composable
fun KeptControls(kept: KeptPicture, modifier: Modifier, focus: FocusRequester? = null) {
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(
            stringResource(if (kept.kind == Kind.MOVIE) R.string.vod_kept_movie else R.string.vod_kept_series),
            fontSize = 10.sp, fontWeight = FontWeight.SemiBold, color = Color.White,
            modifier = Modifier.clip(RoundedCornerShape(10.dp)).background(Color(0x99000000)).padding(horizontal = 8.dp, vertical = 4.dp),
        )
        KeptPill(stringResource(R.string.vod_kept_full), kept.onFull, if (focus != null) Modifier.focusRequester(focus) else Modifier)
        KeptPill(stringResource(R.string.vod_kept_stop), kept.onStop)
    }
}

@Composable
private fun KeptPill(label: String, onClick: () -> Unit, modifier: Modifier = Modifier) = FocusBox(onClick = onClick, modifier = modifier) { focused ->
    Text(
        label, fontSize = 10.sp, fontWeight = FontWeight.SemiBold, color = if (focused) Color.Black else Color.White,
        modifier = Modifier.clip(RoundedCornerShape(10.dp)).background(if (focused) Color.White else Color(0x99000000)).padding(horizontal = 10.dp, vertical = 4.dp),
    )
}
