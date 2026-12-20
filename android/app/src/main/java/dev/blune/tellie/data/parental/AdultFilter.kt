package dev.blune.tellie.data.parental

import dev.blune.tellie.data.db.CategoryEntity
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine

/**
 * "Hide Adult Content": adult categories and tagged titles are left out of the category lists, the Movies and Series grids and search.
 * A category counts by its name (XXX, Porn, Erotic, X-Rated, NSFW, 18+, "for adults", "adult movies"; "Adult Swim" is a cartoon channel and
 * does not). A title counts only when tagged: "[XXX]", "(XXX)" or a leading "XXX -" as playlists write it. A bare "XXX: State of the Union"
 * is a film. Names are matched, not content, so a few can slip through or be caught wrongly. The same rule is in Tellie for Windows.
 */
object AdultFilter {
    /** Follows the setting; the app container keeps it current. */
    val hide = MutableStateFlow(false)

    private val words = listOf("xxx", "porn", "erotic", "x-rated", "x rated", "nsfw", "18+", "adults only", "adult only", "for adults",
        "adult movie", "adult film", "adult content", "adult vod", "adult channel")

    fun isAdultCategory(name: String?): Boolean {
        if (name.isNullOrEmpty()) return false
        val n = name.lowercase()
        if (words.any { it in n }) return true
        return "adult" in n && "adult swim" !in n && "adult-swim" !in n && "adultswim" !in n
    }

    fun isAdultTitle(name: String?): Boolean {
        if (name.isNullOrEmpty()) return false
        val n = name.trim().lowercase()
        return "[xxx]" in n || "(xxx)" in n || n.startsWith("xxx -") || n.startsWith("xxx |")
    }
}

/** The shown categories, without the adult ones while Hide Adult Content is on. */
fun Flow<List<CategoryEntity>>.hideAdult(): Flow<List<CategoryEntity>> =
    combine(this, AdultFilter.hide) { list, hide -> if (hide) list.filterNot { AdultFilter.isAdultCategory(it.name) } else list }
