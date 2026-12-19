package dev.blune.tellie.ui.theme

import androidx.compose.foundation.background
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.unit.dp

/** Kept for the screens that still ask for a backdrop: Tellie has none, so this is always null. */
class GlassBackdrop(val sharp: androidx.compose.ui.graphics.ImageBitmap)
val LocalGlassBackdrop = staticCompositionLocalOf<GlassBackdrop?> { null }

/** The theme's page background. */
fun Modifier.themeBackground(fallback: Color): Modifier = background(fallback)

/** A dark tinted panel over video ([smoked]); otherwise nothing. */
fun Modifier.glass(shape: Shape = RoundedCornerShape(16.dp), smoked: Boolean = false, blur: Boolean = true): Modifier =
    if (smoked) background(Color(0x99000000), shape) else this
