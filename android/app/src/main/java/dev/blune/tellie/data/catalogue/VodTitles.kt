package dev.blune.tellie.data.catalogue

/** Tags providers put before film and series titles. */
object VodTitles {
    /** Settings › Movies & Series › Remove Title Prefixes; kept in step by MainActivity. */
    @Volatile var tidy = false

    // "TOP - ", "NF | ", "[EN] ", "|UK| ", and two-letter "UK: " only: a longer word before a colon is often the title ("TRON: Legacy").
    private val TAG = Regex("""^(?:[\[(|]?[A-Z0-9+]{2,5}[\])|]?\s*[-|]\s+|[A-Z]{2}:\s*|[\[(|][A-Z0-9+]{2,5}[\])|]\s*)""")

    fun shown(name: String) = if (tidy) strip(name) else name

    /** At most two tags; the name as it was if nothing would be left. */
    fun strip(name: String) = name.replaceFirst(TAG, "").replaceFirst(TAG, "").ifBlank { name }
}
