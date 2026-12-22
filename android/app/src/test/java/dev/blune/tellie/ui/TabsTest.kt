package dev.blune.tellie.ui

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

class TabsTest {
    @Test fun recordingsHiddenWhenOff() = assertFalse(Tab.RECORDINGS in visibleTabs(false))
    @Test fun recordingsBeforeSettingsWhenOn() =
        assertEquals(listOf(Tab.HOME, Tab.LIVE, Tab.MOVIES, Tab.SERIES, Tab.RECORDINGS, Tab.SETTINGS, Tab.SEARCH), visibleTabs(true))

    /** Windows order: Home, Live, Movies, Series, SportsHub, Recordings, Settings, then the search glass. */
    @Test fun windowsOrderWithSportsHub() =
        assertEquals(listOf(Tab.HOME, Tab.LIVE, Tab.MOVIES, Tab.SERIES, Tab.SPORTS, Tab.RECORDINGS, Tab.SETTINGS, Tab.SEARCH), visibleTabs(true, true))
}
