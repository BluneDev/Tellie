package dev.blune.tellie.recording

import dev.blune.tellie.R
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.source.DispatcharrApi
import dev.blune.tellie.data.source.DispatcharrChannel
import dev.blune.tellie.data.source.DispatcharrHttp
import dev.blune.tellie.data.source.UiMessage
import dev.blune.tellie.data.source.splitStreamHeaders
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap

/** The server was asked and could not do it: shown as a notice, and nothing is recorded on the box instead. */
class ServerRecordError(override val resId: Int) : IOException("Dispatcharr recording failed"), UiMessage {
    override val args: List<Any> = emptyList()
}

/** A Dispatcharr recording's status here, with the reason shown; null = cancelled, treated as gone. */
fun serverStatus(s: String?, end: Long, now: Long): Pair<RecStatus, String?>? = when (s) {
    null, "scheduled" -> (if (end > now) RecStatus.SCHEDULED else RecStatus.MISSED) to null
    "recording" -> RecStatus.RECORDING to null
    "completed" -> RecStatus.DONE to null
    "interrupted" -> RecStatus.STOPPED to STOPPED_ON_SERVER
    "stopped" -> RecStatus.STOPPED to null // stopped early by the user, here or in Dispatcharr's page
    "error", "failed" -> RecStatus.FAILED to FAILED_ON_SERVER
    "skipped" -> RecStatus.SKIPPED to null
    "cancelled" -> null
    else -> (if (end > now) RecStatus.SCHEDULED else RecStatus.DONE) to null
}

// Stored in English like the other reasons, and shown translated (RecordingsScreen).
const val STOPPED_ON_SERVER = "Stopped on the server"
const val FAILED_ON_SERVER = "Failed on the server"
const val GONE_FROM_SERVER = "No longer on the server"

/**
 * Recordings of a Dispatcharr playlist that has an API key are made by the Dispatcharr server. Each one is mirrored by a
 * [RecordingEntity] with a [RecordingEntity.serverId], which nothing on this box records, arms or counts.
 */
class ServerRecorder(private val db: AppDatabase, private val apiFor: (ProviderEntity) -> DispatcharrApi, private val now: () -> Long = System::currentTimeMillis) {
    private val dao = db.recordingDao()
    /** By playlist, the key the server would not take for recordings: its channels record on the box until the key changes. */
    private val refused = ConcurrentHashMap<Long, String>()
    private val ids = ConcurrentHashMap<Long, Map<String, DispatcharrChannel>>()
    /** One change at a time, so that a sync cannot add the mirror of a recording that is just being made. */
    private val gate = Mutex()

    private suspend fun keyed(providerId: Long) = db.providerDao().get(providerId)?.takeIf { it.type == ProviderType.DISPATCHARR && !it.password.isNullOrBlank() }
    private suspend fun serving(providerId: Long) = keyed(providerId)?.takeIf { refused[it.id] != it.password }

    suspend fun serves(providerId: Long) = serving(providerId) != null

    /** What playing [r] sends; null when the playlist or its key has gone. */
    suspend fun headers(r: RecordingEntity): Map<String, String>? = keyed(r.providerId)?.let { apiFor(it).headers }

    /** Has the server record [row] and saves the mirror. Null: the box is to do it. */
    suspend fun record(row: RecordingEntity, ch: ChannelEntity): RecordingEntity? {
        val p = serving(ch.providerId) ?: return null
        return gate.withLock {
            val api = apiFor(p)
            var id = 0
            if (!onServer(p) { id = api.record(channel(p, api, ch).id, row.scheduledStart, row.scheduledEnd) }) return@withLock null
            val started = row.scheduledStart <= now()
            val made = row.copy(serverId = id, location = api.fileUrl(id), status = if (started) RecStatus.RECORDING else RecStatus.SCHEDULED,
                actualStart = if (started) row.scheduledStart else null)
            made.copy(id = dao.insert(made))
        }
    }

    /** A series picked on such a channel becomes the server's own series rule. False: the rule stays on the box. */
    suspend fun seriesRule(ch: ChannelEntity, title: String): Boolean {
        val p = serving(ch.providerId) ?: return false
        val api = apiFor(p)
        return onServer(p) { val c = channel(p, api, ch); api.seriesRule(c.tvgId ?: ch.tvgId.orEmpty(), title, c.id) }
    }

    suspend fun removeSeriesRule(ch: ChannelEntity, title: String) {
        val p = serving(ch.providerId) ?: return
        val api = apiFor(p)
        onServer(p) { api.removeSeriesRule(channel(p, api, ch).tvgId ?: ch.tvgId.orEmpty(), title) }
    }

    /** A running recording is ended on the server and keeps what it saved. */
    suspend fun stop(r: RecordingEntity) {
        val sid = r.serverId ?: return
        val p = keyed(r.providerId) ?: return
        gate.withLock {
            try { apiFor(p).stop(sid) } catch (e: DispatcharrHttp) {
                if (e.code != 409) throw refusal(e.code) // 409: it had already ended
            } catch (e: IOException) { throw ServerRecordError(R.string.v13_dis_unreachable) }
            dao.update(r.copy(status = RecStatus.STOPPED, actualEnd = now()))
        }
    }

