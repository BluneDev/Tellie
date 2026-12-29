package dev.blune.tellie.recording

import android.util.Log
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.login
import dev.blune.tellie.data.repo.ChannelMerge
import dev.blune.tellie.data.source.streamRequest
import java.io.FilterOutputStream
import java.io.OutputStream

/**
 * One recording from start to its final row. [otherStreams]: another stream of this app was open at the start (a
 * refusal then means the provider allows no second one). Stopping = cancelling the caller; what was saved is kept.
 */
suspend fun runRecording(id: Long, db: AppDatabase, store: RecordingStore, capture: StreamCapture, otherStreams: () -> Boolean,
                         now: () -> Long = System::currentTimeMillis, resolve: suspend (String) -> String = { it },
                         catchUp: suspend (ProviderEntity, ChannelEntity, Long, Long) -> List<String> = { _, _, _, _ -> emptyList() }): RecStatus {
    val dao = db.recordingDao()
    val row = dao.get(id) ?: return RecStatus.FAILED
    suspend fun finish(status: RecStatus, reason: String?, location: String?, bytes: Long): RecStatus {
        // The row may have been deleted meanwhile; then there's nothing to write.
        dao.get(id)?.let { dao.update(it.copy(status = status, statusReason = reason, actualEnd = now(), location = location, bytes = bytes)) }
        return status
    }
    val ch = row.channelId?.let { db.channelDao().get(it) } ?: return finish(RecStatus.FAILED, "Channel no longer in the playlist", null, 0)
    val p = db.providerDao().get(ch.providerId) ?: return finish(RecStatus.FAILED, "Channel no longer in the playlist", null, 0)
    // The capture copies bytes as they come: an encrypted stream would make an unplayable file.
    ch.drmType?.let { return finish(RecStatus.FAILED, "This channel uses DRM ($it) and can't be recorded", null, 0) }
    // Already over (#103): saved from catch-up, as fast as the provider sends it, until its end.
    val past = row.scheduledEnd <= now()
    val links = if (past) catchUp(p, ch, row.scheduledStart, row.scheduledEnd).ifEmpty {
        return finish(RecStatus.FAILED, "Failed — no catch-up for this programme", null, 0)
    } else null
    // shortcut: a portal link is fetched once; if the capture has to reconnect after it expired, the recording ends as stream lost.
    val link = if (links != null) links[0] else try { resolve(ch.streamUrl) } catch (e: CancellationException) { throw e } catch (e: Exception) {
        return finish(RecStatus.FAILED, "Failed — ${e.message ?: "no stream link"}", null, 0)
    }
    val others = otherStreams()
    // Resuming an interrupted catch-up download: add to its file, from the byte it reached.
    val resume = past && row.location != null && row.bytes > 0 && row.storage == store.kind
    val from = if (resume) row.bytes else 0L
    val (location, raw) = try {
        if (resume) row.location!! to store.append(row.location!!) else store.create(recordingFileName(row.channelName, row.title, now()))
    } catch (e: Exception) {
        Log.w(TAG, "can't create the recording file: $e")
        return finish(RecStatus.FAILED, "Failed — couldn't save to ${store.kind.label()}: ${e.message}", null, 0)
    }
    val out = Counting(raw)
    dao.update(row.copy(status = RecStatus.RECORDING, actualStart = now(), storage = store.kind, location = location))
    suspend fun done(status: RecStatus, reason: String?): RecStatus {
        runCatching { out.close() }
        if (from + out.count == 0L) { runCatching { store.delete(location) }; return finish(status, reason, null, 0) }
        return finish(status, reason, location, from + out.count)
    }
    // A share's own free-space figure is often wrong (old Samba, pooled NAS such as Amahi/Greyhole report ~0): there the
    // server refusing a write (STATUS_DISK_FULL) is what stops a recording.
    val free: () -> Long? = if (store.kind == RecStorage.SMB) { { null } } else store::freeBytes
    return try {
        suspend fun run(url: String) = capture.capture(streamRequest(url, p.userAgent, p.login()), out, if (past) Long.MAX_VALUE else row.scheduledEnd,
            free, wholeFile = past, from = from) { b -> runBlocking { dao.setBytes(id, from + b) } }
        var head: String? = link
        var end = if (past) run(link) else {
            val sources = ChannelMerge.sources(db.channelDao(), ch).filter { it.providerId == p.id && it.drmType == null }
            live(sources, over = { now() >= row.scheduledEnd }) { s ->
                val url = if (s.id == ch.id && head != null) head.also { head = null } else
                    try { resolve(s.streamUrl) } catch (e: CancellationException) { throw e } catch (e: Exception) { null }
                url?.let { run(it) }
            }
        }
        // Catch-up's second link form, when the panel refuses the first (as the player does).
        if (end is CaptureEnd.Refused && links != null && links.size > 1) end = run(links[1])
        when (end) {
            CaptureEnd.Finished -> done(RecStatus.DONE, null)
            CaptureEnd.StreamLost -> done(RecStatus.STOPPED, STREAM_LOST)
            is CaptureEnd.Refused -> done(RecStatus.FAILED, if (others) "Failed — provider refused a second stream"
                else "Failed — the channel didn't start" + (end.code?.let { " (HTTP $it)" } ?: ""))
            CaptureEnd.StorageFull -> done(RecStatus.STOPPED, "Stopped — storage full")
            is CaptureEnd.WriteError -> done(RecStatus.STOPPED, "Stopped — ${end.message}")
            is CaptureEnd.Unsupported -> done(RecStatus.FAILED, "This channel can't be recorded (${end.why})")
            CaptureEnd.CantResume -> done(RecStatus.STOPPED, CANT_RESUME)
        }
    } catch (e: CancellationException) {
        withContext(NonCancellable) {
            // Stopped at (or after) its end, e.g. handed over to the next programme on the channel: that's a finished one.
            val endedNormally = !past && (dao.get(id)?.scheduledEnd ?: Long.MAX_VALUE) <= now() + 1_000
            done(if (endedNormally) RecStatus.DONE else RecStatus.STOPPED, null)
        }
        throw e
    }
}

