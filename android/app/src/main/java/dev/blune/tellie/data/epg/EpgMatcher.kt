package dev.blune.tellie.data.epg

import androidx.room.withTransaction
import dev.blune.tellie.data.logos.compactKey
import kotlinx.coroutines.withContext
import dev.blune.tellie.data.settings.GuideKind
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.ProgrammeEntity
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.EpgLinkEntity
import dev.blune.tellie.data.db.EpgSourceEntity

/** [matched] includes [borrowed]. */
data class MatchResult(val matched: Int, val unmatched: Int, val borrowed: Int = 0)

/** Channel override if set, otherwise its EPG source's offset (spec §4.4). */
fun effectiveOffsetMinutes(channel: ChannelEntity, source: EpgSourceEntity): Int =
    channel.epgOffsetMinutes ?: source.offsetMinutes

/**
 * Resolves each channel's EPG link (spec §4.4), first hit wins: manual link (never touched) →
 * exact tvg-id across sources by priority → normalised name equality across sources by priority.
 * Auto links are rewritten on every run.
 */
/**
 * A name's words for matching shortened ones: camel case split ("SkySp" → sky sp), country, brackets and quality tags dropped
 * as for logos (a playlist's trailing country too, [playlist]); null for fewer than two.
 */
internal fun matchWords(name: String, playlist: Boolean): List<String>? =
    dev.blune.tellie.data.logos.logoKey(name.replace(CAMEL, " "), dropCountry = playlist)?.key?.split('-')?.filter { it.isNotEmpty() }?.takeIf { it.size >= 2 }
private val CAMEL = Regex("(?<=[a-z])(?=[A-Z])") // ASCII: channel names' camel case ("SkySp")

/**
 * Guides shorten words ("SkySp Action" for Sky Sports Action): as many words, the first the same, and each other the start of
 * its counterpart (2+ letters); numbers only equal, so "Sky Sports 1" never takes "Sky Sports 10".
 */
internal fun wordsFit(a: List<String>, b: List<String>): Boolean = a.size == b.size && a[0] == b[0] && a.indices.all { i ->
    val x = a[i]
    val y = b[i]
    x == y || x.none(Char::isDigit) && y.none(Char::isDigit) && minOf(x.length, y.length) >= 2 && (x.startsWith(y) || y.startsWith(x))
}

