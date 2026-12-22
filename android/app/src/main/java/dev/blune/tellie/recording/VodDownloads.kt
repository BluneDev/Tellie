package dev.blune.tellie.recording

import dev.blune.tellie.R
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.FileOutputStream
import java.util.concurrent.TimeUnit

/** Why a download could not be saved: a string to show. [code] fills it, when it has a gap. */
class DownloadException(val res: Int, val code: Int? = null) : java.io.IOException("download refused")

private val VIDEO_TYPES = setOf("mp4", "mkv", "avi", "ts", "mov", "m4v", "webm", "mpg")
private val UNSAFE_NAME = Regex("[\\\\/:*?\"<>|\\p{Cntrl}]")
private const val NAME_MAX = 118

/** The file name, without its ending, that [title] is saved under. */
fun downloadStem(title: String): String =
    title.replace(UNSAFE_NAME, " ").replace(Regex("\\s+"), " ").trim(' ', '.').take(NAME_MAX).trim(' ', '.').ifEmpty { "Video" }

fun downloadName(title: String, url: String): String {
    val path = url.substringBefore('?').substringBefore('#')
    val ext = path.substringAfterLast('/').substringAfterLast('.', "").lowercase()
    return downloadStem(title) + "." + if (ext in VIDEO_TYPES) ext else "mp4"
}

/**
 * Saves a film or episode. Writes to "name.part" and renames when complete, so a half file is never taken for a whole
 * one, and asking again carries on where it stopped. The address can hold the playlist's login: it is never logged.
 */
suspend fun downloadFile(
    http: OkHttpClient, url: String, headers: Map<String, String>, file: File,
    freeBytes: () -> Long? = { null }, onProgress: (Long, Long?) -> Unit = { _, _ -> },
) = withContext(Dispatchers.IO) {
    if (url.substringBefore('?').endsWith(".m3u8", ignoreCase = true)) throw DownloadException(R.string.dl_not_a_file)
    file.parentFile?.mkdirs()
    val part = File(file.path + ".part")
    val client = http.newBuilder().callTimeout(0, TimeUnit.SECONDS).readTimeout(60, TimeUnit.SECONDS).build()
    fun ask(from: Long) = client.newCall(Request.Builder().url(url).apply {
        headers.forEach { (k, v) -> header(k, v) }
        if (from > 0) header("Range", "bytes=$from-")
    }.build())

    var have = if (part.exists()) part.length() else 0L
    var call = ask(have)
    // Cancelling the coroutine must also unblock a read that is waiting on the network.
    val stop = launch { try { awaitCancellation() } finally { call.cancel() } }
    try {
        var response = call.execute()
        if (response.code == 416) { response.close(); have = 0; call = ask(0); response = call.execute() }
        response.use { r ->
            if (!r.isSuccessful) throw DownloadException(R.string.dl_refused, r.code)
            val type = r.header("Content-Type").orEmpty().lowercase()
            if ("mpegurl" in type) throw DownloadException(R.string.dl_not_a_file)
            if (type.startsWith("text/")) throw DownloadException(R.string.dl_web_page)
            if (r.code != 206) have = 0 // the whole file is coming again
            val body = r.body ?: throw DownloadException(R.string.dl_empty)
            val total = body.contentLength().takeIf { it >= 0 }?.let { have + it }
            val room = freeBytes()
            if (total != null && room != null && total - have > room) throw DownloadException(R.string.dl_no_room)
            var done = have
            FileOutputStream(part, have > 0).use { out ->
                val input = body.byteStream()
                val buffer = ByteArray(128 * 1024)
                var checked = done
                while (true) {
                    ensureActive()
                    val n = input.read(buffer)
                    if (n < 0) break
                    out.write(buffer, 0, n)
                    done += n
                    onProgress(done, total)
                    // A length not given up front: look at the room left now and then.
                    if (total == null && done - checked > 64L shl 20) {
                        checked = done
                        if (freeBytes()?.let { it <= 0 } == true) throw DownloadException(R.string.dl_no_room)
                    }
                }
            }
            if (done == 0L) throw DownloadException(R.string.dl_empty)
            if (total != null && done < total) throw DownloadException(R.string.dl_dropped)
        }
        if (!part.renameTo(file)) throw DownloadException(R.string.dl_failed)
    } finally {
        stop.cancel()
    }
}

