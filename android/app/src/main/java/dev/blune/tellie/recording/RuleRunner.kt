package dev.blune.tellie.recording

import dev.blune.tellie.AppContainer
import dev.blune.tellie.data.catalogue.channelStrip
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.repo.GuideRepository
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

private val running = Mutex()
private const val AHEAD_MS = 7 * 24 * 3_600_000L
private const val MOST_AT_ONCE = 50

/** Schedules what the recording rules find in the next seven days of guide; returns how many were new. */
suspend fun applyRecordingRules(c: AppContainer): Int = running.withLock {
    val s = c.settings.settings.first()
    val rules = s.recordingRules.mapNotNull(RecordingRule::decode).filterNot { it.server }
    if (!s.recordingOn || rules.isEmpty()) return 0
    val now = System.currentTimeMillis()
    val ids = rules.mapNotNullTo(HashSet()) { it.channelId }
    for (rule in rules.filter { it.keyword }) {
        val like = "%" + rule.text.trim().replace("\\", "\\\\").replace("%", "\\%").replace("_", "\\_") + "%"
        c.db.programmeDao().keysMatching(now, now + AHEAD_MS, like).chunked(900).forEach { ids += c.db.epgDao().channelsFor(it) }
    }
    if (ids.isEmpty()) return 0
    val channels = ids.toList().chunked(900).flatMap { c.db.channelDao().byIds(it) }.filter { !it.hidden && it.mergedInto == null }
    val guide = GuideRepository(c.db)
    val found = channels.groupBy { it.providerId }.flatMap { (provider, list) ->
        guide.programmes(provider, list, now, now + AHEAD_MS).flatMap { (channel, programmes) -> programmes.map { channel to it } }
    }
    val have = c.recordings.observe().first()
    val taken = have.mapNotNullTo(HashSet()) { r -> r.channelId?.let { id -> r.programmeStart?.let { programmeKey(id, it) } } } + s.recordingSkips
    val plan = planNew(rules, found, taken, have.mapNotNull { r -> r.programmeStart?.let { r.title to it } }, now).take(MOST_AT_ONCE)
    val byId = channels.associateBy { it.id }
    for ((channel, programme) in plan) {
        val ch = byId.getValue(channel)
        val strip = channelStrip(c.db.providerDao().get(ch.providerId)?.nameStrip, s.removeNameSymbols)
        c.recordings.schedule(ch, ch.displayName(strip), programme, quiet = true)
    }
    plan.size
}

/** Keeps a new rule: a series picked on a Dispatcharr channel is the server's to watch for. Returns how many it scheduled. */
suspend fun addRecordingRule(c: AppContainer, rule: RecordingRule): Int {
    val ch = rule.channelId?.takeIf { !rule.keyword }?.let { c.db.channelDao().get(it) }
    val onServer = ch != null && c.serverRecorder.seriesRule(ch, rule.text)
    c.settings.update { it.copy(recordingRules = it.recordingRules + rule.copy(server = onServer).encode()) }
    if (!onServer) return applyRecordingRules(c)
    c.serverRecorder.syncAll()
    return c.db.recordingDao().serverRows().count { it.providerId == ch!!.providerId && it.status == RecStatus.SCHEDULED && normaliseTitle(it.title) == normaliseTitle(rule.text) }
}

/** Removes a rule as it is stored, on the server too when it is kept there. */
suspend fun removeRecordingRule(c: AppContainer, stored: String) {
    val rule = RecordingRule.decode(stored)
    if (rule?.server == true) {
        val ch = rule.channelId?.let { c.db.channelDao().get(it) }
        try { if (ch != null) c.serverRecorder.removeSeriesRule(ch, rule.text) } catch (e: ServerRecordError) {
            c.recordings.prompt.value = Prompt.Notice(rule.text, res = e.resId)
            return
        }
    }
    c.settings.update { it.copy(recordingRules = it.recordingRules - stored) }
    if (rule?.server == true) c.serverRecorder.syncAll()
}
