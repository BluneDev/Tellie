package dev.blune.tellie.ui

import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathMeasure
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import dev.blune.tellie.data.settings.OpeningStyle
import dev.blune.tellie.ui.theme.ThemeLogo
import kotlin.math.PI
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.math.sqrt

// The opening animations (Appearance › Opening animation). Each is a picture of one moment, [ms] after the start: all begin on an
// empty screen and end, by OPENING_MS, on the same still icon in the middle.


private fun part(ms: Float, from: Float, to: Float) = ((ms - from) / (to - from)).coerceIn(0f, 1f)
private val outCurve = CubicBezierEasing(.2f, .75f, .2f, 1f)
private val inOutCurve = CubicBezierEasing(.45f, 0f, .25f, 1f)
private fun out(t: Float) = if (t <= 0f) 0f else if (t >= 1f) 1f else outCurve.transform(t)
private fun inOut(t: Float) = if (t <= 0f) 0f else if (t >= 1f) 1f else inOutCurve.transform(t)
/** Overshoots, then settles. */
private fun back(t: Float) = if (t <= 0f) 0f else if (t >= 1f) 1f else 1f + 2.7f * (t - 1f).pow(3) + 1.7f * (t - 1f).pow(2)

/** Where things rest: the icon [side] pixels high, alone in the middle. [theme] gives the colours of the light. */
private class Scene(val logo: ImageBitmap, val screen: Size, val theme: ThemeLogo) {
    val side = openingSize(screen, logo.width)
    val left = (screen.width - side) / 2
    val top = (screen.height - side) / 2
    val centre = Offset(left + side / 2, top + side / 2)
    val dot = Offset(left + side * 364f / 512f, top + side * 136f / 512f)
}

internal fun DrawScope.drawOpening(style: OpeningStyle, logo: ImageBitmap, ms: Float, theme: ThemeLogo) {
    val s = Scene(logo, size, theme)
    when (style) {
        OpeningStyle.SWITCH_ON -> switchOn(s, ms)
        OpeningStyle.BROADCAST -> broadcast(s, ms)
        OpeningStyle.COMET -> comet(s, ms)
        OpeningStyle.NEON -> neon(s, ms)
        OpeningStyle.SPARK -> traced(s, ms)
        OpeningStyle.MOSAIC -> mosaic(s, ms)
    }
}

private fun DrawScope.icon(s: Scene, scale: Float = 1f, alpha: Float = 1f, pivot: Offset = s.centre) {
    if (alpha <= 0f || scale <= 0f) return
    withTransform({ scale(scale, scale, pivot); translate(s.left, s.top) }) {
        drawImage(s.logo, dstOffset = IntOffset.Zero, dstSize = IntSize(s.side.roundToInt(), s.side.roundToInt()), alpha = alpha.coerceAtMost(1f), filterQuality = FilterQuality.High)
    }
}

/** The soft light behind the icon. */
private fun DrawScope.glow(s: Scene, at: Offset, r: Float, strength: Float) {
    if (strength <= 0f) return
    drawCircle(Brush.radialGradient(listOf(s.theme.light.copy(alpha = .5f * strength), s.theme.deep.copy(alpha = .22f * strength), Color.Transparent), center = at, radius = r), r, at)
}

/** A point of light with a thin cross flare. */
private fun DrawScope.spark(s: Scene, at: Offset, side: Float, strength: Float) {
    if (strength <= 0f || side <= 0f) return
    val r = side * .2f
    drawCircle(Brush.radialGradient(listOf(Color.White.copy(alpha = .9f * strength), s.theme.light.copy(alpha = .35f * strength), Color.Transparent), center = at, radius = r), r, at)
    val long = side * .65f
    val short = side * .28f
    val thick = side * .006f + 1f
    drawRect(Brush.horizontalGradient(listOf(Color.Transparent, Color.White.copy(alpha = strength), Color.Transparent), startX = at.x - long, endX = at.x + long),
        Offset(at.x - long, at.y - thick / 2), Size(long * 2, thick))
    drawRect(Brush.verticalGradient(listOf(Color.Transparent, Color.White.copy(alpha = strength), Color.Transparent), startY = at.y - short, endY = at.y + short),
        Offset(at.x - thick / 2, at.y - short), Size(thick, short * 2))
}

