package dev.blune.tellie.ui.vod

import dev.blune.tellie.data.parental.hideAdult
import dev.blune.tellie.data.db.login
import dev.blune.tellie.R

import android.app.Application
import android.util.Log
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flowOn
import dev.blune.tellie.data.parental.parentalLocked
import kotlinx.coroutines.flow.firstOrNull
import kotlinx.coroutines.flow.takeWhile
import kotlinx.coroutines.flow.MutableStateFlow
import dev.blune.tellie.data.catalogue.cleaned
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.mapLatest
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.async
import kotlinx.coroutines.launch
import dev.blune.tellie.IptvApp
import dev.blune.tellie.data.db.CategoryEntity
import dev.blune.tellie.data.db.FavouriteEntity
import dev.blune.tellie.data.db.MovieEntity
import dev.blune.tellie.data.db.ProgressEntity
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.db.SeriesEntity
import dev.blune.tellie.data.model.Episode
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.source.PlaylistSource
import dev.blune.tellie.ui.live.RailCategory

private typealias CastMember = dev.blune.tellie.data.catalogue.CastMember

/** A movie or a series, as shown on posters and in the hero. */
data class VodItem(
    val id: Long, val kind: Kind, val remoteId: String, val name: String, val poster: String?,
    val year: Int?, val rating: Double?, val categoryId: Long?, val streamUrl: String?,
    /** Its playlist: Continue watching and Favourites show every playlist's. */
    val providerId: Long,
)

/** Movies and series have their own tables, so ids repeat across the two kinds: key per-item caches by both. */
val VodItem.detailKey get() = kind to id

/** Fetched on demand from the provider (Xtream get_vod_info / get_series_info). */
data class VodDetail(
    val backdrop: String?, val plot: String?, val genre: String?, val director: String?, val cast: String?,
    val durationSecs: Int?, val episodes: List<Episode> = emptyList(), val height: Int? = null,
    /** The provider's trailer, "" for none, null when its details do not say (see [VodViewModel.trailer]). */
    val trailer: String? = null,
)

fun MovieEntity.item() = VodItem(id, Kind.MOVIE, remoteId, dev.blune.tellie.data.catalogue.VodTitles.shown(name), poster, titleYear(year, name), rating, categoryId, streamUrl, providerId)
fun SeriesEntity.item() = VodItem(id, Kind.SERIES, remoteId, dev.blune.tellie.data.catalogue.VodTitles.shown(name), poster, titleYear(year, name), rating, categoryId, null, providerId)

/** In-category matches: null for a blank query (normal view), else [search] of the scope (kind, category or null = all) after a 300 ms pause. */
@OptIn(kotlinx.coroutines.FlowPreview::class, ExperimentalCoroutinesApi::class)
fun vodMatches(query: kotlinx.coroutines.flow.Flow<String>, scope: kotlinx.coroutines.flow.Flow<Pair<Kind, Long?>>,
               version: kotlinx.coroutines.flow.Flow<Long> = flowOf(0L),
               search: suspend (Kind, Long?, String) -> List<VodItem>): kotlinx.coroutines.flow.Flow<List<VodItem>?> =
    combine(query, scope) { q, s -> q to s }
        .debounce { (q, _) -> if (dev.blune.tellie.data.search.queryWords(q).isEmpty()) 0L else 300L }
        .distinctUntilChanged()
        .combine(version) { qs, _ -> qs } // a catalogue write re-runs the same query
        .mapLatest { (q, s) -> if (dev.blune.tellie.data.search.queryWords(q).isEmpty()) null else search(s.first, s.second, q) }

/** A new kind or category starts with an empty search bar. */
suspend fun clearQueryOnScopeChange(scope: kotlinx.coroutines.flow.Flow<Pair<Kind, Long?>>, query: MutableStateFlow<String>) =
    scope.distinctUntilChanged().drop(1).collect { query.value = "" }

/** How far the latest play of [item] got (0–1), for a poster bar; null if never played or watched. [rows] newest first. */
fun progressFraction(item: VodItem, rows: List<ProgressEntity>): Float? =
    rows.firstOrNull { it.kind == item.kind && it.itemId == item.id }?.takeIf { !it.completed && it.durationMs > 0 }
        ?.let { (it.positionMs.toFloat() / it.durationMs).coerceIn(0f, 1f) }

/** The playlist Movies or Series shows: [active] if it has the kind ([filled]: the playlists that do), else the first that does. */
internal fun vodPlaylist(active: ProviderEntity?, ordered: List<ProviderEntity>, k: Kind, filled: List<Long>): ProviderEntity? {
    val loading = (listOfNotNull(active) + ordered.filter { it.enabled }).filter { it.loads(k) }
    return loading.firstOrNull { it.id in filled } ?: loading.firstOrNull() ?: active
}

@OptIn(ExperimentalCoroutinesApi::class)
class VodViewModel(private val app: Application) : AndroidViewModel(app) {
    private val c = (app as IptvApp).container
    val player get() = c.playerManager

    val kind = MutableStateFlow(Kind.MOVIE)
    /** The playlist in use; one with none of this tab's kind gives way to the first that has some (Live TV and films from two playlists). */
    private val provider: StateFlow<ProviderEntity?> = combine(c.providerRepository.activeProviderId,
        kind.flatMapLatest { k -> (if (k == Kind.MOVIE) c.db.providerDao().observeWithMovies() else c.db.providerDao().observeWithSeries()).distinctUntilChanged().map { k to it } },
        c.db.providerDao().observeAll()) { id, (k, filled), all -> vodPlaylist(all.find { it.id == id }, all, k, filled) }
        .distinctUntilChanged() // an edit applies at once
        .stateIn(viewModelScope, SharingStarted.Eagerly, null)
    /** Playlists with nothing for Live TV, which can't be switched to: their grids open here. */
    private val noLive = c.db.providerDao().observeNoLive().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    // One source per provider row: Xtream checks credentials once per instance; an edited row gets a new one.
    private var source: Pair<ProviderEntity, PlaylistSource>? = null
    private fun source(p: ProviderEntity) = source?.takeIf { it.first == p }?.second
        ?: c.sourceFor(p).also { source = p to it }

