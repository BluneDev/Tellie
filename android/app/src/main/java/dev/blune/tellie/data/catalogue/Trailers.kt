package dev.blune.tellie.data.catalogue

// The same rules as Tellie for Windows (Tellie.Core/Vod/Trailers.cs): nothing but a web page is ever opened.

/** A film's or series' trailer: a web page to open, or ([isFile]) a stored stream link Tellie plays itself. */
data class Trailer(val address: String, val isFile: Boolean)

private val VIDEO_ID = Regex("[A-Za-z0-9_-]{11}")

private fun uri(text: String) = runCatching { java.net.URI(text) }.getOrNull()?.takeIf { it.scheme?.lowercase() in listOf("http", "https") && it.host != null }

private fun watch(id: String) = "https://www.youtube.com/watch?v=$id"

/** A YouTube video's id, or any of its addresses, as one watch address; null for anything else. */
fun youTubeTrailer(raw: String?): String? {
    var text = raw?.trim().orEmpty()
    if (VIDEO_ID.matches(text)) return watch(text)
    if ("://" !in text) text = "https://$text"
    val u = uri(text) ?: return null
    val host = u.host.lowercase().removePrefix("www.").removePrefix("m.")
    val path = u.path.orEmpty().split('/').filter { it.isNotEmpty() }
    val id = when {
        host == "youtu.be" -> path.firstOrNull()
        (host == "youtube.com" || host == "youtube-nocookie.com") && path.size >= 2 && path[0] in listOf("embed", "shorts", "v") -> path[1]
        host == "youtube.com" -> u.query?.split('&')?.firstOrNull { it.startsWith("v=") }?.removePrefix("v=")
        else -> null
    }
    return id?.takeIf { VIDEO_ID.matches(it) }?.let(::watch)
}

/** A trailer link from a media server: a YouTube one tidied, any other http or https page as it is. */
fun webTrailer(raw: String?): String? {
    val text = raw?.trim().orEmpty()
    if (uri(text) == null) return null
    return youTubeTrailer(text) ?: text
}

/** A web trailer to open, in [app] or, when null, in whatever takes the address. */
data class TrailerTarget(val address: String, val app: String?)

private val TV_YOUTUBE = listOf("com.google.android.youtube.tv", "com.amazon.firetv.youtube")

/**
 * What to try for a web trailer, best first. A YouTube one is handed to the TV's YouTube app by name: on a TV an
 * unaddressed web link can reach a stand-in browser that takes it without failing and shows nothing.
 */
fun trailerTargets(address: String): List<TrailerTarget> {
    val youTube = youTubeTrailer(address) ?: return listOf(TrailerTarget(address, null))
    return TV_YOUTUBE.map { TrailerTarget(youTube, it) } + TrailerTarget(youTube, null)
}
