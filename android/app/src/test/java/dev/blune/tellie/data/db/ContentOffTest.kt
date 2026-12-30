package dev.blune.tellie.data.db

import org.junit.Assert.assertEquals
import org.junit.Test

class ContentOffTest {
    @Test fun namesTheKindsSwitchedOff() {
        assertEquals("", contentOffOf(live = true, movies = true, series = true))
        assertEquals("MOVIE,SERIES", contentOffOf(live = true, movies = false, series = false))
        assertEquals("LIVE,MOVIE,SERIES", contentOffOf(live = false, movies = false, series = false))
    }
}
