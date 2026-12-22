package dev.blune.tellie.ui.live

import dev.blune.tellie.data.settings.ChannelNameWidth
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class GuideWideTest {
    @Test fun eachNameWidthScalesTheColumnAndKeepsTheGridWidth() {
        for (g in listOf(GLASS_GRID, XCUBE_GRID, PLUS_GRID, RETRO_GRID)) for (width in ChannelNameWidth.entries) {
            val w = g.channelWidth(width.scale)
            assertEquals(g.channelCol.value * width.scale, w.channelCol.value, .01f)
            assertEquals(g.channelCol.value + g.dpPerMin.value * g.windowMin, w.channelCol.value + w.dpPerMin.value * w.windowMin, .01f)
            assertTrue(w.dpPerMin.value > 0)
        }
    }
}
