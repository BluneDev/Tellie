package dev.blune.tellie.data.tmdb

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TmdbTest {
    @Test fun `a playlist name is read as a title and a year`() {
        fun check(name: String, year: Int?, title: String, want: Int?) = assertEquals(name, title to want, cleanTitle(name, year))
        check("EN - Dune: Part Two (2024) [4K]", null, "Dune: Part Two", 2024)
        check("|UK| Wonka 4K", null, "Wonka", null)
        check("4K-EN - Oppenheimer - 2023", null, "Oppenheimer", 2023)
        check("Blade Runner 2049", 2017, "Blade Runner 2049", 2017)
        check("1917 (2019)", null, "1917", 2019)
        check("Heat 1995", 1995, "Heat", 1995)
        check("CSI: Miami (US)", null, "CSI: Miami", null)
        check("(500) Days of Summer (2009)", null, "(500) Days of Summer", 2009)
    }

    private val found = parseTmdb("""{"results":[{"id":1,"title":"The Thing","release_date":"2011-10-12","vote_average":6.2,"vote_count":10,"genre_ids":[27]},
        {"id":2,"title":"The Thing","release_date":"1982-06-25","vote_average":8.1,"vote_count":10,"genre_ids":[27,878]},
        {"id":3,"name":"Swamp Thing","first_air_date":"1982-02-19"}]}""")

    @Test fun `only the same title is taken and the year may be one out`() {
        assertEquals(2, bestMatch(found, "The Thing", 1982)!!.id)
        assertEquals(1, bestMatch(found, "the thing!", null)!!.id)
        assertNull(bestMatch(found, "The Thing", 1999))
        assertNull(bestMatch(found, "Thing", 1982))
        assertEquals("Swamp Thing", found[2].title)
        assertEquals(listOf(27, 878), found[1].genres)
        assertEquals(titleKey("Amelie"), titleKey("Amélie"))
        assertEquals(titleKey("Fast and Furious"), titleKey("Fast & Furious"))
    }

    @Test fun `trending keeps the order of TMDB and lists each once`() {
        val trending = listOf(TmdbEntry(1, "Second Film", "", 2024, 7.0, 1, emptyList()), TmdbEntry(2, "First Film", "", null, 7.0, 1, emptyList()))
        val mine = listOf("EN - First Film" to null, "Second Film (2024)" to null, "Second Film (1950)" to null, "First Film 4K" to null)
        assertEquals(listOf(mine[1], mine[0]), trendingIn(trending, mine) { it.first to null })
    }
}
