package dev.blune.tellie.data.tmdb

import java.text.Normalizer
import dev.blune.tellie.data.catalogue.CastMember
import dev.blune.tellie.data.catalogue.youTubeTrailer
import kotlin.math.abs
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

// Reading a playlist's names and TMDB's answers. The same rules as Tellie for Windows (Tellie.Core/Tmdb).

/** A film or series as TMDB lists it. */
data class TmdbEntry(val id: Int, val title: String, val originalTitle: String, val year: Int?, val rating: Double, val votes: Int, val genres: List<Int>)

// Only known tags: "CSI: Miami" and "FBI: Most Wanted" are titles.
private val TAG = Regex("""^\s*(?:\|[^|]{1,12}\|\s*|\[[^\]]{1,12}\]\s*|(?:(?:EN|UK|US|USA|FR|DE|NL|ES|IT|PL|TR|AR|PT|BR|SE|NO|DK|FI|GR|RO|BG|HU|CZ|SK|RS|HR|AL|RU|IN|PK|IR|EXYU|MULTI|LAT|LATINO|VOSTFR|4K|UHD|FHD|HD|NF|AMZ|DSNP|ATVP|HBO)(?:[-+/ ](?:EN|UK|US|FR|DE|NL|ES|IT|SUB|4K|UHD|FHD|HD))?)\s*(?:\||:|\s-)\s*)""")
private val BRACKET_YEAR = Regex("""[\(\[]((?:19|20)\d\d)[\)\]]""")
private val BRACKETED = Regex("""(?<=\S)\s*(?:\([^)]*\)|\[[^\]]*\])""")
private val QUALITY = Regex("""(?:\s+[-|]?\s*(?:4K|UHD|FHD|HD|SD|HEVC|H265|X265|1080P|720P|2160P|HDR|MULTI(?:[- ]?SUBS?)?|DUAL(?:[- ]?AUDIO)?|SUBBED|DUBBED))+\s*$""", RegexOption.IGNORE_CASE)
private val DASH_YEAR = Regex("""\s+-\s+((?:19|20)\d\d)\s*$""")

/** A playlist's name for a film, "EN - Dune: Part Two (2024) [4K]", as TMDB would write it, and its year. */
fun cleanTitle(name: String, year: Int?): Pair<String, Int?> {
    var s = name.trim()
    for (i in 0 until 3) {
        val next = TAG.replaceFirst(s, "")
        if (next == s || next.isEmpty()) break
        s = next
    }
    var y = year?.takeIf { it > 1800 }
    BRACKET_YEAR.find(s)?.let { if (y == null) y = it.groupValues[1].toInt() }
    s = BRACKETED.replace(s, "")
    s = QUALITY.replace(s, "")
    DASH_YEAR.find(s)?.let { if (y == null) y = it.groupValues[1].toInt(); s = s.substring(0, it.range.first) }
    // "Dune 2021" when the playlist also says 2021; "Blade Runner 2049" and "1917" are left alone.
    y?.let { if (s.endsWith(" $it")) s = s.dropLast(5) }
    return s.trim(' ', '-', '|', ':') to y
}

/** What two spellings of one title have in common: letters and digits, no accents, "&" as "and". */
fun titleKey(title: String): String = Normalizer.normalize(title.replace("&", " and "), Normalizer.Form.NFD)
    .filter { it.isLetterOrDigit() }.lowercase() // accents, split off by NFD, are neither

fun parseTmdb(json: String): List<TmdbEntry> {
    val results = Json.parseToJsonElement(json).jsonObject["results"]?.jsonArray ?: return emptyList()
    return results.mapNotNull { e ->
        val r = e as? JsonObject ?: return@mapNotNull null
        fun value(name: String) = r[name] as? JsonPrimitive
        fun text(a: String, b: String) = value(a)?.contentOrNull ?: value(b)?.contentOrNull ?: ""
        val id = value("id")?.intOrNull ?: return@mapNotNull null
        TmdbEntry(id, text("title", "name"), text("original_title", "original_name"), text("release_date", "first_air_date").take(4).toIntOrNull(),
            value("vote_average")?.doubleOrNull ?: 0.0, value("vote_count")?.intOrNull ?: 0,
            (r["genre_ids"] as? kotlinx.serialization.json.JsonArray)?.mapNotNull { it.jsonPrimitive.intOrNull }.orEmpty())
    }
}

