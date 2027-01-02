package dev.blune.tellie.data.source

import dev.blune.tellie.data.model.Category
import dev.blune.tellie.data.model.Channel
import dev.blune.tellie.data.model.Movie
import dev.blune.tellie.data.model.MovieDetail
import dev.blune.tellie.data.model.Series
import dev.blune.tellie.data.model.SeriesDetail

/** A provider's catalogue (spec §4.1). Stream URLs are carried on the models. */
interface PlaylistSource {
    suspend fun liveCategories(): List<Category>
    suspend fun liveChannels(): List<Channel>
    suspend fun vodCategories(): List<Category>
    suspend fun movies(): List<Movie>
    suspend fun movieDetail(id: String): MovieDetail
    suspend fun seriesCategories(): List<Category>
    suspend fun series(): List<Series>
    suspend fun seriesDetail(id: String): SeriesDetail
    fun epgUrls(): List<String>
    /** Guide links named inside the playlist itself (M3U), known once it has been downloaded. */
    suspend fun headerEpgUrls(): List<String> = emptyList()
    /** Malformed entries dropped while reading the source (call after the lists). */
    suspend fun skipped(): Int = 0

    /**
     * Media servers: one library's (category's) titles, all of them or, with [since] (epoch ms), only those added or changed
     * since then. [fetched] gets (titles so far, the library's total or null). Null = not supported: sync uses movies().
     */
    suspend fun moviesIn(cat: String, since: Long?, fetched: (Int, Int?) -> Unit): LibraryPage<Movie>? = null
    suspend fun seriesIn(cat: String, since: Long?, fetched: (Int, Int?) -> Unit): LibraryPage<Series>? = null

    /**
     * Stalker portals: [movies] and [series] give only the first page of each category (the newest titles), so a big portal is ready
     * in seconds. Sync then keeps the titles already stored instead of deleting what this import did not list, and
     * [completeCategory] gets the rest of a category when it is opened.
     */
    val firstPagesOnly: Boolean get() = false
    suspend fun completeCategory(cat: Category): CategoryTitles? = null

    /** Media servers: what the account is part-way through on the server itself, for Continue watching. */
    suspend fun resumePoints(): List<ResumePoint> = emptyList()

    /** Media servers: tell the server where this title was left (Continue watching both ways). Others: nothing. */
    suspend fun reportProgress(p: ProgressReport) {}

    /** The playlist's own trailer for a film or series (Xtream's YouTube field, a Jellyfin or Emby server's); null = none. */
    suspend fun trailer(kind: dev.blune.tellie.data.model.Kind, id: String): dev.blune.tellie.data.catalogue.Trailer? = null

    /** Media servers (#71): where episode [id]'s intro is, in ms; null = the server has none marked. */
    suspend fun intro(id: String): LongRange? = null

    /** Media servers: subtitle files kept beside movie/episode [id] (not inside the video), for the player to side-load. */
    suspend fun subtitles(id: String): List<SideSubtitle> = emptyList()
}

/** An external subtitle file: [url] may hold PASS_TOKEN (the player puts the login back); [language] ISO code or null. */
data class SideSubtitle(val url: String, val mime: String, val language: String?, val label: String?)

/** Where a movie ([episode] "") or episode of series [remoteId] was left: [watched], or [positionMs] (0 and not watched = forget it). */
data class ProgressReport(val kind: dev.blune.tellie.data.model.Kind, val remoteId: String, val episode: String, val positionMs: Long, val durationMs: Long,
                          val watched: Boolean, val title: String, val poster: String?)

/** A part-watched movie ([episode] "") or episode of series [remoteId], as the server last saw it ([at] epoch ms). */
data class ResumePoint(val kind: dev.blune.tellie.data.model.Kind, val remoteId: String, val episode: String, val positionMs: Long, val durationMs: Long, val at: Long)

/** Every title of one category, from [PlaylistSource.completeCategory]; [seriesCategories] are ones the titles name that may not be stored yet. */
class CategoryTitles(val movies: List<Movie>, val series: List<Series>, val seriesCategories: List<Category>)

/** A library's titles; [changesOnly] = only those changed since the asked time, out of [total] the library holds now. */
class LibraryPage<T>(val items: List<T>, val total: Int, val changesOnly: Boolean)