/** The icon's rounded-square edge: it starts and ends at the top right. */
private fun squircle(left: Float, top: Float, side: Float) = Path().apply {
    val u = side / 512f
    fun x(v: Float) = left + v * u
    fun y(v: Float) = top + v * u
    moveTo(x(322f), y(8f))
    cubicTo(x(462f), y(8f), x(504f), y(50f), x(504f), y(190f))
    lineTo(x(504f), y(322f))
    cubicTo(x(504f), y(462f), x(462f), y(504f), x(322f), y(504f))
    lineTo(x(190f), y(504f))
    cubicTo(x(50f), y(504f), x(8f), y(462f), x(8f), y(322f))
    lineTo(x(8f), y(190f))
    cubicTo(x(8f), y(50f), x(50f), y(8f), x(190f), y(8f))
    close()
}

/** The first [t] of [path], drawn with round ends. */
private fun DrawScope.stretch(path: Path, from: Float, t: Float, color: Color, width: Float) {
    if (t <= 0f) return
    val measure = PathMeasure().apply { setPath(path, false) }
    val part = Path()
    measure.getSegment(measure.length * from, measure.length * t, part, true)
    drawPath(part, color, style = Stroke(width, cap = StrokeCap.Round))
}

/** The icon's "t": its stem and hook drawn as far as [stem], its crossbar as far as [bar]. */
private fun DrawScope.letter(s: Scene, stem: Float, bar: Float, color: Color, width: Float) {
    val u = s.side / 512f
    fun x(v: Float) = s.left + v * u
    fun y(v: Float) = s.top + v * u
    stretch(Path().apply { moveTo(x(216f), y(116f)); lineTo(x(216f), y(316f)); cubicTo(x(216f), y(360f), x(252f), y(396f), x(296f), y(396f)); lineTo(x(320f), y(396f)) }, 0f, stem, color, width)
    stretch(Path().apply { moveTo(x(148f), y(204f)); lineTo(x(320f), y(204f)) }, 0f, bar, color, width)
}

/** An old TV switching on: a line of light opens into the icon. */
private fun DrawScope.switchOn(s: Scene, ms: Float) {
    val line = out(part(ms, 40f, 330f))
    val open = inOut(part(ms, 330f, 640f))
    val c = s.centre
    glow(s, c, s.side * 1.5f, open * (1f - .65f * part(ms, 700f, 1300f)))
    if (line > 0f && open <= 0f) {
        val w = s.side * 2.4f * line
        drawRect(Brush.horizontalGradient(listOf(Color.Transparent, Color.White, Color.White, Color.Transparent), startX = c.x - w / 2, endX = c.x + w / 2), Offset(c.x - w / 2, c.y - 2f), Size(w, 4f))
        spark(s, c, s.side * line, .8f)
    }
    if (open <= 0f) return
    val h = 4f + (s.side - 4f) * open
    withTransform({ scale(1f + (1f - open) * .5f, 1f, c) }) {
        clipRect(left = c.x - s.side, top = c.y - h / 2, right = c.x + s.side, bottom = c.y + h / 2) {
            icon(s, 1f + .07f * sin(PI.toFloat() * part(ms, 620f, 900f)))
            val flash = 1f - part(ms, 480f, 820f)
            if (flash > 0f) drawPath(squircle(s.left, s.top, s.side), Color.White.copy(alpha = flash))
        }
    }
}