/**
 * Films and episodes saved for watching later, one at a time so a single-connection provider is not overrun.
 * The folder is the record of what has been downloaded: nothing about them is kept in the database, and the addresses
 * (which can hold the login) stay in memory.
 */
class VodDownloads(
    private val http: OkHttpClient,
    private val scope: CoroutineScope,
    /** Where new downloads go (null: no storage, such as a USB drive that was taken out). */
    private val target: suspend () -> File?,
    /** Every folder downloads may be in, for listing them. */
    private val folders: () -> List<File>,
    private val freeBytes: (File) -> Long? = { it.usableSpace.takeIf { n -> n > 0 } },
    private val onBusy: () -> Unit = {},
) {
    enum class State { QUEUED, ACTIVE, FAILED }
    data class Item(val title: String, val state: State, val done: Long = 0, val total: Long? = null, val error: DownloadException? = null)

    private class Source(val url: String, val headers: Map<String, String>)

    private val sources = HashMap<String, Source>()
    /** Waiting, running and failed; a finished one is a file. */
    val pending = MutableStateFlow<List<Item>>(emptyList())
    /** Goes up each time a file is saved or deleted. */
    val files = MutableStateFlow(0)
    private var runner: Job? = null
    private var running: Pair<String, Job>? = null

    val busy: Boolean get() = pending.value.any { it.state != State.FAILED }

    fun finished(): List<File> = folders().flatMap { it.listFiles()?.toList().orEmpty() }
        .filter { it.isFile && it.extension.lowercase() in VIDEO_TYPES }.sortedByDescending { it.lastModified() }

    fun file(title: String): File? = downloadStem(title).let { stem -> finished().firstOrNull { it.nameWithoutExtension == stem } }
    fun isSaved(title: String) = file(title) != null

    @Synchronized
    fun add(title: String, url: String, headers: Map<String, String>) {
        val there = pending.value.firstOrNull { it.title == title }
        if (there != null && there.state != State.FAILED || isSaved(title)) return
        sources[title] = Source(url, headers)
        pending.update { l -> l.filterNot { it.title == title } + Item(title, State.QUEUED) }
        onBusy()
        if (runner?.isActive != true) runner = scope.launch { run() }
    }

    @Synchronized
    fun cancel(title: String) {
        val now = running?.takeIf { it.first == title }
        now?.second?.cancel()
        // The running one tidies up once it has let go of its file.
        if (now == null) folders().forEach { dir -> dir.listFiles()?.filter { it.name.startsWith(downloadStem(title) + ".") && it.name.endsWith(".part") }?.forEach { it.delete() } }
        sources.remove(title)
        pending.update { l -> l.filterNot { it.title == title } }
    }

    fun delete(file: File) {
        file.delete()
        files.update { it + 1 }
    }

    private fun set(title: String, change: (Item) -> Item) = pending.update { l -> l.map { if (it.title == title) change(it) else it } }

    private suspend fun run() {
        while (true) {
            val (title, source) = synchronized(this) {
                val next = pending.value.firstOrNull { it.state == State.QUEUED }
                if (next == null) { runner = null; return }
                next.title to sources.getValue(next.title)
            }
            set(title) { it.copy(state = State.ACTIVE) }
            var saved: File? = null
            var failure: DownloadException? = null
            var shown = 0L
            // A child of its own, so one download can be cancelled; its failure is kept here, never thrown into the app.
            val job = scope.launch {
                try {
                    val dir = target() ?: throw DownloadException(R.string.dl_no_storage)
                    val file = File(dir, downloadName(title, source.url))
                    saved = file
                    downloadFile(http, source.url, source.headers, file, freeBytes = { freeBytes(dir) }) { done, total ->
                        val now = System.nanoTime()
                        if (now - shown > 500_000_000L) { shown = now; set(title) { it.copy(done = done, total = total) } }
                    }
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    failure = e as? DownloadException ?: DownloadException(R.string.dl_failed)
                }
            }
            synchronized(this) { running = title to job }
            job.join()
            synchronized(this) { running = null }
            val error = failure
            when {
                job.isCancelled -> saved?.let { File(it.path + ".part").delete() } // cancelled by hand
                error != null -> set(title) { it.copy(state = State.FAILED, error = error) }
                else -> {
                    sources.remove(title)
                    pending.update { l -> l.filterNot { it.title == title } }
                    files.update { it + 1 }
                }
            }
        }
    }
}