/** The entry that is this title, or null: a wrong score is worse than none. The year may be one out. */
fun bestMatch(found: List<TmdbEntry>, title: String, year: Int?): TmdbEntry? {
    val key = titleKey(title)
    if (key.isEmpty()) return null
    val same = found.filter { titleKey(it.title) == key || titleKey(it.originalTitle) == key }
    if (year == null) return same.firstOrNull()
    return same.firstOrNull { it.year == year } ?: same.firstOrNull { e -> e.year != null && abs(e.year - year) <= 1 }
}

/** The ones of [titles] that are trending, in TMDB's order, each once. */
fun <T> trendingIn(trending: List<TmdbEntry>, titles: List<T>, of: (T) -> Pair<String, Int?>): List<T> {
    val rank = HashMap<String, MutableList<Pair<Int, Int?>>>()
    trending.forEachIndexed { i, e ->
        setOf(titleKey(e.title), titleKey(e.originalTitle)).filter { it.isNotEmpty() }.forEach { rank.getOrPut(it) { mutableListOf() }.add(i to e.year) }
    }
    val found = sortedMapOf<Int, T>()
    titles.forEach { t ->
        val (name, year) = of(t)
        val (title, y) = cleanTitle(name, year)
        rank[titleKey(title)]?.firstOrNull { (_, other) -> y == null || other == null || abs(y - other) <= 1 }?.let { (i, _) -> if (i !in found) found[i] = t }
    }
    return found.values.toList()
}

val FILM_GENRES = listOf(28 to "Action", 12 to "Adventure", 16 to "Animation", 35 to "Comedy", 80 to "Crime", 99 to "Documentary", 18 to "Drama", 10751 to "Family",
    14 to "Fantasy", 36 to "History", 27 to "Horror", 10402 to "Music", 9648 to "Mystery", 10749 to "Romance", 878 to "Science Fiction", 53 to "Thriller", 10752 to "War", 37 to "Western")
val SERIES_GENRES = listOf(10759 to "Action & Adventure", 16 to "Animation", 35 to "Comedy", 80 to "Crime", 99 to "Documentary", 18 to "Drama", 10751 to "Family",
    10762 to "Kids", 9648 to "Mystery", 10764 to "Reality", 10765 to "Sci-Fi & Fantasy", 10766 to "Soap", 10767 to "Talk", 10768 to "War & Politics", 37 to "Western")

/** A film's credits as the people to show: in TMDB's order, twelve at most. */
fun parseCredits(json: String): List<CastMember> {
    val cast = Json.parseToJsonElement(json).jsonObject["cast"]?.jsonArray ?: return emptyList()
    return cast.mapNotNull { e ->
        val r = e as? JsonObject ?: return@mapNotNull null
        fun text(name: String) = (r[name] as? JsonPrimitive)?.contentOrNull?.takeIf { it.isNotBlank() }
        val name = text("name") ?: return@mapNotNull null
        val order = (r["order"] as? JsonPrimitive)?.intOrNull ?: Int.MAX_VALUE
        order to CastMember(name, text("character"), text("profile_path")?.let { "https://image.tmdb.org/t/p/w185$it" })
    }.sortedBy { it.first }.take(12).map { it.second }
}

/** A trailer before a teaser, TMDB's official ones first, then the newest, as a YouTube address; null when there is neither. */
fun parseVideos(json: String): String? {
    val results = Json.parseToJsonElement(json).jsonObject["results"]?.jsonArray ?: return null
    fun JsonObject.text(name: String) = (this[name] as? JsonPrimitive)?.contentOrNull.orEmpty()
    return results.filterIsInstance<JsonObject>()
        .filter { it.text("site") == "YouTube" && it.text("type") in listOf("Trailer", "Teaser") }
        .sortedWith(compareByDescending<JsonObject> { it.text("type") == "Trailer" }.thenByDescending { it.text("official") == "true" }.thenByDescending { it.text("published_at") })
        .firstNotNullOfOrNull { youTubeTrailer(it.text("key")) }
}
