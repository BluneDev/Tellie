package dev.blune.tellie.data.catalogue

/** Shows channel names that a playlist wrote all in capitals in ordinary case. Display only: stored names are not changed. */
object NameCase {
    /** The "Capitalise Names" setting, kept up to date by the settings repository. */
    @Volatile var on = false

    private val KEEP = setOf(
        "BBC", "ITV", "STV", "UTV", "RTE", "HD", "SD", "FHD", "UHD", "HDR", "HEVC", "TV", "UK", "US", "USA", "UAE", "EU", "CNN", "CNBC",
        "NBC", "MSNBC", "ABC", "CBS", "PBS", "MTV", "VH", "HBO", "ESPN", "TNT", "TLC", "AMC", "QVC", "MUTV", "LFCTV", "VIP", "PPV",
        "NFL", "NBA", "NHL", "MLB", "UFC", "WWE", "DAZN", "II", "III", "IV",
    )

    // A word is letters and digits, with apostrophes inside it.
    private val WORD = Regex("""[\p{L}\p{N}]+(?:['’][\p{L}]+)*""")

    fun shown(name: String): String = if (on) capitalise(name) else name

    fun capitalise(name: String): String {
        // Sizes such as 720p and 4k have small letters without the name being in mixed case.
        if (WORD.findAll(name).any { m -> !m.value[0].isDigit() && m.value.any { it.isLowerCase() } }) return name
        return WORD.replace(name) { m ->
            val w = m.value
            val rest = name.substring(m.range.last + 1).trimStart()
            when {
                w.length < 2 || w.any { it.isDigit() } || w in KEEP -> w
                // A two-letter country tag before ':' or '|' is left alone.
                w.length == 2 && (rest.startsWith(":") || rest.startsWith("|")) -> w
                else -> w.take(1) + w.drop(1).lowercase()
            }
        }
    }
}