    /** The playlist in use: the rail's section header for its categories. */
    val activeProvider: StateFlow<ProviderEntity?> get() = provider
    /** Each playlist's name, for a title page to say which one it is from; empty with only one. */
    val playlistNames: StateFlow<Map<Long, String>> = c.db.providerDao().observeAll().map { l -> if (l.count { it.enabled } > 1) l.associate { it.id to it.name } else emptyMap() }
        .stateIn(viewModelScope, SharingStarted.Eagerly, emptyMap())
    // Rows key on the id only: the provider row also changes on every sync and name clean-up edit.
    private val providerId = provider.filterNotNull().map { it.id }.distinctUntilChanged()

    private val categoryStrip = provider.map { dev.blune.tellie.data.catalogue.parseStripList(it?.categoryStrip.orEmpty()) }.distinctUntilChanged()

    /** The playlist is updating and hasn't finished this tab's kind yet (it is loaded, and kinds sync in order). */
    val updating: StateFlow<Boolean> = combine(provider, c.providerRepository.syncing, kind) { p, s, k ->
        p != null && p.loads(k) && (s[p.id]?.let { it.ordinal <= k.ordinal } ?: false)
    }.stateIn(viewModelScope, SharingStarted.Eagerly, false)

    /** Every progress row of the playlists in use (movies and episodes; small), newest first. Item ids are unique across playlists. */
    val progress: StateFlow<List<ProgressEntity>> = providerId.flatMapLatest { c.db.progressDao().observeShown(it) }
        .stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    // --- Titles hidden one by one ---

    /**
     * The tab's films or series hidden one by one, in every playlist in use. Lists that otherwise only follow their own
     * table (favourites, Continue watching) read again when this changes.
     */
    val hiddenItems: StateFlow<List<VodItem>> = combine(providerId, kind) { p, k -> p to k }
        .flatMapLatest { (p, k) ->
            if (k == Kind.MOVIE) c.db.movieDao().observeHidden(p).map { list -> list.map { it.item() } }
            else c.db.seriesDao().observeHidden(p).map { list -> list.map { it.item() } }
        }
        .mapLatest { it.noAdult(c) }
        .stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    fun isHidden(item: VodItem) = hiddenItems.value.any { it.id == item.id && it.kind == item.kind }

    /** For a title's page, which may be of the other tab's kind. */
    fun observeHidden(item: VodItem): kotlinx.coroutines.flow.Flow<Boolean?> =
        if (item.kind == Kind.MOVIE) c.db.movieDao().observeIsHidden(item.id) else c.db.seriesDao().observeIsHidden(item.id)

    /** Takes a film or series out of every list but Hidden, or puts it back. */
    fun setHidden(item: VodItem, hidden: Boolean) {
        viewModelScope.launch {
            if (item.kind == Kind.MOVIE) c.db.movieDao().setHidden(item.id, hidden) else c.db.seriesDao().setHidden(item.id, hidden)
            if (hidden) android.widget.Toast.makeText(app, R.string.vod_hidden_done, android.widget.Toast.LENGTH_SHORT).show()
        }
    }

    /** Movies left part-way, and series with an episode in progress or one watched in the last 30 days (the next is due). */
    val continueWatching: StateFlow<List<VodItem>> = combine(progress, kind, dev.blune.tellie.data.parental.AdultFilter.hide, hiddenItems) { rows, k, _, _ -> rows to k }
        .mapLatest { (rows, k) -> continueItems(k, rows) }.stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    /** Celestial Q's Home: one kind's Continue watching, whichever tab was last open. */
    fun continueWatchingOf(k: Kind): kotlinx.coroutines.flow.Flow<List<VodItem>> = combine(progress, dev.blune.tellie.data.parental.AdultFilter.hide, hiddenItems) { rows, _, _ -> rows }.mapLatest { continueItems(k, it) }

    private suspend fun continueItems(k: Kind, rows: List<ProgressEntity>): List<VodItem> {
        return items(k, rows.filter { it.kind == k }.distinctBy { it.itemId } // newest row per movie/series
            .filter { dev.blune.tellie.player.inContinueWatching(it) }.map { it.itemId }).noAdult(c)
            // A title in two playlists is listed once, where it was watched last.
            .distinctBy { dev.blune.tellie.recording.normaliseTitle(it.name) to it.year }
    }

    // --- TMDB (the user's own key): scores on posters, Trending and genre categories ---

    private data class TmdbChoice(val ratings: Boolean, val genres: Boolean, val trending: Boolean, val all: Boolean, val key: String)
    private val tmdbChoice = c.settings.settings.map { s ->
        val has = s.tmdbKey.isNotEmpty()
        TmdbChoice(has && s.tmdbRatings, has && s.tmdbGenres, has && s.tmdbTrending, s.tmdbAllPlaylists, s.tmdbKey)
    }.distinctUntilChanged()

