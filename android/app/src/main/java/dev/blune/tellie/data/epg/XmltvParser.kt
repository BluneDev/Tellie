package dev.blune.tellie.data.epg

import android.util.Xml
import org.xmlpull.v1.XmlPullParser
import java.io.InputStream
import java.time.LocalDateTime
import java.time.ZoneOffset

data class XChannel(val id: String, val displayNames: List<String>, val icon: String?)

data class XProgramme(
    val channelId: String,
    val start: Long,
    val stop: Long,
    val title: String,
    val desc: String?,
    val episodeNum: String?,
    val icon: String?,
    val ageRating: Int? = null,
)

object XmltvTime {
    private val FORMAT = Regex("""^\s*(\d{4})(\d{2})(\d{2})(\d{2})(\d{2})(\d{2})?\s*(?:([+-])(\d{2}):?(\d{2}))?""")

    /** `yyyyMMddHHmm[ss][ ±HHMM]` → epoch millis; a missing offset means UTC. */
    fun parse(s: String): Long? = usual(s) ?: any(s)

    /** "20261226010000 +0000", as nearly every guide writes it: without the regex, run twice for each of 100,000+ programmes. */
    private fun usual(s: String): Long? {
        if (s.length != 20 || s[14] != ' ' || (s[15] != '+' && s[15] != '-')) return null
        for (i in s.indices) if (i != 14 && i != 15 && s[i] !in '0'..'9') return null
        fun n(from: Int, to: Int): Int { var v = 0; for (i in from until to) v = v * 10 + (s[i] - '0'); return v }
        val year = n(0, 4); val month = n(4, 6); val day = n(6, 8); val hour = n(8, 10)
        // Anything out of range is left to the long way, which decides.
        if (month !in 1..12 || day !in 1..java.time.YearMonth.of(year, month).lengthOfMonth() || hour > 23 || n(10, 12) > 59 || n(12, 14) > 59 || n(16, 18) > 17 || n(18, 20) > 59) return null
        val local = java.time.LocalDate.of(year, month, day).toEpochDay() * 86_400 + hour * 3600 + n(10, 12) * 60 + n(12, 14)
        val offset = n(16, 18) * 3600 + n(18, 20) * 60
        return (if (s[15] == '-') local + offset else local - offset) * 1000
    }

    private fun any(s: String): Long? {
        val m = FORMAT.find(s) ?: return null
        val g = m.groupValues
        return try {
            val local = LocalDateTime.of(g[1].toInt(), g[2].toInt(), g[3].toInt(), g[4].toInt(), g[5].toInt(), g[6].ifEmpty { "0" }.toInt())
            val offset = if (g[7].isEmpty()) ZoneOffset.UTC else {
                val sign = if (g[7] == "-") -1 else 1
                ZoneOffset.ofHoursMinutes(sign * g[8].toInt(), sign * g[9].toInt())
            }
            local.toInstant(offset).toEpochMilli()
        } catch (e: java.time.DateTimeException) {
            null
        }
    }
}

/** Streaming XMLTV reader: memory use is independent of document size. */
class XmltvParser {

    /** Returns the number of programmes skipped as malformed. */
    fun parse(input: InputStream, onChannel: (XChannel) -> Unit, onProgramme: (XProgramme) -> Unit): Int {
        val p = Xml.newPullParser()
        p.setFeature(XmlPullParser.FEATURE_PROCESS_NAMESPACES, false)
        // Real feeds contain bare '&' and HTML entities; relaxed mode keeps them as text instead of failing.
        p.setFeature(RELAXED, true)
        p.setInput(input, null)
        var skipped = 0
        var sawRootEnd = false
        var event = p.eventType
        while (event != XmlPullParser.END_DOCUMENT) {
            if (event == XmlPullParser.END_TAG && p.depth == 1) sawRootEnd = true
            if (event == XmlPullParser.START_TAG) {
                when (p.name) {
                    "channel" -> readChannel(p)?.let(onChannel)
                    "programme" -> readProgramme(p)?.let(onProgramme) ?: skipped++
                }
            }
            event = p.next()
        }
        // Relaxed mode tolerates EOF anywhere; a missing root end tag means a truncated download.
        if (!sawRootEnd) throw org.xmlpull.v1.XmlPullParserException("Truncated XMLTV document")
        return skipped
    }