/** The dot sends out signal rings, the "t" draws itself and the tile forms round it. */
private fun DrawScope.broadcast(s: Scene, ms: Float) {
    for (i in 0..2) {
        val t = part(ms, 180f + i * 190f, 850f + i * 190f)
        if (t > 0f && t < 1f) drawCircle(lerp(s.theme.light, s.theme.deep, i / 2f).copy(alpha = .8f * (1f - t)), s.side * (.1f + 1.7f * out(t)), s.dot, style = Stroke(s.side * .022f * (1f - t) + 1f))
    }
    val tile = part(ms, 760f, 1080f)
    glow(s, s.centre, s.side * 1.5f, tile * (1f - .65f * part(ms, 1100f, 1600f)))
    icon(s, .6f + .4f * back(tile), out(tile))
    if (tile < 1f) {
        val ink = lerp(Color.White, s.theme.ink, tile) // white until there is a tile under it
        letter(s, inOut(part(ms, 260f, 720f)), inOut(part(ms, 560f, 820f)), ink, s.side * 60f / 512f)
        val pop = back(part(ms, 40f, 300f))
        if (pop > 0f) drawCircle(ink, s.side * 36f / 512f * pop, s.dot)
    }
}

/** A comet lands as the dot and the icon springs out of it. */
private fun DrawScope.comet(s: Scene, ms: Float) {
    glow(s, s.centre, s.side * 1.5f, part(ms, 560f, 700f) * (1f - .65f * part(ms, 800f, 1400f)))
    icon(s, back(part(ms, 560f, 920f)), pivot = s.dot)
    val fly = inOut(part(ms, 40f, 560f))
    if (ms < 620f && fly > 0f) {
        // A curve from off the bottom left to where the dot will be.
        val from = Offset(-s.side, s.screen.height * .86f)
        val over = Offset(s.screen.width * .34f, -s.side * .2f)
        fun at(t: Float) = from * ((1f - t) * (1f - t)) + over * (2 * (1f - t) * t) + s.dot * (t * t)
        for (i in 0 until 26) {
            val t = fly - i * .012f
            if (t > 0f) drawCircle(lerp(Color.White, s.theme.light, i / 25f).copy(alpha = .8f * (1f - i / 26f)), s.side * .05f * (1f - i / 30f), at(t))
        }
        spark(s, at(fly), s.side, 1f)
    }
    val hit = part(ms, 560f, 900f)
    if (hit > 0f && hit < 1f) {
        spark(s, s.dot, s.side * (1f + 1.4f * out(hit)), 1f - hit)
        drawCircle(Color.White.copy(alpha = .7f * (1f - hit)), s.side * (.1f + 1.2f * out(hit)), s.dot, style = Stroke(2f))
    }
}

/** A band of light crossing the icon, and only the icon. */
private fun DrawScope.sheen(s: Scene, t: Float) {
    if (t <= 0f || t >= 1f) return
    val x = s.left - s.side + s.side * 3 * t
    clipPath(squircle(s.left, s.top, s.side)) {
        drawRect(Brush.linearGradient(listOf(Color.Transparent, Color.White.copy(alpha = .85f), Color.Transparent),
            start = Offset(x - s.side * .4f, s.top), end = Offset(x + s.side * .4f, s.top + s.side * .35f)), Offset(s.left, s.top), Size(s.side, s.side))
    }
}

/** The "t" is written in neon, colour floods in from the dot and a shine crosses the icon. */
private fun DrawScope.neon(s: Scene, ms: Float) {
    val flood = inOut(part(ms, 760f, 1120f))
    val w = s.side * 60f / 512f
    glow(s, s.centre, s.side * 1.5f, flood * (1f - .65f * part(ms, 1150f, 1600f)))
    if (flood > 0f) clipPath(Path().apply { addOval(Rect(s.dot, s.side * 1.45f * flood)) }) { icon(s) }
    if (flood < 1f) {
        val stem = inOut(part(ms, 60f, 560f))
        val bar = inOut(part(ms, 450f, 720f))
        val fade = 1f - flood
        letter(s, stem, bar, s.theme.light.copy(alpha = .16f * fade), w * 1.9f)
        letter(s, stem, bar, s.theme.light.copy(alpha = .45f * fade), w * 1.25f)
        letter(s, stem, bar, lerp(s.theme.light, s.theme.ink, flood), w * .34f + w * .66f * flood)
        val pop = back(part(ms, 660f, 860f))
        if (pop > 0f) {
            drawCircle(s.theme.light.copy(alpha = .35f * fade), s.side * 60f / 512f * pop, s.dot)
            drawCircle(lerp(Color.White, s.theme.ink, flood), s.side * 36f / 512f * pop, s.dot)
        }
    }
    sheen(s, part(ms, 1250f, 1750f))
}