    private val ratingsOn: StateFlow<Boolean> = tmdbChoice.map { it.ratings }.stateIn(viewModelScope, SharingStarted.Eagerly, false)
    /** Changes when a poster's score may have: ratings switched, or more looked up. */
    val scores = combine(ratingsOn, c.tmdb.version) { on, v -> if (on) v else -1 }
    fun score(item: VodItem): Double? = if (ratingsOn.value) c.tmdb.score(item.kind, item.name, item.year) else null

    /** Trending and the genres that have something in them, each with what it holds. */
    private data class Extra(val kind: Kind, val categories: List<Pair<RailCategory, List<Long>>>)

    private val extra: StateFlow<Extra?> = combine(providerId, kind, tmdbChoice, c.tmdb.version, c.search.version) { p, k, choice, _, _ -> Triple(p, k, choice) }
        .mapLatest { (p, k, choice) ->
            if (!(choice.ratings || choice.genres || choice.trending)) return@mapLatest Extra(k, emptyList())
            val inUse = c.providerRepository.inUse(p, k).ifEmpty { listOf(p) }
            c.tmdb.load()
            c.tmdb.kick((inUse + c.providerRepository.inUse(p, if (k == Kind.MOVIE) Kind.SERIES else Kind.MOVIE)).distinct())
            if (!(choice.genres || choice.trending)) return@mapLatest Extra(k, emptyList())
            val ids = if (choice.all) inUse else listOf(p)
            var rows = if (k == Kind.MOVIE) c.db.tmdbDao().films(ids) else c.db.tmdbDao().series(ids)
            val adult = dev.blune.tellie.data.parental.AdultFilter
            if (adult.hide.value) rows = rows.filterNot { adult.isAdultTitle(it.name) || adult.isAdultCategory(it.category.orEmpty()) }
            fun category(id: Long, name: String, holds: List<Long>) = RailCategory(CategoryEntity(id, p, k, "", name), holds.size) to holds
            val list = mutableListOf<Pair<RailCategory, List<Long>>>()
            if (choice.trending) {
                val found = dev.blune.tellie.data.tmdb.trendingIn(c.tmdb.trending(k), rows) { it.name to titleYear(it.year, it.name) }.map { it.id }
                if (found.isNotEmpty()) list += category(TRENDING_ID, app.getString(R.string.v13_tmdb_trending), found)
            }
            if (choice.genres) {
                val once = rows.distinctBy { dev.blune.tellie.recording.normaliseTitle(it.name) to titleYear(it.year, it.name) }
                val byGenre = HashMap<Int, MutableList<Long>>()
                once.forEach { r -> c.tmdb.genres(k, r.name, titleYear(r.year, r.name)).forEach { byGenre.getOrPut(it) { mutableListOf() }.add(r.id) } }
                (if (k == Kind.MOVIE) dev.blune.tellie.data.tmdb.FILM_GENRES else dev.blune.tellie.data.tmdb.SERIES_GENRES).forEach { (genre, name) ->
                    byGenre[genre]?.let { list += category(genreCategory(genre), name, it) }
                }
            }
            Extra(k, list)
        }
        .flowOn(kotlinx.coroutines.Dispatchers.Default)
        .stateIn(viewModelScope, SharingStarted.Eagerly, null)

    private val ownCategories: kotlinx.coroutines.flow.Flow<List<RailCategory>> = combine(providerId, kind) { p, k -> p to k }
        .flatMapLatest { (p, k) ->
            val counts = if (k == Kind.MOVIE) c.db.movieDao().observeCounts(p) else c.db.seriesDao().observeCounts(p)
            combine(c.db.categoryDao().observeVisible(p, k).hideAdult(), counts, categoryStrip, continueWatching) { cats, n, strip, cont ->
                val byId = n.associate { it.categoryId to it.n }
                // Continue watching is a category too, so every theme's rows, rails and lists show it first.
                listOfNotNull(cont.takeIf { it.isNotEmpty() }?.let { RailCategory(CategoryEntity(CONTINUE_ID, p, k, "", app.getString(R.string.vod_continue_watching)), it.size) }) +
                    cats.map { RailCategory(it.cleaned(strip), byId[it.id] ?: 0) }.filter { it.count > 0 }
            }
        }

    // Above [categories], which counts them: a property read before it is set up is null.
    val favourites: StateFlow<List<VodItem>> = combine(providerId, kind) { p, k -> p to k }
        .flatMapLatest { (p, k) -> c.db.favouriteDao().observeShown(p, k) }
        .combine(hiddenItems) { favs, _ -> favs }
        .mapLatest { favs -> items(kind.value, favs.map(FavouriteEntity::itemId)) }
        .stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    /** Favourites, Continue watching, then TMDB's Trending and genres, then the playlist's own; Hidden last, while something is. */
    val categories: StateFlow<List<RailCategory>> = combine(combine(ownCategories, extra) { own, more -> own to more }, favourites, hiddenItems, providerId, kind) { (own, more), favs, gone, p, k ->
        val added = more?.takeIf { e -> own.firstOrNull()?.category?.kind == e.kind }?.categories?.map { it.first }.orEmpty()
        val starred = RailCategory(CategoryEntity(FAVOURITES_ID, p, k, "", app.getString(R.string.vod_favourites_row)), favs.count { it.kind == k })
        val hidden = gone.count { it.kind == k }.takeIf { it > 0 }?.let { RailCategory(CategoryEntity(HIDDEN_ID, p, k, "", app.getString(R.string.vod_hidden)), it) }
        vodCategoryOrder(starred, own, added) + listOfNotNull(hidden)
    }.stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    /** Recently added row: the newest titles of this playlist, over the shown (not hidden, not adult) categories. Empty when the setting is off. */
    val recentlyAdded: StateFlow<List<VodItem>> = combine(providerId, kind, c.settings.settings.map { it.showRecentlyAdded }.distinctUntilChanged()) { p, k, on -> Triple(p, k, on) }
        .flatMapLatest { (p, k, on) ->
            if (!on) kotlinx.coroutines.flow.flowOf(emptyList()) else c.db.categoryDao().observeVisible(p, k).hideAdult().combine(hiddenItems) { cats, _ -> cats }.mapLatest { cats ->
                val ids = cats.map { it.id }
                if (ids.isEmpty()) emptyList()
                else if (k == Kind.MOVIE) c.db.movieDao().inCategories(ids, 30, "ADDED").map { it.item() }.untagged()
                else c.db.seriesDao().inCategories(ids, 30, "ADDED").map { it.item() }.untagged()
            }
        }.stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    /** Category shown as a full poster grid (picked from the rail); null = home rows. */
    val gridCategory = MutableStateFlow<CategoryEntity?>(null)

