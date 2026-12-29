package dev.blune.tellie.data.repo

import androidx.room.withTransaction
import dev.blune.tellie.data.db.ChannelFromProvider
import dev.blune.tellie.data.db.MovieFromProvider
import dev.blune.tellie.data.db.SeriesFromProvider
import dev.blune.tellie.data.catalogue.detectCountry
import dev.blune.tellie.data.catalogue.cleanTitle
import dev.blune.tellie.data.catalogue.parseStripList
import dev.blune.tellie.data.catalogue.matchesLanguage
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.CategoryEntity
import dev.blune.tellie.data.db.MovieEntity
import dev.blune.tellie.data.db.SeriesEntity
import dev.blune.tellie.data.db.insertRows
import dev.blune.tellie.data.model.Category
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.source.CategoryTitles
import dev.blune.tellie.data.source.LibraryPage
import dev.blune.tellie.data.source.PlaylistSource
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope

data class SyncResult(
    val categories: Int,
    val channels: Int,
    val movies: Int,
    val series: Int,
    val newlyHidden: Int,
    /** Malformed source entries skipped (spec §7). */
    val skipped: Int = 0,
    /** A channel was added, changed or removed, so the guide has to be matched again. */
    val channelsChanged: Boolean = true,
) {
    fun summary() = "$categories categories, $channels channels, $movies movies, $series series, $newlyHidden hidden, $skipped skipped."
}

/** Where a sync is, for the loading screen; only what the importer knows ([total] null = not known yet). */
sealed interface SyncStage {
    data object Connecting : SyncStage
    data class Loading(val kind: Kind, val done: Int? = null, val total: Int? = null) : SyncStage
    /** [items] null: this playlist doesn't load that kind. */
    data class Loaded(val kind: Kind, val items: Int?) : SyncStage
}

/**
 * Writes a source's catalogue into Room (spec §4.2/§4.3): upsert by (providerId, remoteId), keep user
 * fields, delete what disappeared (with its favourites/progress), hide new categories matching a hide rule.
 * Everything is fetched before any write, so a network failure leaves the cached catalogue untouched.
 */
