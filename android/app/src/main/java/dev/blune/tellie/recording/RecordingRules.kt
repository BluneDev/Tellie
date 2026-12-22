package dev.blune.tellie.recording

import dev.blune.tellie.data.repo.GuideProgramme
import java.text.Normalizer

/** Record every showing of a title on one channel (series), or anything with some text in its title or description (keyword). */
/** [server] = kept as a series rule on a Dispatcharr server, which makes its recordings: never scheduled on this box. */
data class RecordingRule(val keyword: Boolean, val text: String, val channelId: Long? = null, val server: Boolean = false) {
    fun encode() = "${if (server) "D" else if (keyword) "K" else "S"}\t${channelId ?: ""}\t$text"

    fun matches(channel: Long, title: String, desc: String?): Boolean {
        val wanted = normaliseTitle(text)
        if (wanted.isEmpty()) return false
        return if (keyword) wanted in normaliseTitle("$title ${desc.orEmpty()}")
        else (channelId == null || channelId == channel) && normaliseTitle(title) == wanted
    }

    companion object {
        fun decode(s: String): RecordingRule? = s.split('\t', limit = 3).takeIf { it.size == 3 && it[2].isNotBlank() }
            ?.let { (kind, channel, text) -> RecordingRule(kind == "K", text, channel.toLongOrNull(), kind == "D") }
    }
}

/** Lower case, without accents, spaces trimmed and squeezed: how titles are compared. */
fun normaliseTitle(s: String): String =
    Normalizer.normalize(s, Normalizer.Form.NFD).filter { Character.getType(it) != Character.NON_SPACING_MARK.toInt() }
        .lowercase().split(' ').filter { it.isNotEmpty() }.joinToString(" ")

/** How a scheduled (or cancelled) programme is remembered. */
fun programmeKey(channelId: Long, start: Long) = "$channelId@$start"

/**
 * The programmes to schedule now: matching a rule, not begun, not already scheduled or cancelled ([taken]), and each showing once
 * however many channels carry it ([held]: titles and starts already recorded).
 */
fun planNew(rules: List<RecordingRule>, upcoming: List<Pair<Long, GuideProgramme>>, taken: Set<String>, held: List<Pair<String, Long>>, now: Long): List<Pair<Long, GuideProgramme>> {
    val seen = held.mapTo(HashSet()) { normaliseTitle(it.first) to it.second }
    return upcoming.sortedBy { it.second.start }.filter { (channel, p) ->
        p.start > now && !p.fromName && programmeKey(channel, p.start) !in taken &&
            rules.any { it.matches(channel, p.title, p.desc) } && seen.add(normaliseTitle(p.title) to p.start)
    }
}