    /** Cancel or delete: gone on the server, then here. If the server cannot, the row stays and the reason is thrown. */
    suspend fun remove(r: RecordingEntity) {
        val sid = r.serverId ?: return
        gate.withLock {
            keyed(r.providerId)?.let { p ->
                try { apiFor(p).delete(sid) } catch (e: DispatcharrHttp) {
                    if (e.code != 404) throw refusal(e.code)
                } catch (e: IOException) { throw ServerRecordError(R.string.v13_dis_unreachable) }
            }
            dao.delete(r.id)
        }
    }

    /** Makes every mirror match its server again. Those of deleted playlists, or of ones with no key, go. */
    suspend fun syncAll() = gate.withLock {
        val mirrors = dao.serverRows()
        val keyedOnes = db.providerDao().all().filter { it.type == ProviderType.DISPATCHARR && !it.password.isNullOrBlank() }
        val alive = keyedOnes.mapTo(HashSet()) { it.id }
        mirrors.filter { it.providerId !in alive }.forEach { dao.delete(it.id) } // nothing is deleted on a server
        keyedOnes.forEach { p -> sync(p, mirrors.filter { it.providerId == p.id }) }
    }

    /** A server out of reach, or one that refuses, leaves the mirrors as they were. */
    private suspend fun sync(p: ProviderEntity, mirrors: List<RecordingEntity>) {
        val api = apiFor(p)
        val listed: List<dev.blune.tellie.data.source.ServerRecording>
        val uuids: Map<Int, String>
        try {
            listed = api.recordings()
            var known = ids[p.id]
            if (known == null || listed.any { s -> known!!.values.none { it.id == s.channelId } }) known = api.channels().also { ids[p.id] = it }
            uuids = known.entries.associate { it.value.id to it.key }
        } catch (e: IOException) { return } catch (e: IllegalArgumentException) { return }
        val mine = db.channelDao().byProvider(p.id).associateBy { uuid(it.streamUrl) }
        val byId = mirrors.associateBy { it.serverId }
        val kept = HashSet<Int>()
        for (s in listed) {
            val (status, reason) = serverStatus(s.status, s.end, now()) ?: continue
            kept += s.id
            val old = byId[s.id]
            val ch = uuids[s.channelId]?.let(mine::get)
            // Made in Dispatcharr's own page, or by one of its series rules (which use the programme's own times).
            val row = (old ?: RecordingEntity(providerId = p.id, channelId = ch?.id, channelName = ch?.customName ?: ch?.name ?: s.channelName ?: p.name,
                channelLogo = ch?.customLogo ?: ch?.logo, title = s.title ?: "Recording", description = s.description,
                scheduledStart = s.start, scheduledEnd = s.end, programmeStart = s.start, serverId = s.id))
                .copy(scheduledStart = s.start, scheduledEnd = s.end, status = status, statusReason = reason, location = api.fileUrl(s.id),
                    actualStart = if (status == RecStatus.SCHEDULED) null else old?.actualStart ?: s.start)
            if (old == null) dao.insert(row) else if (row != old) dao.update(row)
        }
        mirrors.filter { it.serverId !in kept && it.statusReason != GONE_FROM_SERVER }
            .forEach { dao.update(it.copy(status = RecStatus.STOPPED, statusReason = GONE_FROM_SERVER, location = null)) }
    }

    /** A Dispatcharr stream link ends in the channel's uuid. */
    private fun uuid(streamUrl: String) = splitStreamHeaders(streamUrl).first.substringBefore('?').trimEnd('/').substringAfterLast('/')

    private suspend fun channel(p: ProviderEntity, api: DispatcharrApi, ch: ChannelEntity): DispatcharrChannel {
        val uuid = uuid(ch.streamUrl)
        ids[p.id]?.get(uuid)?.let { return it }
        return api.channels().also { ids[p.id] = it }[uuid] ?: throw ServerRecordError(R.string.v13_dis_channel_gone)
    }

    /** False when the server would not take the key, which leaves the job to the box. */
    private suspend fun onServer(p: ProviderEntity, f: suspend () -> Unit): Boolean = try { f(); true } catch (e: DispatcharrHttp) {
        if (e.code != 401 && e.code != 403) throw refusal(e.code)
        refused[p.id] = p.password.orEmpty(); false
    } catch (e: ServerRecordError) { throw e } catch (e: IOException) { throw ServerRecordError(R.string.v13_dis_unreachable) }

    private fun refusal(code: Int) = ServerRecordError(when (code) {
        401 -> R.string.v13_dis_key_refused
        403 -> R.string.v13_dis_no_recordings
        else -> R.string.v13_dis_unreachable
    })
}