    /** The rail's sections for the other playlists (this tab's kind on), and which are opened (this session only). */
    val otherPlaylists: StateFlow<List<dev.blune.tellie.data.repo.OtherPlaylist>> =
        dev.blune.tellie.data.repo.otherPlaylists(c.db, provider.map { it?.id }.distinctUntilChanged(), kind)
            .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), emptyList()) // only while a rail shows: counts re-run on every sync write
    val expandedPlaylists = MutableStateFlow<Set<Long>>(emptySet())
    private var pendingGrid: CategoryEntity? = null

    /** Opens [cat]'s grid once its playlist (being switched to) has loaded its categories. */
    fun openAfterSwitch(cat: CategoryEntity) { pendingGrid = cat; gridCategory.value = null; focused.value = null }

    private var serverGrid: Long? = null // the media-server grid openOther opened, kept when the rail's categories change
    /**
     * OK on another playlist's category. A media server's grid (or that of a playlist with no Live TV) opens right here: switching to it made it the active
     * playlist, which emptied Live TV and moved the open-source guide sync onto it (Reddit / Thomson report, 0.7.0).
     * True = the caller switches to that playlist (IPTV playlists, as before).
     */
    fun openOther(cat: CategoryEntity): Boolean {
        val other = otherPlaylists.value.find { it.provider.id == cat.providerId }?.provider
        if (other == null || !(other.type.mediaServer || other.id in noLive.value)) {
            openAfterSwitch(cat); return true
        }
        serverGrid = cat.id; gridCategory.value = cat; focused.value = null
        return false
    }
    /** #134: All shows one grid (Settings › Movies & Series › All as one list). */
    val allOneList: StateFlow<Boolean> = c.settings.settings.map { it.vodAllOneList }.distinctUntilChanged().stateIn(viewModelScope, SharingStarted.Eagerly, false)
    /** Counts up each time opening a category added titles a first-pages-only import (Stalker) had left out, so the grid reads again. */
    private val filled = MutableStateFlow(0)
    val grid: StateFlow<List<VodItem>> = combine(gridCategory, allOneList, categories, filled) { cat, one, cats, _ -> Triple(cat, one, cats) }
        .flatMapLatest { (cat, one, cats) -> if (cat?.id == CONTINUE_ID) continueWatching else if (cat?.id == FAVOURITES_ID) favourites else if (cat?.id == HIDDEN_ID) hiddenItems else kotlinx.coroutines.flow.flow {
            emit(cat?.let { inCategory(it.id, GRID_LIMIT) } ?: if (one) inCategories(cats.map { it.category.id }.filter { it > 0 }) else emptyList())
        } }
        .stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    /** The in-category search bar's text; [matches] null = no query, show the normal rows/grid. */
    val query = MutableStateFlow("")
    private val searchScope = combine(kind, gridCategory) { k, g -> k to g?.id }
    val matches: StateFlow<List<VodItem>?> = vodMatches(query, searchScope, c.search.version) { k, cat, q ->
        val p = provider.value ?: return@vodMatches emptyList()
        // All searches every playlist in use (this one's matches first); a category, only its own playlist.
        if (cat == null) inUse(k).flatMap { c.search.inCategory(it, k, null, q) }
        else if (cat < 0 && cat != CONTINUE_ID) dev.blune.tellie.data.search.queryWords(q).let { words -> inCategory(cat, GRID_LIMIT).filter { i -> words.all { i.name.contains(it, ignoreCase = true) } } }
        else c.search.inCategory(gridCategory.value?.takeIf { it.id == cat }?.providerId ?: p.id, k, cat.takeIf { it != CONTINUE_ID }, q)
    }.stateIn(viewModelScope, SharingStarted.Eagerly, null)

    private suspend fun inUse(k: Kind): List<Long> = provider.value?.id?.let { c.providerRepository.inUse(it, k) } ?: emptyList()

    /** Media servers' own part-watched titles into Continue watching (each at most every 5 min), and what was watched on
     * the main box. */
    fun refreshResume() {
        viewModelScope.launch { c.providerRepository.importResumeAll() }
        viewModelScope.launch { c.sync.shareHistoryNow(minGapMs = 15_000) }
    }

    fun warmSearch() { viewModelScope.launch { inUse(kind.value).forEach { c.search.warm(it, emptyList(), listOf(kind.value)) } } }

    val focused = MutableStateFlow<VodItem?>(null)
    /** #55: the title opened from the rows/grid, so Back lands on it (the screen is rebuilt after the detail page). */
    data class Reopen(val kind: Kind, val gridId: Long?, val row: Any?, val index: Int, val listIndex: Int, val listOffset: Int)
    var reopen: Reopen? = null
    val details = MutableStateFlow<Map<Pair<Kind, Long>, VodDetail>>(emptyMap())
    /** Titles whose details have been asked for and answered, with something or not. */
    val detailsDone = MutableStateFlow<Set<Pair<Kind, Long>>>(emptySet())

    init {
        viewModelScope.launch { clearQueryOnScopeChange(searchScope, query) }
        // A Stalker category was imported as its first page: opening it fetches the rest (not cancelled by moving on; it is saved either way).
        viewModelScope.launch {
            gridCategory.filterNotNull().collect { cat ->
                if (cat.id < 0) return@collect
                launch {
                    try { if (c.providerRepository.fillCategory(cat)) filled.value++ }
                    catch (e: kotlinx.coroutines.CancellationException) { throw e }
                    catch (e: Exception) { android.util.Log.w("VodViewModel", "Couldn't load the rest of ${cat.name}: $e") }
                }
            }
        }
        // Leave a grid whose category vanished or belongs to a previously active provider.
        viewModelScope.launch {
            categories.collect { list ->
                pendingGrid?.let { p -> list.find { it.category.id == p.id }?.let { gridCategory.value = it.category; pendingGrid = null } }
                // shortcut: a media server's grid (openOther) stays open even if that server is removed meanwhile; check otherPlaylists if that bites.
                gridCategory.value?.let { g -> if (g.id != serverGrid && list.none { it.category.id == g.id }) gridCategory.value = null }
            }
        }
    }

    fun setKind(k: Kind) {
        if (kind.value == k) return
        kind.value = k
        gridCategory.value = null
        focused.value = null
    }

    suspend fun inCategory(categoryId: Long, limit: Int = ROW_LIMIT): List<VodItem> {
        if (categoryId == CONTINUE_ID) return continueWatching.value.take(limit)
        if (categoryId == FAVOURITES_ID) return favourites.value.take(limit)
        if (categoryId == HIDDEN_ID) return hiddenItems.value.take(limit)
        if (categoryId < 0) return items(kind.value, extra.value?.categories?.firstOrNull { it.first.category.id == categoryId }?.second.orEmpty().take(limit))
        val sort = c.settings.settings.first().vodSort.name // Settings › Movies & Series › Sort by
        return if (kind.value == Kind.MOVIE) c.db.movieDao().inCategory(categoryId, limit, sort).map { it.item() }.untagged()
        else c.db.seriesDao().inCategory(categoryId, limit, sort).map { it.item() }.untagged()
    }

    // shortcut: All as one list covers this playlist only (the rows view adds the other playlists in use); widen if asked.
    private suspend fun inCategories(ids: List<Long>): List<VodItem> {
        if (ids.isEmpty()) return emptyList()
        val sort = c.settings.settings.first().vodSort.name
        return if (kind.value == Kind.MOVIE) c.db.movieDao().inCategories(ids, GRID_LIMIT, sort).map { it.item() }.untagged()
        else c.db.seriesDao().inCategories(ids, GRID_LIMIT, sort).map { it.item() }.untagged()
    }

    private suspend fun items(k: Kind, ids: List<Long>): List<VodItem> {
        if (ids.isEmpty()) return emptyList()
        val byId = if (k == Kind.MOVIE) c.db.movieDao().byIds(ids).filterNot { it.hidden }.associate { it.id to it.item() }
        else c.db.seriesDao().byIds(ids).filterNot { it.hidden }.associate { it.id to it.item() }
        return ids.mapNotNull { byId[it] }
    }

    /** Asks TMDB about a title on its page, if it has not been asked yet. */
    fun lookUpScore(item: VodItem) { viewModelScope.launch { c.tmdb.lookUp(item.kind, item.name, item.year) } }

    /** Loads plot/backdrop/episodes once per item; failures are logged and leave the hero without them. */
    /** Who is in [item] as TMDB has it, when that is on and the film may be asked about; five seconds at most, else empty. */
    suspend fun tmdbCast(item: VodItem): List<CastMember> {
        val asked = viewModelScope.async { c.tmdb.nameToSend(item.id)?.let { c.tmdb.cast(it, item.year) }.orEmpty() } // carries on, and is kept, if it is slow
        return kotlinx.coroutines.withTimeoutOrNull(5_000) { asked.await() }.orEmpty()
    }

    fun loadDetail(item: VodItem) {
        if (details.value.containsKey(item.detailKey)) return
        viewModelScope.launch {
            try {
                val p = providerOf(item) ?: return@launch
                // M3U has no movie details, and asking would download and hold the whole playlist; Stalker has no detail call.
                if (item.kind == Kind.MOVIE && p.type != ProviderType.XTREAM && !p.type.mediaServer) return@launch
                runCatching {
                    if (item.kind == Kind.MOVIE) source(p).movieDetail(item.remoteId).let {
                        VodDetail(it.backdrop, it.plot, it.genre, it.director, it.cast, it.durationSecs, height = it.height, trailer = it.trailer)
                    } else source(p).seriesDetail(item.remoteId).let {
                        val strip = dev.blune.tellie.data.catalogue.parseStripList(p.nameStrip)
                        VodDetail(it.backdrop, it.plot, it.genre, null, null, null, it.episodes.map { e -> e.copy(title = dev.blune.tellie.data.catalogue.cleanTitle(e.title, strip)) }, trailer = it.trailer)
                    }
                }.onSuccess { d -> details.value = details.value + (item.detailKey to d) }
                    .onFailure { Log.w("IptvVod", "Detail failed for ${item.name}", it) }
            } finally {
                detailsDone.value += item.detailKey
            }
        }
    }

    private val trailers = java.util.concurrent.ConcurrentHashMap<Pair<Kind, Long>, dev.blune.tellie.data.catalogue.Trailer>()

    /**
     * [item]'s trailer: the playlist's own first, else TMDB's with the user's key; null = none. [known] is what the page's details
     * already read from the provider (null: not asked), so that it is not fetched twice.
     */
    suspend fun trailer(item: VodItem, known: String?): dev.blune.tellie.data.catalogue.Trailer? {
        trailers[item.detailKey]?.let { return it }
        val asked = viewModelScope.async {
            val own = if (known != null) dev.blune.tellie.data.catalogue.webTrailer(known)?.let { dev.blune.tellie.data.catalogue.Trailer(it, isFile = false) }
            else try { providerOf(item)?.let { source(it).trailer(item.kind, item.remoteId) } }
            catch (e: kotlinx.coroutines.CancellationException) { throw e }
            catch (e: Exception) { Log.i("IptvVod", "No trailer: $e"); null }
            (own ?: c.tmdb.nameToSend(item.id, item.kind)?.let { c.tmdb.trailer(item.kind, it, item.year) }?.let { dev.blune.tellie.data.catalogue.Trailer(it, isFile = false) })
                ?.also { trailers[item.detailKey] = it }
        }
        return kotlinx.coroutines.withTimeoutOrNull(10_000) { asked.await() }
    }

    /** A trailer file on a media server: played like any video, with no place remembered (it is not the film). */
    fun playTrailer(url: String, item: VodItem) {
        viewModelScope.launch { if (allowed(item)) startPlay(providerOf(item), url, null, "", 0) }
    }

    /** Parental controls: a locked category's titles need the PIN. shortcut: no VOD age ratings (list APIs carry none), add them if a provider field proves reliable. */
    private suspend fun allowed(item: VodItem): Boolean { // one with no category still has no rating
        c.parental.awaitOpen()
        val cat = item.categoryId
        val locked = c.settings.settings.first().let { s -> s.parentalOn && s.parentalLocked(cat?.let { c.db.categoryDao().get(it) }?.parentalLock == true, null) }
        return c.parental.allow(locked, "v${item.kind}${item.id}", Long.MAX_VALUE, ask = true)
    }

    /** The item's own playlist (another one's, from Continue watching or Favourites). */
    private suspend fun providerOf(item: VodItem): ProviderEntity? =
        provider.value?.takeIf { it.id == item.providerId } ?: c.db.providerDao().get(item.providerId)

    fun toggleFavourite(item: VodItem) {
        viewModelScope.launch {
            if (favourites.value.any { it.id == item.id }) c.db.favouriteDao().remove(item.providerId, item.kind, item.id)
            else c.db.favouriteDao().add(FavouriteEntity(item.providerId, item.kind, item.id, System.currentTimeMillis()))
        }
    }

    /** This movie's progress row, or one of this series' episodes ([episode] = its remoteId). */
    fun progressOf(item: VodItem, episode: String = ""): ProgressEntity? =
        progress.value.find { it.kind == item.kind && it.itemId == item.id && it.episode == episode }

    fun removeFromContinue(item: VodItem) {
        viewModelScope.launch {
            val rows = progress.value.filter { it.kind == item.kind }
            // The same title from another playlist too, or it would take this one's place in the list.
            val same = items(item.kind, rows.map { it.itemId }.distinct())
                .filter { dev.blune.tellie.recording.normaliseTitle(it.name) == dev.blune.tellie.recording.normaliseTitle(item.name) && it.year == item.year }
            for (title in same) dev.blune.tellie.player.removedFromContinue(rows.filter { it.itemId == title.id }).forEach { c.db.progressDao().upsert(it) }
        }
    }

    val externalPlayer: StateFlow<Boolean> = c.settings.settings.map { it.externalPlayer }.stateIn(viewModelScope, SharingStarted.Eagerly, false)

    /** Hold OK on a poster: a film from where it was left, a series at its next episode, in the user's own player. */
    fun playExternally(item: VodItem) {
        viewModelScope.launch {
            if (item.kind == Kind.MOVIE) {
                play(item.streamUrl ?: return@launch, item, startMs = dev.blune.tellie.player.resumeAt(progressOf(item)), external = item.name)
                return@launch
            }
            if (item.detailKey !in details.value) { detailsDone.value -= item.detailKey; loadDetail(item); detailsDone.first { item.detailKey in it } }
            val rows = progress.value.filter { it.kind == item.kind && it.itemId == item.id }
            val next = dev.blune.tellie.player.nextEpisode(details.value[item.detailKey]?.episodes.orEmpty(), rows) ?: return@launch
            play(next.episode.streamUrl, item, next.episode.remoteId, if (next.resume) next.startMs else 0,
                external = app.getString(R.string.vod_episode_title, item.name, next.episode.season, next.episode.number))
        }
    }

    /** Mark watched (Play then starts over) or unwatched (forgets the position too). */
    fun setWatched(item: VodItem, watched: Boolean, episode: String = "") {
        c.watchProgress.marks.set(item.providerId, item.kind, item.id, episode, watched)
        viewModelScope.launch {
            val row = ProgressEntity(item.providerId, item.kind, item.id, 0, progressOf(item, episode)?.durationMs ?: 0,
                System.currentTimeMillis(), completed = watched, episode = episode)
            if (watched) c.db.progressDao().upsert(row) else c.db.progressDao().delete(item.providerId, item.kind, item.id, episode)
            c.providerRepository.reportProgress(row) // unwatched: position 0, not completed = the server forgets it too
        }
    }

    // shortcut: learned heights live in a small prefs file, not Room; move them to the DB if the list grows large.
    private val heightPrefs = app.getSharedPreferences("vod_heights", android.content.Context.MODE_PRIVATE)
    private fun heightKey(item: VodItem) = "${item.providerId}:${item.kind}:${item.remoteId}"
    /** Heights read from streams as they played (B1), so the detail page can show them next time. */
    val learnedHeights = MutableStateFlow<Map<String, Int>>(emptyMap())
    init {
        viewModelScope.launch(kotlinx.coroutines.Dispatchers.IO) { // a file read: off the main thread
            learnedHeights.value = heightPrefs.all.mapNotNull { (k, v) -> (v as? Int)?.let { k to it } }.toMap() + learnedHeights.value
        }
    }
    fun learnedHeight(item: VodItem): Int? = learnedHeights.value[heightKey(item)]
    private var learn: kotlinx.coroutines.Job? = null
    /** #71: the link playing and where its intro is. */
    val intro = MutableStateFlow<Pair<String, LongRange>?>(null)
    private var introJob: kotlinx.coroutines.Job? = null
    /** The episode started last: its link, series and remoteId. */
    private var playing: Triple<String, VodItem, String>? = null

    /** #71: the episode at [url] ended: starts the one after it and returns (series, episode); null = off, the last one, or not an episode. */
    /** [pressed]: the Next episode button, which works with Auto-play off too. */
    fun playNext(url: String, pressed: Boolean = false): Pair<VodItem, dev.blune.tellie.data.model.Episode>? {
        if (!pressed && (!autoplayNext.value || url == stayedOn)) return null
        val (_, item, id) = playing?.takeIf { it.first == url } ?: return null
        val next = nextAfter(url) ?: return null
        stayedOn = null
        c.watchProgress.save() // the one that ended counts as watched before the player moves on
        play(next.streamUrl, item, next.remoteId)
        return item to next
    }

    /** The episode after the one playing from [url]; null = the last one, or not an episode. */
    fun nextAfter(url: String?): dev.blune.tellie.data.model.Episode? = playing?.takeIf { it.first == url }
        ?.let { (_, item, id) -> dev.blune.tellie.player.episodeAfter(details.value[item.detailKey]?.episodes.orEmpty(), id) }

    /** Back on the Next episode button: this episode ends without starting the next. */
    fun stayOn(url: String) { stayedOn = url }
    private var stayedOn: String? = null

    val autoplayNext = c.settings.settings.map { it.autoplayNext }.stateIn(viewModelScope, SharingStarted.Eagerly, false)
    val markWatched = c.settings.settings.map { it.markWatchedButtons }.stateIn(viewModelScope, SharingStarted.Eagerly, false)
    val titlePageVideo = c.settings.settings.map { it.titlePageVideo }.stateIn(viewModelScope, SharingStarted.Eagerly, false)

    /**
     * Plays [url] from [startMs]; for [item] (the movie, or the series [episode] belongs to: its remoteId) remembers
     * the picture height once known, and where it's left (see WatchProgress). [external]: the title, to open it in another
     * player app instead (its position isn't known afterwards, so nothing is remembered).
     */
    fun play(url: String, item: VodItem? = null, episode: String = "", startMs: Long = 0, external: String? = null) {
        viewModelScope.launch {
            c.parental.awaitOpen()
            val p = item?.let { providerOf(it) } ?: provider.value
            if (item != null && !allowed(item)) return@launch
            val real = if (url.startsWith(dev.blune.tellie.data.source.STREMIO_PLAY) && p != null) {
                runCatching { (source(p) as? dev.blune.tellie.data.source.StremioSource)?.stream(url) }.getOrNull()
                    ?: return@launch run { android.widget.Toast.makeText(app, R.string.vod_stremio_no_stream, android.widget.Toast.LENGTH_LONG).show() }
            } else url
            if (external != null) {
                val link = if (dev.blune.tellie.data.source.isStalkerLink(real)) runCatching { c.stalkerLinks.resolve(real) }.getOrNull() else real
                player.toBackground() // accounts allow few connections: ours lets go of its stream first
                val opened = link != null && dev.blune.tellie.player.canOpenExternally(link) &&
                    dev.blune.tellie.player.openExternally(app, dev.blune.tellie.data.source.streamRequest(link, p?.userAgent, p?.login()?.takeUnless { link.startsWith("smb://") }), external, startMs)
                if (!opened) { player.toForeground(); android.widget.Toast.makeText(app, R.string.vod_external_none, android.widget.Toast.LENGTH_LONG).show() }
                return@launch
            }
            // #47: Plex keeps sidecar subtitles as separate streams; a failed lookup just plays without them.
            val subs = if (p?.type == dev.blune.tellie.data.db.ProviderType.PLEX && item != null)
                runCatching { source(p).subtitles(episode.ifEmpty { item.remoteId }) }.getOrDefault(emptyList()) else emptyList()
            startPlay(p, real, item, episode, startMs, subs + onlineSubs(item, episode))
        }
    }

    /** #133: a subtitle file from the user's OpenSubtitles/SubDL account; none when it's off or nothing matches. */
    private suspend fun onlineSubs(item: VodItem?, episode: String): List<dev.blune.tellie.data.source.SideSubtitle> {
        item ?: return emptyList()
        val s = c.settings.settings.first()
        val src = runCatching { dev.blune.tellie.data.source.OnlineSubs.valueOf(s.onlineSubs) }.getOrDefault(dev.blune.tellie.data.source.OnlineSubs.OFF)
        if (src == dev.blune.tellie.data.source.OnlineSubs.OFF) return emptyList()
        val ep = details.value[item.detailKey]?.episodes?.firstOrNull { it.remoteId == episode }
        return c.onlineSubtitles.find(src, s.onlineSubsKey, dev.blune.tellie.data.source.subtitleQuery(item.name), item.year,
            ep?.season, ep?.number, s.subtitleLanguage ?: java.util.Locale.getDefault().language)
    }

    /** #41: (label, direct link) for each source the Stremio add-ons have for [url]; empty for other playlists or none. */
    suspend fun sourceChoices(url: String, item: VodItem): List<Pair<String, String>> {
        if (!url.startsWith(dev.blune.tellie.data.source.STREMIO_PLAY)) return emptyList()
        val p = providerOf(item) ?: provider.value ?: return emptyList()
        return runCatching { (source(p) as? dev.blune.tellie.data.source.StremioSource)?.streams(url) }.getOrNull().orEmpty()
    }

    val parentalOn: StateFlow<Boolean> = c.settings.settings.map { it.parentalOn }.stateIn(viewModelScope, SharingStarted.Eagerly, false)
    /** Hold OK on a category in the rail › Enable / Disable Parental Lock; unlocking takes the PIN. */
    fun setParentalLock(cat: CategoryEntity, on: Boolean) {
        viewModelScope.launch { if (on || c.parental.askPin()) c.db.categoryDao().setParentalLock(cat.id, on) }
    }

    private fun startPlay(p: ProviderEntity?, url: String, item: VodItem?, episode: String, startMs: Long,
                          subs: List<dev.blune.tellie.data.source.SideSubtitle> = emptyList()) {
        player.play(url, p?.userAgent, p?.login(), vod = true, startMs = startMs, subtitles = subs, allowSelfSigned = p?.allowSelfSigned == true,
            parallel = p?.type == dev.blune.tellie.data.db.ProviderType.PLEX || p?.type == dev.blune.tellie.data.db.ProviderType.JELLYFIN || p?.type == dev.blune.tellie.data.db.ProviderType.EMBY)
        learn?.cancel()
        introJob?.cancel()
        intro.value = null
        if (p?.type?.mediaServer == true && item?.kind == Kind.SERIES && episode.isNotEmpty()) introJob = viewModelScope.launch {
            runCatching { source(p).intro(episode) }.onFailure { Log.i("IptvVod", "No intro markers: $it") }.getOrNull()?.let { intro.value = url to it }
        }
        stayedOn = null
        playing = item?.takeIf { it.kind == Kind.SERIES }?.let { Triple(url, it, episode) }
        if (item == null) return
        p?.let { c.watchProgress.start(it.id, item.kind, item.id, episode, url) }
        val key = heightKey(item)
        learn = viewModelScope.launch {
            // Only while this stream is still the one playing: a live channel tuned after a failed start mustn't count.
            val h = player.formats.takeWhile { player.playingUrl.value == url }.firstOrNull { f -> f.height != null }?.height ?: return@launch
            if (learnedHeights.value[key] != h) { heightPrefs.edit().putInt(key, h).apply(); learnedHeights.value = learnedHeights.value + (key to h) }
        }
    }

    companion object {
        const val ROW_LIMIT = 30
        const val GRID_LIMIT = 600
        /** The Continue watching pseudo-category (not a row in the category table). */
        const val CONTINUE_ID = -2L
        const val TRENDING_ID = -3L
        /** The Favourites pseudo-category of the category list (the rows view has its own Favourites row). */
        const val FAVOURITES_ID = -4L
        /** What was hidden title by title; last in the category list, never a row. */
        const val HIDDEN_ID = -5L
        fun genreCategory(genre: Int) = -(1000L + genre)
    }
}

