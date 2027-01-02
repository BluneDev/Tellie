package dev.blune.tellie.data.tmdb

import android.util.Log
import java.io.IOException
import java.net.URLEncoder
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import okhttp3.Request
import dev.blune.tellie.data.catalogue.CastMember
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.TmdbEntity
import dev.blune.tellie.data.db.VodName
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.parental.AdultFilter
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.SettingsRepository

private const val TAG = "Tmdb"
private const val BASE = "https://api.themoviedb.org/3/"
private const val STALE_MS = 30L * 24 * 3600 * 1000
private const val TRENDING_MS = 6L * 3600 * 1000
private const val GAP_MS = 250L
/** Screens showing genres read them again after this many new ones. */
private const val PER_STEP = 50

class TmdbException(message: String, val badKey: Boolean = false) : IOException(message)

/**
 * TMDB scores, genre categories and Trending, all off until the user puts in their own key. Titles are looked up a few a second in the
 * background and remembered by title, so a playlist is only asked about once.
 */
class TmdbRepository(private val db: AppDatabase, private val settings: SettingsRepository, private val http: OkHttpClient, private val scope: CoroutineScope,
                     private val base: String = BASE) {
    private data class Id(val kind: Kind, val title: String, val year: Int)

    private val known = ConcurrentHashMap<Id, TmdbEntity>()
    private val loading = Mutex()
    private var loaded = false
    private val trending = ConcurrentHashMap<Kind, Pair<Long, List<TmdbEntry>>>()
    private val casts = ConcurrentHashMap<Id, List<CastMember>>()
    private val videos = ConcurrentHashMap<Id, String>() // "" = none; for this run only
    private var work: Job? = null
    private var badKey: String? = null

    /** Counts up as more becomes known. */
    val version = MutableStateFlow(0)
    /** True once TMDB has refused the key in use. */
    val refused = MutableStateFlow(false)

    suspend fun load() = loading.withLock {
        if (!loaded) { db.tmdbDao().all().forEach { known[Id(it.kind, it.title, it.year)] = it }; loaded = true; version.update { it + 1 } }
    }

    private fun identify(kind: Kind, name: String, year: Int?): Pair<String, Id> {
        val (title, y) = cleanTitle(name, year)
        return title to Id(kind, titleKey(title), y ?: 0)
    }

    private fun entry(kind: Kind, name: String, year: Int?) = known[identify(kind, name, year).second]

    /** The TMDB score out of ten, or null when none is known. */
    fun score(kind: Kind, name: String, year: Int?): Double? = entry(kind, name, year)?.takeIf { it.tmdbId > 0 && it.rating > 0 }?.rating
    fun genres(kind: Kind, name: String, year: Int?): List<Int> = entry(kind, name, year)?.genres?.split(',')?.mapNotNull { it.toIntOrNull() }.orEmpty()

    private fun fresh(id: Id) = known[id]?.let { System.currentTimeMillis() - it.checkedAt < STALE_MS } == true
    private fun wanted(s: AppSettings) = s.tmdbKey.isNotEmpty() && (s.tmdbRatings || s.tmdbGenres) && s.tmdbKey != badKey

    /** Looks one title up now, for its own page, if it is not known already. */
    suspend fun lookUp(kind: Kind, name: String, year: Int?) {
        val s = settings.settings.first()
        if (!wanted(s)) return
        load()
        val (query, id) = identify(kind, name, year)
        if (id.title.isEmpty() || fresh(id)) return
        try { fetch(s.tmdbKey, query, id); version.update { it + 1 } }
        catch (e: TmdbException) { if (e.badKey) refuse(s.tmdbKey) }
        catch (e: CancellationException) { throw e }
        catch (e: Exception) { Log.w(TAG, "Not looked up: $e") }
    }

    private fun refuse(key: String) { badKey = key; refused.value = true }

    private suspend fun get(key: String, path: String): String = withContext(Dispatchers.IO) {
        // A short key goes in the address; the long "read access token" goes in a header.
        val token = key.length > 40
        val request = Request.Builder().url(base + path + if (token) "" else "&api_key=" + URLEncoder.encode(key, "UTF-8"))
        if (token) request.header("Authorization", "Bearer $key")
        http.newCall(request.build()).execute().use { r ->
            if (r.code == 401) throw TmdbException("TMDB did not accept the key.", badKey = true)
            if (!r.isSuccessful) throw TmdbException("TMDB answered ${r.code}.")
            r.body!!.string()
        }
    }

    private suspend fun search(key: String, kind: Kind, query: String) =
        parseTmdb(get(key, "search/${if (kind == Kind.SERIES) "tv" else "movie"}?include_adult=false&query=" + URLEncoder.encode(query, "UTF-8")))

    private suspend fun fetch(key: String, query: String, id: Id) {
        val best = bestMatch(search(key, id.kind, query), query, id.year.takeIf { it > 0 })
        // A score nobody has voted for is no score.
        val row = TmdbEntity(id.kind, id.title, id.year, best?.id ?: 0, best?.takeIf { it.votes > 0 }?.rating ?: 0.0,
            best?.genres.orEmpty().joinToString(","), System.currentTimeMillis())
        db.tmdbDao().upsert(row)
        known[id] = row
    }

    /** Starts looking up what is not known yet in the playlists [ids], unless that is already going on. */
    @Synchronized
    fun kick(ids: List<Long>) {
        if (ids.isEmpty() || work?.isActive == true) return
        work = scope.launch {
            try { run(ids) } catch (e: CancellationException) { throw e } catch (e: Exception) { Log.w(TAG, "Looking up stopped", e) }
        }
    }

    private suspend fun run(ids: List<Long>) {
        val s = settings.settings.first()
        if (!wanted(s)) return
        load()
        val films = lookable(db.tmdbDao().films(ids))
        val series = lookable(db.tmdbDao().series(ids))
        // A film and a series in turn, so that neither page waits for the whole of the other.
        val pending = LinkedHashMap<Id, String>()
        for (i in 0 until maxOf(films.size, series.size))
            for ((kind, list) in listOf(Kind.MOVIE to films, Kind.SERIES to series)) {
                val row = list.getOrNull(i) ?: continue
                val (query, id) = identify(kind, row.name, row.year)
                if (id.title.isNotEmpty() && !fresh(id)) pending.putIfAbsent(id, query)
            }
        var saved = 0
        var failures = 0
        for ((id, query) in pending) {
            val now = settings.settings.first()
            if (!wanted(now) || now.tmdbKey != s.tmdbKey) break
            try {
                fetch(s.tmdbKey, query, id)
                failures = 0
                if (++saved % PER_STEP == 0) version.update { it + 1 }
            } catch (e: TmdbException) {
                if (e.badKey) { refuse(s.tmdbKey); break }
                if (++failures > 5) break
                delay(5000)
            } catch (e: IOException) {
                if (++failures > 5) break // offline: the next visit starts again
                delay(5000)
            }
            delay(GAP_MS)
        }
        if (saved % PER_STEP != 0) version.update { it + 1 }
    }

    /** Nothing from a locked or adult category: its name is not sent anywhere. (Hidden ones are left out by the query.) */
    private fun lookable(rows: List<VodName>) = rows.filterNot { it.locked || AdultFilter.isAdultTitle(it.name) || AdultFilter.isAdultCategory(it.category.orEmpty()) }

    /** The name of film or series [id] as far as TMDB may be told it: null when it is in a hidden, locked or adult category. */
    suspend fun nameToSend(id: Long, kind: Kind = Kind.MOVIE): String? =
        (if (kind == Kind.SERIES) db.tmdbDao().show(id) else db.tmdbDao().film(id))?.let { lookable(listOf(it)).firstOrNull()?.name }

    /** Who is in a film, from TMDB; empty with no key, with Cast Photos off, or without a certain match. */
    suspend fun cast(name: String, year: Int?): List<CastMember> {
        val s = settings.settings.first()
        val key = s.tmdbKey
        if (!s.tmdbCast || key.isEmpty() || key == badKey) return emptyList()
        val (query, id) = identify(Kind.MOVIE, name, year)
        if (id.title.isEmpty()) return emptyList()
        casts[id]?.let { return it }
        return try {
            val best = bestMatch(search(key, Kind.MOVIE, query), query, id.year.takeIf { it > 0 })
            val people = if (best == null) emptyList() else parseCredits(get(key, "movie/${best.id}/credits?language=en-US"))
            people.also { casts[id] = it }
        } catch (e: TmdbException) {
            if (e.badKey) refuse(key)
            emptyList()
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Log.w(TAG, "No cast: $e")
            emptyList()
        }
    }

    /** TMDB's trailer for a film or series, as a YouTube address; null with no key, or without a certain match. */
    suspend fun trailer(kind: Kind, name: String, year: Int?): String? {
        val key = settings.settings.first().tmdbKey
        if (key.isEmpty() || key == badKey || AdultFilter.isAdultTitle(name)) return null
        val (query, id) = identify(kind, name, year)
        if (id.title.isEmpty()) return null
        videos[id]?.let { return it.ifEmpty { null } }
        return try {
            val best = bestMatch(search(key, kind, query), query, id.year.takeIf { it > 0 })
            val url = best?.let { parseVideos(get(key, "${if (kind == Kind.SERIES) "tv" else "movie"}/${it.id}/videos?language=en-US")) }
            videos[id] = url.orEmpty()
            url
        } catch (e: TmdbException) {
            if (e.badKey) refuse(key)
            null
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Log.w(TAG, "No trailer: $e")
            null
        }
    }

    /** This week's most popular on TMDB, most popular first; empty when it cannot be had. */
    suspend fun trending(kind: Kind): List<TmdbEntry> {
        val key = settings.settings.first().tmdbKey
        if (key.isEmpty() || key == badKey) return emptyList()
        trending[kind]?.let { (at, list) -> if (System.currentTimeMillis() - at < TRENDING_MS) return list }
        return try {
            val list = (1..3).flatMap { page -> parseTmdb(get(key, "trending/${if (kind == Kind.SERIES) "tv" else "movie"}/week?page=$page")) }
            trending[kind] = System.currentTimeMillis() to list
            list
        } catch (e: TmdbException) {
            if (e.badKey) refuse(key)
            emptyList()
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Log.w(TAG, "No trending list: $e")
            emptyList()
        }
    }

    /** A new key: what was refused and what was trending are asked again. */
    fun keyChanged() { badKey = null; refused.value = false; trending.clear(); casts.clear(); videos.clear() }
}
