package dev.blune.tellie.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class SkipAndFadeTest {
    private var now = 1_000L
    private val tally = SkipTally({ now })

    @Test fun quickPressesAddUp_andALaterOneStartsAgain() {
        assertEquals(10, tally.add(10))
        now += 300
        assertEquals(20, tally.add(10))
        now += 3_000
        assertEquals(10, tally.add(10))
    }

    @Test fun turningRoundStartsAgain() {
        tally.add(10)
        assertEquals(-10, tally.add(-10))
        assertEquals(-20, tally.add(-10))
    }

    @Test fun onlyAJumpOfTheSkipStepCounts() {
        assertEquals(10, skipSeconds(10_000, 10_000))
        assertEquals(-30, skipSeconds(-29_600, 30_000))
        assertNull(skipSeconds(95_000, 10_000)) // dragging the time bar, or skipping the intro
        assertNull(skipSeconds(2_000, 10_000)) // stopped short at the start
    }

    @Test fun theSoundComesUpFromNothing() {
        assertEquals(0f, fadeLevel(0), 0.001f)
        assertEquals(0.5f, fadeLevel(300), 0.001f)
        assertEquals(1f, fadeLevel(600), 0.001f)
        assertEquals(1f, fadeLevel(9_000), 0.001f)
    }
}