class EpgMatcher(
    private val db: AppDatabase,
    /** Guide source and borrowing settings; read on each rematch so every caller follows them. */
    private val settings: suspend () -> AppSettings = { AppSettings() },
    private val now: () -> Long = System::currentTimeMillis,
    /** The guide URLs the playlist supplies, which tell Playlist from Your EPG sources; null = not known (all Playlist). */
    private val ownUrls: suspend (Long) -> Set<String>? = { null },
) {

    suspend fun rematch(providerId: Long, mode: List<GuideKind>? = null, borrow: Boolean? = null): MatchResult {
        val s = settings()
        return rematchWith(providerId, mode ?: s.guideOrder, borrow ?: s.borrowSiblingGuide, s.guidesOff)
    }

    /**
     * Matching (~46k channels, tens of seconds on a TV box) runs outside any transaction, so user writes (favourites,
     * rename, manual links) aren't queued behind it; only replacing the automatic links is one short transaction.
     */
    private suspend fun rematchWith(providerId: Long, mode: List<GuideKind>, borrow: Boolean, off: Set<String>): MatchResult = withContext(GuideWork) {
        val epg = db.epgDao()
        val clock = System.currentTimeMillis(); val phases = StringBuilder()
        fun phase(name: String) { phases.append(" $name=${System.currentTimeMillis() - clock}") }
        val normaliser = NameNormaliser(db.ruleDao().nameRules(providerId))
        val sources = selectSources(epg.sources(providerId), mode, ownUrls(providerId), off)

        // Per source, in priority order: xmltv ids, exact (lightly normalised) names, and rule-normalised names.
        val ids = ArrayList<Pair<Long, Set<String>>>(sources.size)
        val names = ArrayList<NameIndex>(sources.size)
        for (s in sources) {
            val rows = epg.channels(s.id)
            ids += s.id to rows.mapTo(HashSet()) { it.xmltvId }
            val index = NameIndex(s.id)
            index.rows = rows.map { it.xmltvId to it.displayName }
            for (r in rows) {
                index.exact.putIfAbsent(EpgImporter.simpleNormalise(r.displayName), r.xmltvId)
                index.ruled.getOrPut(normaliser.normalise(r.displayName)) { ArrayList() } +=
                    Candidate(r.xmltvId, PLUS_ONE.containsMatchIn(r.displayName))
                compactKey(r.displayName, dropCountry = false)?.let { index.compact.putIfAbsent(it, r.xmltvId) }
            }
            names += index
        }

        phase("index")
        val manualLinks = epg.links(providerId).filter { it.manual }
        val manual = manualLinks.mapTo(HashSet()) { it.channelId }
        val channels = db.channelDao().byProvider(providerId)
        // A guide that has run out (provider feeds sometimes stop hours early) gives way to a later source that still has one.
        val live = db.programmeDao().liveKeys(now()).toHashSet()
        phase("live")
        // One low-priority thread (GuideWork), not every core: on every core it starved a playing stream.
        val links = ArrayList(channels.filter { it.id !in manual }.stream().map { c ->
            // Same precedence as before (ids across sources, then names across sources); the first one still on air wins.
            val keys = NameKeys(c.name, normaliser)  // once per channel, not once per source
            val candidates = sequence {
                for (i in ids) byIdIn(c, i)?.let { yield(it) }
                for (n in names) byName(c, keys, n)?.let { yield(it) }
                // Last: a one-letter spelling difference ("Sky Cinema Premier" / "Premiere", #19), only after every exact key.
                keys.compact?.let { k -> for (n in names) n.near.find(k)?.let { yield(EpgLinkEntity(c.id, n.sourceId, it, manual = false)) } }
                // And shortened words ("SkySp Action").
                matchWords(c.name, playlist = true)?.let { w -> for (n in names) n.shortFit(w)?.let { yield(EpgLinkEntity(c.id, n.sourceId, it, manual = false)) } }
            }
            var first: EpgLinkEntity? = null
            for (l in candidates) {
                if (first == null) first = l
                if (ProgrammeEntity.key(l.sourceId, l.xmltvId) in live) { first = l; break }
            }
            java.util.Optional.ofNullable(first)
        }.filter { it.isPresent }.map { it.get() }.collect(java.util.stream.Collectors.toList()))
        phase("match")
        val borrowed = if (!borrow) emptyList() else {
            val country = db.categoryDao().allKinds(providerId).associate { it.id to it.country }
            borrowSiblings(channels, { ch -> ch.categoryId?.let(country::get) }, links + manualLinks)
        }
        links += borrowed
        db.withTransaction {
            // A manual link made while matching ran wins over the automatic one computed for that channel.
            val (manualLinksNow, autoLinks) = epg.links(providerId).partition { it.manual }
            val manualNow = manualLinksNow.mapTo(HashSet()) { it.channelId }
            // A playlist update during the match can replace channels: a link to one gone since breaks the foreign key.
            val exists = db.channelDao().remoteIds(providerId).mapTo(HashSet()) { it.id }
            // Only what changed: most runs change little, and writing tens of thousands of links again takes a box many seconds.
            val want = links.filter { it.channelId !in manualNow && it.channelId in exists }.associateBy { it.channelId }
            val have = autoLinks.associateBy { it.channelId }
            (have.keys - want.keys).chunked(900).forEach { epg.deleteLinks(it) }
            want.values.filter { have[it.channelId] != it }.chunked(500).forEach { epg.upsertLinks(it) }
            epg.refreshEpgLogos(providerId)
        }
        phase("write")
        android.util.Log.i(EpgImporter.TAG, "rematch $providerId phases (ms, cumulative):$phases")
        val matched = links.size + manual.size
        MatchResult(matched = matched, unmatched = channels.size - matched, borrowed = borrowed.size)
    }

    private class Candidate(val xmltvId: String, val plusOne: Boolean)
    private class NameIndex(val sourceId: Long) {
        val exact = HashMap<String, String>()
        val ruled = HashMap<String, MutableList<Candidate>>()
        /** Last resort: number words as digits, tags and spacing ignored (open-source files name channels differently). */
        val compact = HashMap<String, String>()
        /** Built on first use: most channels match before it. */
        val near by lazy { dev.blune.tellie.data.logos.NearKeys(compact) }
        var rows: List<Pair<String, String>> = emptyList()
        /** Shortened words, by first word and word count; built only if some channel matches nothing else. */
        private val short by lazy {
            rows.mapNotNull { (id, name) -> matchWords(name, playlist = false)?.let { it to id } }.groupBy { it.first[0] to it.first.size }
        }

        /** The guide channel whose shortened words fit, when all that fit are one name. */
        fun shortFit(words: List<String>): String? =
            short[words[0] to words.size]?.filter { wordsFit(it.first, words) }?.takeIf { f -> f.distinctBy { it.first }.size == 1 }?.first()?.second
    }

    /**
     * Per source by priority: an exact name match first, then rule-normalised equality. Rules strip "+1",
     * so "Channel 4" and "Channel 4 +1" share a key; prefer the candidate whose +1-ness matches the channel,
     * falling back to the other (a +1 channel with no +1 guide uses the main guide).
     */
    private fun byIdIn(c: ChannelEntity, ids: Pair<Long, Set<String>>): EpgLinkEntity? =
        c.tvgId?.takeIf { it.isNotBlank() && it in ids.second }?.let { EpgLinkEntity(c.id, ids.first, it, manual = false) }

    private class NameKeys(name: String, normaliser: NameNormaliser) {
        val exact = EpgImporter.simpleNormalise(name)
        val ruled = normaliser.normalise(name).takeIf { it.isNotEmpty() }
        val plusOne = PLUS_ONE.containsMatchIn(name)
        val compact = compactKey(name)
    }

    private fun byName(c: ChannelEntity, k: NameKeys, n: NameIndex): EpgLinkEntity? {
        val ruled = k.ruled ?: return null
        val id = n.exact[k.exact]
            ?: n.ruled[ruled]?.let { cands -> (cands.firstOrNull { it.plusOne == k.plusOne } ?: cands.first()).xmltvId }
            ?: k.compact?.let { n.compact[it] }
        return id?.let { EpgLinkEntity(c.id, n.sourceId, it, manual = false) }
    }

    private companion object {
        val PLUS_ONE = Regex("""\+\s*1(?!\d)""")
    }
}
