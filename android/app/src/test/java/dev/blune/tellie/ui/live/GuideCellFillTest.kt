package dev.blune.tellie.ui.live

import androidx.compose.ui.graphics.Color
import dev.blune.tellie.data.settings.ThemeId
import dev.blune.tellie.ui.theme.colorsOf
import org.junit.Assert.assertEquals
import org.junit.Test

/** Programme cells are filled as Windows Tellie's guide fills them. */
class GuideCellFillTest {
    @Test fun aColourThemesCellsLetTheBackgroundThrough() {
        val blue = colorsOf(ThemeId.BLUE)
        assertEquals(Color(0xFF3F63CF).copy(alpha = .35f), guideCellFill(blue, past = false))
        assertEquals(Color(0xFF3F63CF).copy(alpha = .35f * .55f), guideCellFill(blue, past = true))
    }

    @Test fun blackAndWhiteDrawThemSolid() {
        for (id in listOf(ThemeId.BLACK, ThemeId.WHITE)) {
            val t = colorsOf(id)
            assertEquals(t.cell.copy(alpha = 1f), guideCellFill(t, past = false))
        }
    }
}