/**
 * Records the first of [sources] that will start, as playing a merged channel does; [take] gives null for one with no link. A
 * server still counting the connection just closed (409, 5xx, nothing sent) is asked again for a while: one refusal in that
 * moment lost the whole recording.
 * shortcut: only sources of the channel's own playlist, the connection limit was checked for that one.
 */
private suspend fun live(sources: List<ChannelEntity>, over: () -> Boolean, take: suspend (ChannelEntity) -> CaptureEnd?): CaptureEnd {
    val again = REFUSED_WAIT_MS.iterator()
    var end: CaptureEnd = CaptureEnd.Refused(null)
    while (true) {
        var busy = false
        for (s in sources) {
            end = take(s) ?: continue
            val refused = end as? CaptureEnd.Refused ?: return end
            if (refused.code.let { it == null || it == 409 || it >= 500 }) busy = true
        }
        if (!busy || !again.hasNext()) return end
        delay(again.next())
        if (over()) return end
    }
}

fun RecStorage.label() = when (this) { RecStorage.INTERNAL -> "internal storage"; RecStorage.USB -> "the USB drive"; RecStorage.SMB -> "the network share" }

private class Counting(out: OutputStream) : FilterOutputStream(out) {
    var count = 0L
        private set
    override fun write(b: Int) { out.write(b); count++ }
    override fun write(b: ByteArray, off: Int, len: Int) { out.write(b, off, len); count += len }
}

private const val TAG = "IptvRecord"
private val REFUSED_WAIT_MS = longArrayOf(1_000, 3_000, 6_000, 10_000, 15_000)
const val CANT_RESUME = "Stopped — the provider can't resume this download"
const val STREAM_LOST = "Stopped — stream lost"
