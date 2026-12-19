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
import org.junit.Assert.assertEquals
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

    private val logo by lazy {
        BitmapFactory.decodeResource(rule.activity.resources, R.drawable.opening_logo, BitmapFactory.Options().apply { inScaled = false }).asImageBitmap()
    }

    private fun frame(ms: Float): android.graphics.Bitmap {
        val image = ImageBitmap(960, 540)
        CanvasDrawScope().draw(Density(1f), LayoutDirection.Ltr, Canvas(image), Size(960f, 540f)) {
            drawRect(Color(0xFF1A39A6))
            drawOpening(logo, openingFrame(ms))
        }
        return image.asAndroidBitmap()
    }

    @Test fun endsOnTheLogoAtRest() {
        val f = openingFrame(OPENING_MS.toFloat())
        assertEquals(OpeningFrame(1f, 1f), f)
        assertEquals(f, openingFrame(9_999f))
        assertEquals(0f, openingFrame(0f).alpha, 0f)
    }

    @Test fun nothingShowsAtTheStart() {
        val b = frame(0f)
        for (x in 0 until 960 step 3) for (y in 0 until 540 step 3) assertEquals("$x,$y", 0xFF1A39A6.toInt(), b.getPixel(x, y))
    }

    @Test fun theLogoShowsAtTheCentreWhenDone() {
        val b = frame(OPENING_MS.toFloat())
        assertTrue(b.getPixel(480, 270) != 0xFF1A39A6.toInt() || b.getPixel(470, 260) != 0xFF1A39A6.toInt())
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
