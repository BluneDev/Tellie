package dev.blune.tellie.ui.vod

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TitleYearTest {
    @Test fun the_playlists_own_year_wins() = assertEquals(1999, titleYear(1999, "Old (2025)"))
    @Test fun a_year_in_brackets_fills_an_empty_one() = assertEquals(1989, titleYear(null, "D+ - The Simpsons (1989) (US)"))
    @Test fun zero_counts_as_empty() = assertEquals(2025, titleYear(0, "Film (2025)"))
    @Test fun an_implausible_year_is_ignored() = assertNull(titleYear(null, "Film (3025)"))
    @Test fun a_number_in_the_name_is_not_a_year() = assertNull(titleYear(null, "Blade Runner 2049"))
}
