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

/** The film or episode left playing after Back, for the screens that show it. */
class KeptPicture(val player: PlayerManager, val kind: Kind, val onFull: () -> Unit, val onStop: () -> Unit)

/** Null while nothing is kept playing. */
val LocalKeptPicture = compositionLocalOf<KeptPicture?> { null }

/** The kept picture itself, as the guide shows a live channel: top right of Movies, Series and a title's page. */
@Composable
fun KeptVodPreview(kept: KeptPicture, modifier: Modifier, /** On Full screen, so a screen can send the remote there. */ focus: FocusRequester? = null) {
    val page = LocalTheme.current.colors.vodBg
    Box(modifier) {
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
        Box(Modifier.fillMaxSize().background(Brush.horizontalGradient(0f to page, .45f to page.copy(alpha = 0f))))
        Box(Modifier.fillMaxSize().background(Brush.verticalGradient(.6f to page.copy(alpha = 0f), 1f to page)))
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
