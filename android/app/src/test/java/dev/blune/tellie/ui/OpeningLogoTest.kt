package dev.blune.tellie.ui

import android.graphics.BitmapFactory
import androidx.activity.ComponentActivity
import androidx.compose.foundation.text.BasicText
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Canvas
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.CanvasDrawScope
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.LayoutDirection
import dev.blune.tellie.R
import dev.blune.tellie.data.settings.OpeningStyle
import dev.blune.tellie.data.settings.ThemeId
import dev.blune.tellie.ui.theme.themeLogo
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@Config(qualifiers = "w960dp-h540dp-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class OpeningLogoTest {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()

    private val background = 0xFF1A39A6.toInt()
    private val logo by lazy {
        BitmapFactory.decodeResource(rule.activity.resources, R.drawable.opening_logo_purple, BitmapFactory.Options().apply { inScaled = false }).asImageBitmap()
    }
    private val size = Size(960f, 540f)

    private fun frame(style: OpeningStyle, ms: Float): android.graphics.Bitmap {
        val image = ImageBitmap(960, 540)
        CanvasDrawScope().draw(Density(1f), LayoutDirection.Ltr, Canvas(image), size) {
            drawRect(Color(0xFF1A39A6))
            drawOpening(style, logo, ms, themeLogo(ThemeId.PURPLE))
        }
        return image.asAndroidBitmap()
    }

    @Test fun noLongerThanACoupleOfSeconds() = assertTrue(OPENING_MS <= 2_000)

    @Test fun nothingShowsAtTheStart() {
        for (style in OpeningStyle.entries) {
            val b = frame(style, 0f)
            for (x in 0 until 960 step 3) for (y in 0 until 540 step 3) assertEquals("$style $x,$y", background, b.getPixel(x, y))
        }
    }

    @Test fun everyStyleEndsStillOnTheLogoAlone() {
        val side = openingSize(size, logo.width)
        for (style in OpeningStyle.entries) {
            val b = frame(style, OPENING_MS.toFloat())
            assertTrue("$style is at rest", b.sameAs(frame(style, 9_999f)))
            val white = (0 until 960).filter { x -> (200 until 340 step 2).any { y -> b.getPixel(x, y) == 0xFFFFFFFF.toInt() } }
            val centre = (white.first() + white.last()) / 2
            assertTrue("$style centred: $centre", centre in 440..520)
            assertTrue("$style shows the logo and nothing beside it", white.last() - white.first() < side)
        }
    }

    @Test fun eachStyleLooksDifferentOnTheWay() {
        val frames = OpeningStyle.entries.map { frame(it, 500f) }
        for (i in frames.indices) for (j in i + 1 until frames.size) assertFalse("${OpeningStyle.entries[i]} and ${OpeningStyle.entries[j]}", frames[i].sameAs(frames[j]))
    }

    @Test fun switchOnStartsWithALineOfLight() {
        val b = frame(OpeningStyle.SWITCH_ON, 330f)
        assertTrue("on the middle line", b.getPixel(480, 270) != background)
        assertEquals("not above it", background, b.getPixel(440, 225))
    }

    @Test fun theScreensWaitForTheLogoAndASkipBringsThem() {
        val opening = Opening(play = true)
        rule.mainClock.autoAdvance = false
        rule.activity.setContentAfterLogo(opening) { BasicText("guide") }
        rule.mainClock.advanceTimeBy(500)
        rule.waitForIdle()
        rule.onNodeWithText("guide").assertDoesNotExist()
        rule.runOnUiThread { opening.end(); androidx.compose.runtime.snapshots.Snapshot.sendApplyNotifications() }
        repeat(60) { rule.mainClock.advanceTimeByFrame(); rule.waitForIdle() }
        rule.onNodeWithText("guide").assertExists()
        assertEquals(Opening.Phase.GONE, opening.phase)
    }

    /** Not upscaled (blurry): drawn at most at the picture's own size. */
    @Test fun drawnNoBiggerThanThePicture() {
        assertTrue(openingSize(Size(1920f, 1080f), logo.width) <= logo.width)
        assertTrue(openingSize(Size(1920f, 1080f), logo.width) < 1920 * .35f)
    }

    @Test fun noLogoWhenNotCold() {
        rule.activity.setContentAfterLogo(Opening(play = false)) { BasicText("guide") }
        rule.onNodeWithText("guide").assertExists()
    }
}
