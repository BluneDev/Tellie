package dev.blune.tellie.player

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import dev.blune.tellie.data.source.StreamRequest
import dev.blune.tellie.recording.parseSmbLocation

/** A link another app can play: a web address or a file on a network share, not a portal/add-on link still to be resolved. */
fun canOpenExternally(url: String) = url.startsWith("http://") || url.startsWith("https://") || url.startsWith("smb://")

/** [url] as another app takes it. A share's file goes without our login: the other app asks for it, and keeps it itself. */
fun externalAddress(url: String): String {
    val (server, share, path) = parseSmbLocation(url) ?: return url
    return java.net.URI("smb", server, "/$share/$path", null, null).toASCIIString()
}

/** Opens [req] in the user's own video player (#77); false when the box has none. Extras: MX Player / Just Player / mpv names. */
fun openExternally(context: Context, req: StreamRequest, title: String, startMs: Long = 0): Boolean = try {
    context.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(Uri.parse(externalAddress(req.url)), "video/*").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        .putExtra("title", title).putExtra("position", startMs.toInt())
        .putExtra("headers", req.headers.flatMap { listOf(it.key, it.value) }.toTypedArray()))
    true
} catch (e: ActivityNotFoundException) { false }
