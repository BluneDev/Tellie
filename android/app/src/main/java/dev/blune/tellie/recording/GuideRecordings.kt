package dev.blune.tellie.recording

/** How the guide marks a programme; later entries are stronger. Recording = solid red, Part = lighter red (only part of it was recorded). */
enum class GuideMark { NONE, SCHEDULED, RECORDED, PART, RECORDING }

/** A recording as the guide needs it: where, what, and the time it covers. */
data class RecordedSpan(
    val providerId: Long, val channelId: Long?, val title: String, val programmeStart: Long?,
    val start: Long, val end: Long, val status: RecStatus, val bytes: Long,
)

object GuideRecordings {
    /** Recording that begins or ends this close to the programme's own times counts as the whole of it. */
    private const val SLACK_MS = 2 * 60_000L

    fun span(r: RecordingEntity, nowMs: Long): RecordedSpan {
        val start = r.actualStart ?: r.scheduledStart
        val end = if (r.status == RecStatus.RECORDING) maxOf(nowMs, start) else r.actualEnd ?: r.scheduledEnd
        return RecordedSpan(r.providerId, r.channelId, r.title, r.programmeStart, start, end, r.status, if (r.serverId != null) 1 else r.bytes) // the server keeps the size to itself
    }

    /**
     * True when [s] is a recording of this programme: made from this channel, or of the same title at the same time on any channel of the playlist.
     * A recording made from a programme belongs to the one that begins when it did: matching on title and overlap alone marked the programme
     * before as well when both had one title and the start-early padding reached back into it. Record-now has no programme start and counts
     * where it overlaps by more than the slack.
     */
    fun matches(s: RecordedSpan, providerId: Long, channelId: Long, title: String, programmeStart: Long, programmeStop: Long): Boolean =
        s.channelId == channelId && s.programmeStart == programmeStart ||
            s.providerId == providerId && s.title.equals(title, ignoreCase = true) &&
            (s.programmeStart?.let { kotlin.math.abs(it - programmeStart) <= SLACK_MS }
                ?: (minOf(s.end, programmeStop) - maxOf(s.start, programmeStart) > SLACK_MS))

    /** The mark for one programme on one channel; a playlist often lists the same channel twice, so the other entry's recording counts. */
    fun mark(spans: List<RecordedSpan>, providerId: Long, channelId: Long, title: String, programmeStart: Long, programmeStop: Long): GuideMark {
        var best = GuideMark.NONE
        for (s in spans) {
            if (!matches(s, providerId, channelId, title, programmeStart, programmeStop)) continue
            val m = when (s.status) {
                RecStatus.RECORDING -> GuideMark.RECORDING
                RecStatus.SCHEDULED -> GuideMark.SCHEDULED
                RecStatus.DONE, RecStatus.STOPPED, RecStatus.FAILED ->
                    if (s.bytes <= 0) GuideMark.NONE else if (s.start > programmeStart + SLACK_MS || s.end < programmeStop - SLACK_MS) GuideMark.PART else GuideMark.RECORDED
                else -> GuideMark.NONE
            }
            if (m > best) best = m
        }
        return best
    }
}
