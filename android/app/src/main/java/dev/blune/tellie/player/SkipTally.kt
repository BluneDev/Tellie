package dev.blune.tellie.player

import kotlin.math.abs
import kotlin.math.sign

/** What quick presses of back or forward come to, in seconds: 10, 20, 30. A press the other way, or a later one, starts again. */
class SkipTally(private val now: () -> Long, private val windowMs: Long = SKIP_SHOWN_MS) {
    private var last = 0L
    private var total = 0

    fun add(seconds: Int): Int {
        val at = now()
        total = if (at - last <= windowMs && total.sign == seconds.sign) total + seconds else seconds
        last = at
        return total
    }
}

/** How long the running total stays on screen, and so how quickly presses must follow to add up. */
const val SKIP_SHOWN_MS = 2_500L

/** The seconds a jump of [deltaMs] stands for, if it was a skip of [stepMs] rather than any other seek. */
fun skipSeconds(deltaMs: Long, stepMs: Long): Int? =
    if (abs(abs(deltaMs) - stepMs) <= 1_000) (deltaMs.sign * stepMs / 1_000).toInt() else null

/** How long the first sound takes to come up after the opening animation. */
const val FADE_IN_MS = 600L

fun fadeLevel(elapsedMs: Long): Float = (elapsedMs / FADE_IN_MS.toFloat()).coerceIn(0f, 1f)