/** A spark draws the icon's outline and the icon lights up in it. */
private fun DrawScope.traced(s: Scene, ms: Float) {
    val trace = inOut(part(ms, 50f, 750f))
    val lit = if (ms <= 50f) 0f else 1f - part(ms, 850f, 1150f)
    val fill = out(part(ms, 700f, 950f))
    val glowing = if (ms < 950f) part(ms, 700f, 950f) else 1f - .65f * part(ms, 950f, 1500f)
    glow(s, s.centre, s.side * 1.5f, glowing)
    val outline = squircle(s.left, s.top, s.side)
    if (trace > 0f && fill < 1f) {
        // A faint line all the way round so far, brighter just behind the spark; both give way to the icon itself.
        val rest = 1f - fill
        val width = s.side * .012f + 1f
        stretch(outline, 0f, trace, Color.White.copy(alpha = .3f * rest), width)
        stretch(outline, (trace - .3f).coerceAtLeast(0f), trace, s.theme.light.copy(alpha = .7f * rest), width * 1.6f)
        stretch(outline, (trace - .1f).coerceAtLeast(0f), trace, Color.White.copy(alpha = rest), width * 1.4f)
    }
    icon(s, alpha = fill)
    if (trace > 0f && lit > 0f) {
        val tip = PathMeasure().apply { setPath(outline, false) }.let { it.getPosition(it.length * trace) }
        spark(s, tip, s.side * (1f + glowing * lit), lit) // it bursts as the icon lights up
    }
}

/** The icon flies in as sixteen tiles, which turn into place and join. */
private fun DrawScope.mosaic(s: Scene, ms: Float) {
    val joined = 1180f
    glow(s, s.centre, s.side * 1.5f, part(ms, 900f, 1200f) * (1f - .65f * part(ms, 1250f, 1750f)))
    if (ms < joined) {
        val size = s.side / 4
        val piece = s.logo.width / 4
        for (row in 0 until 4) for (column in 0 until 4) {
            // A sweep from the top left corner to the bottom right.
            val start = 40f + (row + column) * 90f
            val p = part(ms, start, start + 600f)
            if (p <= 0f) continue
            val away = 1f - out(p)
            val x = column - 1.5f
            val y = row - 1.5f
            val length = sqrt(x * x + y * y)
            val far = s.side * (1.1f + .3f * ((row * 7 + column * 3) % 4)) * away
            val at = Offset(s.left + column * size + x / length * far, s.top + row * size + y / length * far)
            val middle = at + Offset(size / 2, size / 2)
            val turn = (if ((row + column * 2) % 2 == 0) 1 else -1) * (70 + 25 * ((row * 5 + column) % 3)) * away
            withTransform({ rotate(turn, middle); scale(1f - .6f * away, 1f - .6f * away, middle); translate(at.x, at.y) }) {
                drawImage(s.logo, srcOffset = IntOffset(column * piece, row * piece), srcSize = IntSize(piece, piece),
                    dstSize = IntSize(size.roundToInt(), size.roundToInt()), alpha = (p * 3).coerceAtMost(1f), filterQuality = FilterQuality.High)
            }
        }
    } else {
        icon(s, 1f + .06f * sin(PI.toFloat() * part(ms, joined, 1400f)))
        val flash = .75f * (1f - part(ms, joined, 1450f))
        if (flash > 0f) drawPath(squircle(s.left, s.top, s.side), Color.White.copy(alpha = flash))
    }
    sheen(s, part(ms, 1350f, 1830f))
}
