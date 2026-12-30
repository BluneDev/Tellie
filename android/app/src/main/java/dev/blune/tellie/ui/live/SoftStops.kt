package dev.blune.tellie.ui.live

import androidx.compose.ui.graphics.Color

/**
 * The stops of a fade that starts and finishes gently (as Tellie.Core's SoftRamp): a straight two-stop gradient stops
 * dead, and the eye draws a line there. Black at [alphaFrom] at [from], reaching [alphaTo] at [to]; used as a mask.
 */
fun softStops(from: Float, to: Float, alphaFrom: Float, alphaTo: Float): Array<Pair<Float, Color>> = Array(33) { i ->
    val t = i / 32f
    val eased = t * t * (3f - 2f * t)
    (from + (to - from) * t) to Color.Black.copy(alpha = alphaFrom + (alphaTo - alphaFrom) * eased)
}
