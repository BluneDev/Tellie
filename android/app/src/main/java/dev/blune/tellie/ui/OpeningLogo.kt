package dev.blune.tellie.ui

import android.content.Context
import android.graphics.BitmapFactory
import android.media.AudioAttributes
import android.media.AudioManager
import android.media.MediaPlayer
import androidx.compose.runtime.DisposableEffect
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.animation.core.Animatable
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
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import dev.blune.tellie.R
import dev.blune.tellie.data.settings.OpeningSound
import dev.blune.tellie.data.settings.OpeningStyle
import dev.blune.tellie.data.settings.ThemeId
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.themeLogo

/** The animation shown when the app opens from cold. A key or a tap skips it. [style] is read from settings before it starts. */
class Opening(play: Boolean, val style: suspend () -> OpeningStyle = { OpeningStyle.SWITCH_ON }, val sound: suspend () -> OpeningSound? = { null },
              val theme: suspend () -> ThemeId = { ThemeId.PURPLE }) {
    /** Held back until it is known that there is to be an animation at all, so that no sound starts and is cut off. */
    var waiting by mutableStateOf(false)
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
 * As setContent, after the opening animation. [content] isn't built while it plays (building it makes a box stutter, and
 * it starts the live preview): it is built under the finished picture, which then fades.
 */
fun ComponentActivity.setContentAfterLogo(opening: Opening, onShown: () -> Unit = {}, content: @Composable () -> Unit) = setContent {
    Box(Modifier.fillMaxSize()) {
        // Only after an animation that was actually shown: COVERING is the finished picture fading away.
        if (opening.phase == Opening.Phase.COVERING) androidx.compose.runtime.LaunchedEffect(Unit) { onShown() }
        if (!opening.playing) content()
        if (opening.phase != Opening.Phase.GONE) OpeningLogo(opening)
    }
}

internal const val OPENING_MS = 1_900

internal val OPENING_TOP = Color(0xFF150C29)
internal val OPENING_BOTTOM = Color(0xFF08060F)

/** The icon's resting size in pixels: 18% of the width, never above the picture's own size (a blurry upscale looks worse than a small logo). */
internal fun openingSize(size: Size, picture: Int) = minOf(size.width * .18f, size.height * .3f, picture.toFloat())

@Composable
private fun OpeningLogo(opening: Opening) {
    var style by remember { mutableStateOf<OpeningStyle?>(null) }
    var theme by remember { mutableStateOf<ThemeId?>(null) }
    val logo = rememberOpeningLogo(theme)
    val ms = remember { Animatable(0f) }
    val fade = remember { Animatable(1f) }
    LaunchedEffect(Unit) {
        theme = runCatching { opening.theme() }.getOrDefault(ThemeId.PURPLE)
        style = runCatching { opening.style() }.getOrDefault(OpeningStyle.SWITCH_ON)
    }
    val context = LocalContext.current
    var chime by remember { mutableStateOf<MediaPlayer?>(null) }
    DisposableEffect(Unit) { onDispose { chime?.release(); chime = null } }
    LaunchedEffect(logo.value, style, opening.waiting) {
        val loaded = logo.value ?: return@LaunchedEffect
        if (style == null || opening.waiting || !opening.playing) return@LaunchedEffect
        // Never keep anyone out of the app over a picture that didn't load.
        if (loaded.picture != null) {
            chime = chime(context, runCatching { opening.sound() }.getOrNull())
            ms.animateTo(OPENING_MS.toFloat(), tween(OPENING_MS, easing = LinearEasing))
        }
        opening.end()
    }
    LaunchedEffect(opening.phase) {
        if (opening.phase != Opening.Phase.COVERING) return@LaunchedEffect
        if (ms.value < OPENING_MS) runCatching { chime?.pause() } // cut short, so the chime goes too
        ms.snapTo(OPENING_MS.toFloat())
        withFrameNanos { }; withFrameNanos { } // the screens' first, slow frames
        fade.animateTo(0f, tween(250))
        opening.phase = Opening.Phase.GONE
    }
    OpeningPicture(style, logo.value?.picture, theme ?: ThemeId.PURPLE, { ms.value }, Modifier.fillMaxSize().graphicsLayer { alpha = fade.value })
}

/** Starts the opening's sound; null if there is to be none, it can't be played, or a phone is set to silent or vibrate. */
private suspend fun chime(context: Context, sound: OpeningSound?): MediaPlayer? = withContext(Dispatchers.IO) {
    runCatching {
        val raw = sound?.raw
        val audio = context.getSystemService(Context.AUDIO_SERVICE) as AudioManager
        if (raw == null || audio.ringerMode != AudioManager.RINGER_MODE_NORMAL) null
        else MediaPlayer.create(context, raw,
            AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build(),
            audio.generateAudioSessionId())?.apply { start() }
    }.getOrNull()
}

/** The icon's picture once it has been read; [picture] null if it couldn't be. */
private class Loaded(val picture: ImageBitmap?)

@Composable
private fun rememberOpeningLogo(theme: ThemeId?): androidx.compose.runtime.State<Loaded?> {
    val context = LocalContext.current
    return androidx.compose.runtime.produceState<Loaded?>(null, theme) {
        if (theme == null) return@produceState
        value = Loaded(withContext(Dispatchers.IO) {
            BitmapFactory.decodeResource(context.resources, themeLogo(theme).large, BitmapFactory.Options().apply { inScaled = false })?.asImageBitmap()
        })
    }
}

@Composable
private fun OpeningPicture(style: OpeningStyle?, logo: ImageBitmap?, theme: ThemeId, ms: () -> Float, modifier: Modifier) {
    Canvas(modifier) {
        drawRect(Brush.linearGradient(0f to OPENING_TOP, 1f to OPENING_BOTTOM, end = Offset(size.width, size.height)))
        if (style != null && logo != null) {
            drawOpening(style, logo, ms(), themeLogo(theme))
        }
    }
}

/** Settings: the picked animation played once over the screen, so it can be seen without closing the app. Back ends it early. */
@Composable
fun OpeningPreview(style: OpeningStyle, sound: OpeningSound?, onDone: () -> Unit) {
    val theme = LocalTheme.current.logo
    val logo = rememberOpeningLogo(theme)
    val ms = remember(style) { Animatable(0f) }
    val context = LocalContext.current
    var chime by remember(style) { mutableStateOf<MediaPlayer?>(null) }
    DisposableEffect(style) { onDispose { chime?.release(); chime = null } }
    LaunchedEffect(logo.value, style) {
        val loaded = logo.value ?: return@LaunchedEffect
        if (loaded.picture != null) {
            chime = chime(context, sound)
            ms.animateTo(OPENING_MS.toFloat(), tween(OPENING_MS, easing = LinearEasing))
            kotlinx.coroutines.delay(500)
        }
        onDone()
    }
    androidx.compose.ui.window.Dialog(onDismissRequest = onDone, properties = androidx.compose.ui.window.DialogProperties(usePlatformDefaultWidth = false)) {
        OpeningPicture(style, logo.value?.picture, theme, { ms.value }, Modifier.fillMaxSize())
    }
}
