package dev.blune.tellie.ui

import dev.blune.tellie.data.settings.AppSettings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Appearance › Top menu's switches, with Movies & Series › Show Movies & Series Tabs off. */
class MenuSwitchTest {
    private val off = AppSettings(vodTabs = false)

    @Test
    fun `movies and series read as off while their tabs are off`() {
        assertFalse(tabSwitchOn(off, Tab.MOVIES))
        assertFalse(tabSwitchOn(off, Tab.SERIES))
        assertTrue(tabSwitchOn(off, Tab.SEARCH))
    }

    @Test
    fun `turning movies on shows movies alone`() {
        val s = withTabShown(off, Tab.MOVIES, true)
        assertTrue(s.vodTabs)
        assertTrue(tabSwitchOn(s, Tab.MOVIES))
        assertFalse(tabSwitchOn(s, Tab.SERIES))
    }

    @Test
    fun `turning a tab off and on again leaves the others`() {
        val hidden = withTabShown(AppSettings(), Tab.SERIES, false)
        assertEquals(setOf(Tab.SERIES.name), hidden.hiddenTabs)
        assertTrue(tabSwitchOn(hidden, Tab.MOVIES))
        assertEquals(emptySet<String>(), withTabShown(hidden, Tab.SERIES, true).hiddenTabs)
    }
}
