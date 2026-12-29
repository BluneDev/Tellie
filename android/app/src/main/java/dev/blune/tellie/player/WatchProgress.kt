package dev.blune.tellie.player

import androidx.media3.common.C
import androidx.media3.common.Player
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import dev.blune.tellie.data.db.ProgressDao
import dev.blune.tellie.data.db.ProgressEntity
import dev.blune.tellie.data.model.Episode
import dev.blune.tellie.data.model.Kind

/** Under this, a start isn't worth remembering (and doesn't overwrite what was saved before). */
const val MIN_PROGRESS_MS = 30_000L

/** Played to the end: 95 % in, or under 2 minutes (the credits) left. */
fun isWatched(positionMs: Long, durationMs: Long) =
    durationMs > 0 && (positionMs >= durationMs * 95 / 100 || durationMs - positionMs < 120_000)

/** Where a movie with [row] starts: where it was left, or the start if never played or watched. */
fun resumeAt(row: ProgressEntity?): Long = row?.takeIf { !it.completed }?.positionMs ?: 0

/**
 * Whether a title belongs on Continue watching, going by [newest], its latest progress row: a movie left part-way, or a series
 * with an episode in progress or one watched in the last 30 days. A row back at the start and not watched means it was taken off.
 */
fun inContinueWatching(newest: ProgressEntity, now: Long = System.currentTimeMillis()): Boolean =
    if (newest.completed) newest.kind == Kind.SERIES && newest.updatedAt > now - 30L * 24 * 3600_000
    else newest.positionMs > 0

/**
 * The rows that take one title off Continue watching, given its [rows]. They are kept rather than deleted, so that another box
 * or a media server with the old place does not bring the title back. Watched episodes stay watched.
 */
fun removedFromContinue(rows: List<ProgressEntity>, now: Long = System.currentTimeMillis()): List<ProgressEntity> {
    val first = rows.firstOrNull() ?: return emptyList()
    val back = rows.filter { !it.completed }.map { it.copy(positionMs = 0, updatedAt = now) }
    // A series with only watched episodes has no row to set back: one under no episode says it was taken off.
    return if (first.kind == Kind.SERIES) back.filter { it.episode != "" } + first.copy(episode = "", positionMs = 0, durationMs = 0, completed = false, updatedAt = now) else back
}

/** The episode a series' main button plays: [resume] true = carry on from [startMs]. */
data class NextEpisode(val episode: Episode, val startMs: Long, val resume: Boolean)

/**
 * The last episode in progress, else the one after the last watched (back to the first after the finale), else the first.
 * [rows] are this series' progress rows; rows of episodes no longer listed are ignored.
 */
fun nextEpisode(episodes: List<Episode>, rows: List<ProgressEntity>): NextEpisode? {
    val eps = episodes.sortedWith(compareBy({ it.season }, { it.number }))
    val first = eps.firstOrNull() ?: return null
    val latest = rows.filter { r -> eps.any { it.remoteId == r.episode } }.maxByOrNull { it.updatedAt }
        ?: return NextEpisode(first, 0, false)
    val i = eps.indexOfFirst { it.remoteId == latest.episode }
    return if (!latest.completed) NextEpisode(eps[i], latest.positionMs, true)
    else NextEpisode(eps.getOrNull(i + 1) ?: first, 0, false)
}

/** The Next episode button shows this long before the end; nothing under [NEXT_MIN_MS] long gets one. */
const val NEXT_MS = 25_000L // user, 2 Dec
private const val NEXT_MIN_MS = 120_000L

/** How far across the Next episode button its shade is (0–1); null = not in the last [NEXT_MS]. Follows the position: a pause holds it, a seek back hides it. */
fun nextShade(positionMs: Long, durationMs: Long): Float? =
    if (durationMs < NEXT_MIN_MS || positionMs < durationMs - NEXT_MS) null else ((positionMs - (durationMs - NEXT_MS)).toFloat() / NEXT_MS).coerceIn(0f, 1f)

/** The episode after [remoteId], into the next season; null after the last. */
fun episodeAfter(episodes: List<Episode>, remoteId: String): Episode? =
    episodes.sortedWith(compareBy({ it.season }, { it.number })).let { eps ->
        eps.indexOfFirst { it.remoteId == remoteId }.takeIf { it >= 0 }?.let { eps.getOrNull(it + 1) }
    }

/** Titles marked watched by hand while they play on: their place is no longer kept, or the next save would take the mark off again. */
class HandMarks {
    private val marked = HashSet<List<Any>>()
    fun set(providerId: Long, kind: Kind, itemId: Long, episode: String, watched: Boolean) {
        val key = listOf<Any>(providerId, kind, itemId, episode)
        if (watched) marked += key else marked -= key
    }
    fun blocks(row: ProgressEntity) = !row.completed && listOf<Any>(row.providerId, row.kind, row.itemId, row.episode) in marked
    fun clear() = marked.clear()
}

/**
 * Remembers where the movie or episode playing now is: whenever the player stops (Back, Home, a tab change) and every
 * 30 s, so a crash or power cut loses little. Writes run on [scope] (the app's), so they finish after the screen is gone.
 */
class WatchProgress(private val player: PlayerManager, private val dao: ProgressDao, private val scope: CoroutineScope,
                    /** Also tells a media server (after the row is saved). */ private val report: suspend (ProgressEntity) -> Unit = {},
                    /** The title was left, its place saved: the main box hears of it at once. */ private val left: suspend () -> Unit = {}) {
    private data class Watching(val providerId: Long, val kind: Kind, val itemId: Long, val episode: String, val url: String)
    private var watching: Watching? = null
    private var ticker: Job? = null
    val marks = HandMarks()

    init { player.beforeStop = { save(leaving = true) } }

    /** Call right after starting [url] (main thread). [episode]: the episode's remoteId, "" for a movie. */
    fun start(providerId: Long, kind: Kind, itemId: Long, episode: String, url: String) {
        watching = Watching(providerId, kind, itemId, episode, url)
        marks.clear() // played again, its place is kept again
        ticker?.cancel()
        ticker = scope.launch(Dispatchers.Main) { while (true) { delay(30_000); save() } }
    }

    /** Main thread (reads the player). [leaving]: playback is stopping, not one of the saves made as it plays. */
    fun save(leaving: Boolean = false) {
        val w = watching ?: return
        val now = player.playingUrl.value ?: return // stopped or in the background: nothing playing to read
        if (now != w.url) { watching = null; ticker?.cancel(); return } // something else plays now
        val p = player.player
        val pos = p.currentPosition
        val dur = p.duration.takeIf { it != C.TIME_UNSET && it > 0 } ?: 0
        val done = p.playbackState == Player.STATE_ENDED || isWatched(pos, dur)
        if (!done && pos < MIN_PROGRESS_MS) return
        val row = ProgressEntity(w.providerId, w.kind, w.itemId, if (done) 0 else pos, dur, System.currentTimeMillis(), done, w.episode)
        if (marks.blocks(row)) return
        scope.launch { dao.upsert(row); if (leaving) scope.launch { left() }; report(row) }
    }
}