/** Without the titles tagged as adult while Hide Adult Content is on (their categories are already left out). */
private fun List<VodItem>.untagged(): List<VodItem> =
    if (dev.blune.tellie.data.parental.AdultFilter.hide.value) filterNot { dev.blune.tellie.data.parental.AdultFilter.isAdultTitle(it.name) } else this

/** Without adult titles while Hide Adult Content is on: by tag, or by their category's name (any playlist). */
private suspend fun List<VodItem>.noAdult(c: dev.blune.tellie.AppContainer): List<VodItem> {
    val f = dev.blune.tellie.data.parental.AdultFilter
    if (!f.hide.value) return this
    val adultCategories = map { it.providerId }.distinct().flatMap { c.db.categoryDao().allKinds(it) }.filter { f.isAdultCategory(it.name) }.map { it.id }.toSet()
    return filterNot { it.categoryId in adultCategories || f.isAdultTitle(it.name) }
}

private val BRACKET_YEAR = Regex("""\((19|20)\d{2}\)""")

/** The year the playlist gave, or failing that the one in brackets in the name ("Name (2025) (US)"): many playlists leave the year field empty. */
fun titleYear(year: Int?, name: String): Int? =
    year?.takeIf { it > 0 } ?: BRACKET_YEAR.find(name)?.value?.substring(1, 5)?.toInt()

/** The film and series category list: Favourites first (when there are any), Continue watching, TMDB's lists, then the playlist's own. */
internal fun vodCategoryOrder(favourites: RailCategory, own: List<RailCategory>, added: List<RailCategory>): List<RailCategory> {
    val lead = own.takeWhile { it.category.id == VodViewModel.CONTINUE_ID }
    return listOfNotNull(favourites.takeIf { it.count > 0 }) + lead + added + own.drop(lead.size)
}
