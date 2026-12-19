package dev.blune.tellie.ui

import android.graphics.BitmapFactory
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import dev.blune.tellie.R
import kotlin.math.roundToInt

/** The logo shown when the app opens from cold. A key or a tap skips it. */
class Opening(play: Boolean) {
    enum class Phase { PLAYING, COVERING, GONE }
    var phase by mutableStateOf(if (play) Phase.PLAYING else Phase.GONE)
    val playing get() = phase == Phase.PLAYING
    fun end() { if (playing) phase = Phase.COVERING }
    /** Not this time: the screens start at once. */
    fun skip() { if (playing) phase = Phase.GONE }
}

/** Only where the app doesn't open straight onto the last channel: a first run, or Last channel on start off. */
internal fun opensWithLogo(start: List<Screen>) = start.lastOrNull() !is Screen.Player

/**
 * As setContent, after the opening logo. [content] isn't built while the logo shows (building it makes a box stutter, and
 * it starts the live preview): it is built under the finished logo, which then fades.
 */
fun ComponentActivity.setContentAfterLogo(opening: Opening, content: @Composable () -> Unit) = setContent {
    Box(Modifier.fillMaxSize()) {
        if (!opening.playing) content()
        if (opening.phase != Opening.Phase.GONE) OpeningLogo(opening)
    }
}

/** Where the logo is [ms] into the opening: how opaque, and how big (1 = its resting size). */
internal data class OpeningFrame(val alpha: Float, val scale: Float)

internal const val OPENING_MS = 1_600
private val out = CubicBezierEasing(.2f, .75f, .2f, 1f)

internal fun openingFrame(ms: Float): OpeningFrame {
    val t = (ms / 900f).coerceIn(0f, 1f)
    val e = out.transform(t)
    return OpeningFrame(alpha = minOf(1f, t * 2f), scale = .8f + .2f * e)
}

@Composable
private fun OpeningLogo(opening: Opening) {
    val context = LocalContext.current
    var logo by remember { mutableStateOf<ImageBitmap?>(null) }
    val ms = remember { Animatable(0f) }
    val fade = remember { Animatable(1f) }
    LaunchedEffect(Unit) {
        logo = withContext(Dispatchers.IO) {
            BitmapFactory.decodeResource(context.resources, R.drawable.opening_logo, BitmapFactory.Options().apply { inScaled = false })?.asImageBitmap()
        }
        // Never keep anyone out of the app over a picture.
        if (logo != null) ms.animateTo(OPENING_MS.toFloat(), tween(OPENING_MS, easing = LinearEasing))
        opening.end()
    }
    LaunchedEffect(opening.phase) {
        if (opening.phase != Opening.Phase.COVERING) return@LaunchedEffect
        ms.snapTo(OPENING_MS.toFloat())
        withFrameNanos { }; withFrameNanos { } // the screens' first, slow frames
        fade.animateTo(0f, tween(250))
        opening.phase = Opening.Phase.GONE
    }
    Canvas(Modifier.fillMaxSize().graphicsLayer { alpha = fade.value }) {
        drawRect(Brush.linearGradient(0f to OPENING_TOP, 1f to OPENING_BOTTOM, end = Offset(size.width, size.height)))
        logo?.let { drawOpening(it, openingFrame(ms.value)) }
    }
}

internal val OPENING_TOP = Color(0xFF1B0B3A)
internal val OPENING_BOTTOM = Color(0xFF3A1470)

/** The logo's resting size in pixels: 18% of the width, never above the picture's own size (a blurry upscale looks worse than a small logo). */
internal fun openingSize(size: Size, picture: Int) = minOf(size.width * .18f, size.height * .3f, picture.toFloat())

internal fun DrawScope.drawOpening(logo: ImageBitmap, f: OpeningFrame) {
    val side = openingSize(size, logo.width)
    val shown = side * f.scale
    val dst = IntSize(shown.roundToInt(), shown.roundToInt())
    withTransform({ translate((size.width - shown) / 2, (size.height - shown) / 2) }) {
        drawImage(logo, dstOffset = IntOffset.Zero, dstSize = dst, alpha = f.alpha, filterQuality = FilterQuality.High)
    }
}
