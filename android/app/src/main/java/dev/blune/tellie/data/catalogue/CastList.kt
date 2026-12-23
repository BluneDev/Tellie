package dev.blune.tellie.data.catalogue

private val aside = Regex("""\([^)]*\)""") // "(voice)" and the like

/** Who is in a film, from the single line of names a provider sends. */
fun castNames(cast: String?, max: Int = 12): List<String> =
    cast.orEmpty().replace("N/A", "", ignoreCase = true).split(',', '/', ';', '|')
        .map { it.trim() }.filter { it.isNotEmpty() }.distinctBy { it.lowercase() }.take(max)

/** The first letters of the first and last words, to stand where there is no picture. */
fun initials(name: String): String {
    val words = name.replace(aside, " ").split(' ').filter { it.isNotEmpty() }
    if (words.isEmpty()) return ""
    val first = words.first().take(1)
    return (if (words.size == 1) first else first + words.last().take(1)).uppercase()
}

/** One person in a film. [role] and [photo] come from TMDB only. */
data class CastMember(val name: String, val role: String? = null, val photo: String? = null)

/** TMDB's people when it has any, else the names the provider sends. */
fun castToShow(tmdb: List<CastMember>, provider: String?): List<CastMember> = tmdb.ifEmpty { castNames(provider).map { CastMember(it) } }
