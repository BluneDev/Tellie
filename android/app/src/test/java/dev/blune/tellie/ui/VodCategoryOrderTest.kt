package dev.blune.tellie.ui

import org.junit.Assert.assertEquals
import org.junit.Test
import dev.blune.tellie.data.db.CategoryEntity
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.ui.live.RailCategory
import dev.blune.tellie.ui.vod.VodViewModel
import dev.blune.tellie.ui.vod.vodCategoryOrder

/** The film and series category list: Favourites, Continue watching, TMDB's lists, then the playlist's own. */
class VodCategoryOrderTest {
    private fun category(id: Long, name: String, count: Int = 1) = RailCategory(CategoryEntity(id, 1, Kind.MOVIE, "", name), count)

    private val own = listOf(category(VodViewModel.CONTINUE_ID, "Continue watching"), category(5, "Action"))
    private val trending = category(VodViewModel.TRENDING_ID, "Trending")

    @Test
    fun favouritesComeFirst() {
        val favourites = category(VodViewModel.FAVOURITES_ID, "Favourites", 2)

        val list = vodCategoryOrder(favourites, own, listOf(trending))

        assertEquals(listOf("Favourites", "Continue watching", "Trending", "Action"), list.map { it.category.name })
    }

    @Test
    fun withoutFavouritesThereIsNoEntry() {
        val list = vodCategoryOrder(category(VodViewModel.FAVOURITES_ID, "Favourites", 0), own, emptyList())

        assertEquals(listOf("Continue watching", "Action"), list.map { it.category.name })
    }
}
