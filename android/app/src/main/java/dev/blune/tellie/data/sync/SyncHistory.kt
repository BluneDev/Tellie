package dev.blune.tellie.data.sync

import java.net.URI
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import dev.blune.tellie.data.backup.BProgress
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.security.m3uBackupUrl

// What has been watched, traded between a follower and its master (Tellie for Windows: Sync/SyncHistory.cs). Only ever sent sealed.

@Serializable
data class HRecent(val channel: String, val watchedAt: Long)

/** One playlist's watch history. It is named by type, address and a hash of the login, so no login crosses. */
@Serializable
data class HPlaylist(val type: String, val url: String, val login: String, val name: String,
                     val progress: List<BProgress> = emptyList(), val recent: List<HRecent> = emptyList())

/** [since], in a request: the [now] of the master's last answer, so it only sends what is newer. [now], in an answer: the master's clock. */
@Serializable
data class History(val since: Long = 0, val now: Long = 0, val playlists: List<HPlaylist> = emptyList())

/** The master answers with a little more than asked: what another follower watched can reach it some minutes late. */
const val HISTORY_OVERLAP = 10 * 60_000L
/** No history is bigger than this; anything longer is refused unread. */
const val HISTORY_MAX_BYTES = 4 * 1024 * 1024

private val historyJson = Json { ignoreUnknownKeys = true; encodeDefaults = true }
fun encodeHistory(h: History): String = historyJson.encodeToString(History.serializer(), h)
fun decodeHistory(s: String): History = historyJson.decodeFromString(History.serializer(), s)

fun loginHash(user: String?): String = if (user.isNullOrEmpty()) "" else sha256(user.toByteArray())

/** The form two boxes compare a playlist's address in: an Xtream server is its scheme, host and port. */
fun historyAddress(type: ProviderType, url: String): String = when (type) {
    ProviderType.XTREAM -> {
        val full = url.trim().let { if ("://" in it) it else "http://$it" }
        val u = runCatching { URI(full) }.getOrNull()
        val authority = u?.rawAuthority
        if (authority == null) full.trimEnd('/').lowercase()
        else "${u.scheme}://$authority".lowercase().let { if (it.startsWith("http://")) it.removeSuffix(":80") else it.removeSuffix(":443") }
    }
    ProviderType.M3U -> m3uBackupUrl(url)
    else -> url.trimEnd('/').lowercase()
}
