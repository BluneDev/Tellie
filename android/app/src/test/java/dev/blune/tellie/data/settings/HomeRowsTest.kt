package dev.blune.tellie.data.settings

import org.junit.Assert.assertEquals
import org.junit.Test

class HomeRowsTest {
    @Test fun savedOrderIsKeptAndNewRowsGoLast() =
        assertEquals(listOf("recent", "continue", "sport", "favourites", "soon", "tonight"), homeRowOrder("recent,gone,continue"))

    @Test fun aRowMovesToItsPlace() = assertEquals("recent,continue,sport,favourites,soon,tonight", moveHomeRow("", "recent", 1))
}