class CatalogueSync(
    private val db: AppDatabase,
    private val now: () -> Long = System::currentTimeMillis,
    /** "Match TV language": the language new categories must have to start shown, or null when off. */
    private val keepLanguage: suspend () -> String? = { null },
    /** Settings › Channels › Merge channels and Merge across, read at the end of each live sync. */
    private val mergeOptions: suspend () -> MergeOptions = { MergeOptions(on = false, across = false) },
) {
    companion object {
        /** remoteId of the synthetic per-kind category for items with no (known) category. */
        const val UNCATEGORISED = ""
    }


    /**
     * Kinds are fetched and written one after another to bound peak memory on low-RAM TV boxes.
     * Each kind is fully fetched before its transaction, so a failure keeps that kind's cached data.
     */
    /**
     * A kind [loads] says no to isn't fetched; it syncs as empty, which removes what was there. [loads] is asked again
     * at the end, so a kind switched off while this sync runs (before, during or after its turn) is removed too.
     */
    /** [since] (epoch ms): media servers fetch only what changed since then, per library, when nothing was removed there. */
    suspend fun sync(providerId: Long, source: PlaylistSource, loads: suspend (Kind) -> Boolean = { true }, onProgress: (String) -> Unit = {},
                     onKind: (Kind) -> Unit = {}, since: Long? = null, onStage: (SyncStage) -> Unit = {}): SyncResult {
        // The first answer from the provider (its categories; an M3U's whole file) is the connection.
        var connected = false
        onStage(SyncStage.Connecting)
        suspend fun kind(k: Kind, categories: suspend () -> List<Category>, fetch: suspend (List<Category>) -> KindResult): KindResult {
            onKind(k)
            if (!loads(k)) { clear(providerId, k); onStage(SyncStage.Loaded(k, null)); return KindResult(0, 0, 0) }
            if (connected) onStage(SyncStage.Loading(k))
            val cats = categories()
            if (!connected) { connected = true; onStage(SyncStage.Loading(k)) }
            return fetch(cats).also { onStage(SyncStage.Loaded(k, it.items)) }
        }
        // English like the rest of the sync steps; counts tick per page / write chunk so a long sync visibly moves.
        fun n(i: Int) = "%,d".format(i)
        fun step(k: Kind, what: String, done: Int, total: Int?, savedSoFar: String) {
            onStage(SyncStage.Loading(k, done, total))
            onProgress("$what… ${n(done)}" + (total?.let { " of ${n(it)}" } ?: "") + (if (savedSoFar.isEmpty()) "" else " · $savedSoFar saved"))
        }
        onProgress("Downloading channels…")
        val live = kind(Kind.LIVE, source::liveCategories) { cats -> syncLive(providerId, cats, source.liveChannels()) { d, t -> step(Kind.LIVE, "Saving channels", d, t, "") } }
        val liveSaved = if (live.items > 0) "${n(live.items)} channels" else ""
        onProgress("Downloading movies…" + if (liveSaved.isEmpty()) "" else " · $liveSaved saved")
        val vod = kind(Kind.MOVIE, source::vodCategories) { cats ->
            val lib = byLibrary(cats, { db.movieDao().byCategory(providerId) }, since, { it.remoteId }, { d, t -> step(Kind.MOVIE, "Downloading movies", d, t, liveSaved) }) { c, s, f -> source.moviesIn(c, s, f) }
            val strip = titleStrip(providerId) // read once: asking for each title took most of a big playlist's update
            syncMovies(providerId, cats, (lib?.items ?: source.movies()).map { it.copy(name = cleanTitle(it.name, strip)) }, keepAll(source, cats, lib?.keep)) { d, t -> step(Kind.MOVIE, "Saving movies", d, t, liveSaved) }
        }
        val vodSaved = listOf(liveSaved, if (vod.items > 0) "${n(vod.items)} movies" else "").filter { it.isNotEmpty() }.joinToString(", ")
        onProgress("Downloading series…" + if (vodSaved.isEmpty()) "" else " · $vodSaved saved")
        val ser = kind(Kind.SERIES, source::seriesCategories) { cats ->
            val lib = byLibrary(cats, { db.seriesDao().byCategory(providerId) }, since, { it.remoteId }, { d, t -> step(Kind.SERIES, "Downloading series", d, t, vodSaved) }) { c, s, f -> source.seriesIn(c, s, f) }
            val strip = titleStrip(providerId) // once, as for films
            syncSeries(providerId, cats, (lib?.items ?: source.series()).map { it.copy(name = cleanTitle(it.name, strip)) }, keepAll(source, cats, lib?.keep)) { d, t -> step(Kind.SERIES, "Saving series", d, t, vodSaved) }
        }
        Kind.entries.forEach { if (!loads(it)) clear(providerId, it) } // switched off mid-sync; cheap when already empty
        return SyncResult(
            categories = live.categories + vod.categories + ser.categories,
            channels = live.items, movies = vod.items, series = ser.items,
            newlyHidden = live.newlyHidden + vod.newlyHidden + ser.newlyHidden,
            skipped = source.skipped(),
            channelsChanged = live.changed,
        )
    }

    /** Categories whose stored titles survive this sync: the media-server libraries that sent only changes, or, for a first-pages-only source (Stalker), all of them. */
    private fun keepAll(source: PlaylistSource, cats: List<Category>, libraries: Set<String>?): Set<String> =
        if (source.firstPagesOnly) cats.mapTo(HashSet<String>()) { it.remoteId } + UNCATEGORISED else libraries.orEmpty()

    /**
     * Adds the titles [completeCategory][PlaylistSource.completeCategory] fetched to what is stored: new ones are saved, known ones get the
     * provider's columns, nothing is deleted. Categories the titles name that are not stored yet (series inside a movie list) are made.
     */
    suspend fun addTitles(providerId: Long, titles: CategoryTitles) {
        val t = now()
        if (titles.movies.isNotEmpty()) {
            val catIds = db.categoryDao().byRemoteIds(providerId, Kind.MOVIE).associate { it.remoteId to it.id }
            val dao = db.movieDao()
            val strip = titleStrip(providerId)
            val unique = titles.movies.distinctBy { it.remoteId }.map { it.copy(name = cleanTitle(it.name, strip)) }
            val have = unique.chunked(SQL_DELETE_CHUNK).flatMap { dao.idsFor(providerId, it.map { m -> m.remoteId }) }.associate { it.remoteId to it.id }
            val fresh = ArrayList<MovieEntity>(); val changed = ArrayList<MovieFromProvider>()
            unique.forEach { m ->
                val catId = catIds[m.categoryRemoteId] ?: catIds[UNCATEGORISED]
                val id = have[m.remoteId]
                if (id == null) fresh += MovieEntity(providerId = providerId, categoryId = catId, remoteId = m.remoteId, name = m.name,
                    poster = m.poster, year = m.year, rating = m.rating, streamUrl = m.streamUrl, addedAt = m.added ?: t)
                else if (m.added != null) changed += MovieFromProvider(id, m.name, m.poster, m.year, m.rating, m.streamUrl, catId, m.added)
            }
            fresh.chunked(WRITE_CHUNK).forEach { dao.upsert(it) }
            changed.chunked(WRITE_CHUNK).forEach { dao.updateFromProvider(it) }
        }
        if (titles.series.isNotEmpty()) {
            val stored = db.categoryDao().byRemoteIds(providerId, Kind.SERIES)
            val missing = titles.seriesCategories.filter { n -> stored.none { it.remoteId == n.remoteId } }
            if (missing.isNotEmpty()) db.withTransaction { syncCategories(providerId, Kind.SERIES, stored.map { Category(it.remoteId, it.name, Kind.SERIES) } + missing) }
            val catIds = db.categoryDao().byRemoteIds(providerId, Kind.SERIES).associate { it.remoteId to it.id }
            val dao = db.seriesDao()
            val strip = titleStrip(providerId)
            val unique = titles.series.distinctBy { it.remoteId }.map { it.copy(name = cleanTitle(it.name, strip)) }
            val have = unique.chunked(SQL_DELETE_CHUNK).flatMap { dao.idsFor(providerId, it.map { s -> s.remoteId }) }.associate { it.remoteId to it.id }
            val fresh = ArrayList<SeriesEntity>(); val changed = ArrayList<SeriesFromProvider>()
            unique.forEach { s ->
                val catId = catIds[s.categoryRemoteId] ?: catIds[UNCATEGORISED]
                val id = have[s.remoteId]
                if (id == null) fresh += SeriesEntity(providerId = providerId, categoryId = catId, remoteId = s.remoteId, name = s.name,
                    poster = s.poster, year = s.year, rating = s.rating, addedAt = s.added ?: t)
                else if (s.added != null) changed += SeriesFromProvider(id, s.name, s.poster, s.year, s.rating, catId, s.added)
            }
            fresh.chunked(WRITE_CHUNK).forEach { dao.upsert(it) }
            changed.chunked(WRITE_CHUNK).forEach { dao.updateFromProvider(it) }
        }
    }

    /** The playlist's words to remove from channel names come out of film and series titles too. */
    private suspend fun titleStrip(providerId: Long) = parseStripList(db.providerDao().get(providerId)?.nameStrip.orEmpty())

    /** Removes one kind of [providerId]'s catalogue (with its favourites/progress) without fetching anything. */
    suspend fun clear(providerId: Long, kind: Kind) {
        when (kind) {
            Kind.LIVE -> syncLive(providerId, emptyList(), emptyList())
            Kind.MOVIE -> syncMovies(providerId, emptyList(), emptyList())
            Kind.SERIES -> syncSeries(providerId, emptyList(), emptyList())
        }
    }

    /** Items with no category, or one the provider didn't list, go to a synthetic "Uncategorised" category. */
    private fun withUncategorised(cats: List<Category>, kind: Kind, itemCats: Sequence<String?>): Pair<List<Category>, (String?) -> String> {
        val known = cats.mapTo(HashSet()) { it.remoteId }
        val resolve = { r: String? -> if (r != null && r in known) r else UNCATEGORISED }
        val needed = itemCats.any { it == null || it !in known }
        return (if (needed) cats + Category(UNCATEGORISED, "Uncategorised", kind) else cats) to resolve
    }

    private data class KindResult(val categories: Int, val items: Int, val newlyHidden: Int, val changed: Boolean = false)
    private class Library<T>(val items: List<T>, val keep: Set<String>)

    /**
     * A media server's titles library by library (null when [cats] is empty or the source can't). With [since], a library
     * whose new titles plus the ones stored add up to its total had nothing removed: only its changes come back and its stored
     * titles stay ([Library.keep]); otherwise it's fetched whole. [progress] gets (titles so far, total when every library told).
     */
    private suspend fun <T> byLibrary(cats: List<Category>, stored: suspend () -> List<dev.blune.tellie.data.db.CategoryItem>, since: Long?,
        id: (T) -> String, progress: (Int, Int?) -> Unit, fetch: suspend (String, Long?, (Int, Int?) -> Unit) -> LibraryPage<T>?): Library<T>? = coroutineScope {
        if (cats.isEmpty()) return@coroutineScope null
        val have = if (since == null) emptyMap() else stored().groupBy({ it.cat }, { it.remoteId }).mapValues { it.value.toHashSet() }
        val counts = java.util.concurrent.ConcurrentHashMap<String, Pair<Int, Int?>>()
        fun report(c: String): (Int, Int?) -> Unit = { done, total ->
            counts[c] = done to total
            val v = counts.values.toList()
            progress(v.sumOf { it.first }, if (v.size == cats.size && v.all { it.second != null }) v.sumOf { it.second!! } else null)
        }
        val libs = cats.map { c -> async {
            val p = fetch(c.remoteId, since, report(c.remoteId)) ?: return@async null
            val mine = have[c.remoteId].orEmpty()
            when {
                !p.changesOnly -> Library(p.items, emptySet())
                mine.size + p.items.count { id(it) !in mine } == p.total -> Library(p.items, setOf(c.remoteId))
                else -> Library(fetch(c.remoteId, null, report(c.remoteId))!!.items, emptySet()) // something was removed: the whole library
            }
        } }.awaitAll()
        if (libs.any { it == null }) null else Library(libs.flatMap { it!!.items }, libs.flatMapTo(HashSet()) { it!!.keep })
    }
    private data class CatResult(val idByRemote: Map<String, Long>, val newlyHidden: Int)

    private suspend fun syncCategories(providerId: Long, kind: Kind, incoming: List<Category>): CatResult {
        val dao = db.categoryDao()
        val hideRules = db.ruleDao().hideRules(providerId, kind).mapNotNull {
            runCatching { Regex(it.regex, RegexOption.IGNORE_CASE) }.getOrNull()
        }
        val existing = dao.byRemoteIds(providerId, kind).associateBy { it.remoteId }
        val language = keepLanguage()
        // Nothing is new on a first download.
        val hideNew = existing.isNotEmpty() && db.providerDao().get(providerId)?.hideNewCategories == true
        var nextOrder = (existing.values.maxOfOrNull { it.sortOrder } ?: -1) + 1
        var newlyHidden = 0
        val unique = incoming.distinctBy { it.remoteId }
        val rows = unique.map { c ->
            existing[c.remoteId]?.let { e ->
                val country = detectCountry(c.name)
                // Newly detected as another language (a country added to the list, a renamed category): hide it like a new one.
                // A category whose detection didn't change keeps the user's own Shown/Hidden choice.
                val nowForeign = language != null && country != e.country && !e.hidden && matchesLanguage(e.country, language) && !matchesLanguage(country, language)
                if (nowForeign) newlyHidden++
                e.copy(name = c.name, country = country, hidden = e.hidden || nowForeign)
            } ?: run {
                val country = detectCountry(c.name)
                val hidden = hideNew || hideRules.any { it.containsMatchIn(c.name) } || (language != null && !matchesLanguage(country, language))
                if (hidden) newlyHidden++
                CategoryEntity(providerId = providerId, kind = kind, remoteId = c.remoteId, name = c.name,
                    sortOrder = nextOrder++, hidden = hidden, country = country)
            }
        }
        dao.upsert(rows)
        dao.deleteMissing(providerId, kind, unique.map { it.remoteId })
        return CatResult(dao.byRemoteIds(providerId, kind).associate { it.remoteId to it.id }, newlyHidden)
    }

    /** The provider's items by id, the first of each. */
    private fun <T : Any> byId(items: List<T>, id: (T) -> String) = LinkedHashMap<String, T>(items.size * 4 / 3 + 1).also { m -> items.forEach { m.putIfAbsent(id(it), it) } }

    /**
     * Every stored row, a page at a time: the old list is never in memory beside the new one, and Android runs a big query
     * again for every 2 MB read of it.
     */
    private suspend fun <S> eachStored(page: suspend (Long, Int) -> List<S>, id: (S) -> Long, each: (S) -> Unit) {
        var after = 0L
        while (true) {
            val l = page(after, PAGE)
            l.forEach(each)
            if (l.size < PAGE) return
            after = id(l.last())
        }
    }

    private suspend fun <T> insertNew(table: String, columns: List<String>, items: Collection<T>, saved: (Int) -> Unit, row: (T) -> Array<Any?>) {
        var done = 0
        for (l in items.asSequence().chunked(INSERT_CHUNK)) { db.insertRows(table, columns, l.map(row)); done += l.size; saved(done) }
    }

    // No transaction around a whole kind (46k channels, 185k movies): new rows go in chunks, rows the provider changed
    // get a provider-columns-only update, unchanged rows aren't written at all, so user writes never wait long.
    // [incoming] loses each item found stored; what's left is new.
    private suspend fun syncLive(providerId: Long, cats: List<Category>, channels: List<dev.blune.tellie.data.model.Channel>, saved: (Int, Int) -> Unit = { _, _ -> }): KindResult {
        val incoming = byId(channels) { it.remoteId }
        val total = incoming.size
        val (allCats, resolve) = withUncategorised(cats, Kind.LIVE, incoming.values.asSequence().map { it.categoryRemoteId })
        val c = db.withTransaction { syncCategories(providerId, Kind.LIVE, allCats) }
        val dao = db.channelDao()
        val changed = ArrayList<ChannelFromProvider>(); val gone = ArrayList<Long>()
        eachStored({ after, n -> dao.stored(providerId, after, n) }, { it.row.id }) { (remoteId, old) ->
            val ch = incoming.remove(remoteId)
            if (ch == null) gone += old.id
            else {
                val n = ChannelFromProvider(old.id, ch.name, ch.logo, ch.number, ch.tvgId, ch.streamUrl, c.idByRemote[resolve(ch.categoryRemoteId)],
                    ch.drm?.type, ch.drm?.key, ch.archiveDays, ch.catchupSource)
                if (n != old) changed += n
            }
        }
        val fresh = incoming.size; val writes = fresh + changed.size
        insertNew("channel", listOf("providerId", "categoryId", "remoteId", "name", "logo", "number", "tvgId", "streamUrl", "drmType", "drmKey", "archiveDays", "catchupSource", "hidden"),
            incoming.values, { saved(it, writes) }) { ch ->
            arrayOf(providerId, c.idByRemote[resolve(ch.categoryRemoteId)], ch.remoteId, ch.name, ch.logo, ch.number, ch.tvgId, ch.streamUrl, ch.drm?.type, ch.drm?.key, ch.archiveDays, ch.catchupSource, 0)
        }
        changed.chunked(WRITE_CHUNK).forEachIndexed { i, it -> dao.updateFromProvider(it); saved(fresh + minOf((i + 1) * WRITE_CHUNK, changed.size), writes) }
        gone.chunked(SQL_DELETE_CHUNK).forEach { ids ->
            db.withTransaction { dao.unmergeFrom(ids); dao.deleteIds(ids); db.favouriteDao().deleteForItems(providerId, Kind.LIVE, ids) }
        }
        ChannelMerge.applyAuto(db, providerId, mergeOptions()) // new duplicates join, gone ones leave
        return KindResult(c.idByRemote.size, total, c.newlyHidden, changed = writes + gone.size > 0)
    }

    /** [keepCats]: categories whose stored titles not in [movies] stay (only their changes were fetched). */
    private suspend fun syncMovies(providerId: Long, cats: List<Category>, movies: List<dev.blune.tellie.data.model.Movie>, keepCats: Set<String> = emptySet(),
                                   saved: (Int, Int) -> Unit = { _, _ -> }): KindResult {
        val incoming = byId(movies) { it.remoteId }
        val total = incoming.size
        val (allCats, resolve) = withUncategorised(cats, Kind.MOVIE, incoming.values.asSequence().map { it.categoryRemoteId })
        val c = db.withTransaction { syncCategories(providerId, Kind.MOVIE, allCats) }
        val dao = db.movieDao()
        val t = now()
        val keepIds = keepCats.mapNotNullTo(HashSet()) { c.idByRemote[it] }
        val changed = ArrayList<MovieFromProvider>(); val gone = ArrayList<Long>(); var kept = 0
        eachStored({ after, n -> dao.stored(providerId, after, n) }, { it.row.id }) { (remoteId, old) ->
            val m = incoming.remove(remoteId)
            if (m == null) { if (old.categoryId in keepIds) kept++ else gone += old.id }
            // The provider's date replaces when the app first saw it (all items of a fresh install share that).
            else MovieFromProvider(old.id, m.name, m.poster, m.year, m.rating, m.streamUrl, c.idByRemote[resolve(m.categoryRemoteId)], m.added ?: old.addedAt).let { n -> if (n != old) changed += n }
        }
        val fresh = incoming.size; val writes = fresh + changed.size
        insertNew("movie", listOf("providerId", "categoryId", "remoteId", "name", "poster", "year", "rating", "streamUrl", "addedAt"), incoming.values, { saved(it, writes) }) { m ->
            arrayOf(providerId, c.idByRemote[resolve(m.categoryRemoteId)], m.remoteId, m.name, m.poster, m.year, m.rating, m.streamUrl, m.added ?: t)
        }
        changed.chunked(WRITE_CHUNK).forEachIndexed { i, it -> dao.updateFromProvider(it); saved(fresh + minOf((i + 1) * WRITE_CHUNK, changed.size), writes) }
        gone.chunked(SQL_DELETE_CHUNK).forEach { ids ->
            db.withTransaction {
                dao.deleteIds(ids)
                db.favouriteDao().deleteForItems(providerId, Kind.MOVIE, ids)
                db.progressDao().deleteForItems(providerId, Kind.MOVIE, ids)
            }
        }
        return KindResult(c.idByRemote.size, total + kept, c.newlyHidden)
    }

    private suspend fun syncSeries(providerId: Long, cats: List<Category>, series: List<dev.blune.tellie.data.model.Series>, keepCats: Set<String> = emptySet(),
                                   saved: (Int, Int) -> Unit = { _, _ -> }): KindResult {
        val incoming = byId(series) { it.remoteId }
        val total = incoming.size
        val (allCats, resolve) = withUncategorised(cats, Kind.SERIES, incoming.values.asSequence().map { it.categoryRemoteId })
        val c = db.withTransaction { syncCategories(providerId, Kind.SERIES, allCats) }
        val dao = db.seriesDao()
        val t = now()
        val keepIds = keepCats.mapNotNullTo(HashSet()) { c.idByRemote[it] }
        val changed = ArrayList<SeriesFromProvider>(); val gone = ArrayList<Long>(); var kept = 0
        eachStored({ after, n -> dao.stored(providerId, after, n) }, { it.row.id }) { (remoteId, old) ->
            val s = incoming.remove(remoteId)
            if (s == null) { if (old.categoryId in keepIds) kept++ else gone += old.id }
            else SeriesFromProvider(old.id, s.name, s.poster, s.year, s.rating, c.idByRemote[resolve(s.categoryRemoteId)], s.added ?: old.addedAt).let { n -> if (n != old) changed += n }
        }
        val fresh = incoming.size; val writes = fresh + changed.size
        insertNew("series", listOf("providerId", "categoryId", "remoteId", "name", "poster", "year", "rating", "addedAt"), incoming.values, { saved(it, writes) }) { s ->
            arrayOf(providerId, c.idByRemote[resolve(s.categoryRemoteId)], s.remoteId, s.name, s.poster, s.year, s.rating, s.added ?: t)
        }
        changed.chunked(WRITE_CHUNK).forEachIndexed { i, it -> dao.updateFromProvider(it); saved(fresh + minOf((i + 1) * WRITE_CHUNK, changed.size), writes) }
        gone.chunked(SQL_DELETE_CHUNK).forEach { ids ->
            db.withTransaction {
                dao.deleteIds(ids)
                db.favouriteDao().deleteForItems(providerId, Kind.SERIES, ids)
                db.progressDao().deleteForItems(providerId, Kind.SERIES, ids) // series progress rows are keyed by the series id
            }
        }
        return KindResult(c.idByRemote.size, total + kept, c.newlyHidden)
    }
}

private const val WRITE_CHUNK = 2_000
/** About half a second's writing on a TV box; each commit costs as much as a few thousand rows. */
private const val INSERT_CHUNK = 10_000
private const val PAGE = 2_000
private const val SQL_DELETE_CHUNK = 900 // SQLite's bound-variable limit