    private companion object {
        const val RELAXED = "http://xmlpull.org/v1/doc/features.html#relaxed"
    }

    private fun readChannel(p: XmlPullParser): XChannel? {
        val id = p.getAttributeValue(null, "id")?.trim()
        val names = ArrayList<String>(2)
        var icon: String? = null
        children(p) { name ->
            when (name) {
                "display-name" -> p.nextText().trim().takeIf { it.isNotEmpty() }?.let(names::add)
                "icon" -> { icon = icon ?: p.getAttributeValue(null, "src"); skip(p) }
                else -> skip(p)
            }
        }
        return id?.takeIf { it.isNotEmpty() }?.let { XChannel(it, names, icon) }
    }

    private fun readProgramme(p: XmlPullParser): XProgramme? {
        val start = p.getAttributeValue(null, "start")?.let(XmltvTime::parse)
        val stop = p.getAttributeValue(null, "stop")?.let(XmltvTime::parse)
        val channel = p.getAttributeValue(null, "channel")?.trim()
        var title: String? = null
        var desc: String? = null
        var subTitle: String? = null
        var episode: String? = null
        var onscreen: String? = null
        var icon: String? = null
        var age: Int? = null
        children(p) { name ->
            when (name) {
                "rating" -> children(p) { v -> if (v == "value") dev.blune.tellie.data.parental.ageOf(p.nextText()).let { a -> if (age == null) age = a } else skip(p) }
                "title" -> collapseSpaces(p.nextText()).let { if (title == null) title = it } // a line break in a title hides the rest in a one-line cell
                "desc" -> p.nextText().trim().let { if (desc == null && it.isNotEmpty()) desc = it }
                "sub-title" -> p.nextText().trim().let { if (subTitle == null && it.isNotEmpty()) subTitle = it }
                "episode-num" -> {
                    val system = p.getAttributeValue(null, "system")
                    val text = p.nextText().trim().takeIf { it.isNotEmpty() }
                    if (system == "onscreen") onscreen = onscreen ?: text else episode = episode ?: text
                }
                "icon" -> { icon = icon ?: p.getAttributeValue(null, "src"); skip(p) }
                else -> skip(p)
            }
        }
        if (start == null || stop == null || channel.isNullOrEmpty()) return null
        // No desc: the sub-title stands in (some guides name a game's teams only there, e.g. "Galatasaray v Aston Villa").
        return XProgramme(channel, start, stop, title.orEmpty(), desc ?: subTitle, onscreen ?: episode, icon, age)
    }

    /** Calls [onChild] for each direct child start tag; [onChild] must consume the child up to its end tag. */
    private inline fun children(p: XmlPullParser, onChild: (String) -> Unit) {
        val depth = p.depth
        while (true) {
            val e = p.next()
            if (e == XmlPullParser.END_DOCUMENT) throw org.xmlpull.v1.XmlPullParserException("Unexpected end of document")
            if (e == XmlPullParser.END_TAG && p.depth == depth) return
            if (e == XmlPullParser.START_TAG) onChild(p.name)
        }
    }

    private fun skip(p: XmlPullParser) {
        var depth = 1
        while (depth > 0) {
            when (p.next()) {
                XmlPullParser.START_TAG -> depth++
                XmlPullParser.END_TAG -> depth--
                XmlPullParser.END_DOCUMENT -> throw org.xmlpull.v1.XmlPullParserException("Unexpected end of document")
            }
        }
    }
}
