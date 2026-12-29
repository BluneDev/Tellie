package dev.blune.tellie.data.epg

import dev.blune.tellie.data.db.NameRuleEntity
import dev.blune.tellie.data.db.NameRuleType

/** Runs of spaces as one and none at the ends; by hand, as this runs for every channel and guide title. */
internal fun collapseSpaces(s: String): String {
    val out = StringBuilder(s.length); var gap = false
    for (c in s) if (c.isWhitespace()) gap = true else { if (gap && out.isNotEmpty()) out.append(' '); gap = false; out.append(c) }
    return out.toString()
}

/**
 * Applies a provider's enabled name rules in `order`, then lower-cases, collapses whitespace and trims
 * (spec §4.4). Used on both channel names and XMLTV display names so they compare equal.
 */
class NameNormaliser(rules: List<NameRuleEntity>) {

    private val steps: List<(String) -> String> = rules.filter { it.enabled }.sortedBy { it.order }.mapNotNull(::step)

    fun normalise(name: String): String =
        steps.fold(name) { acc, f -> f(acc) }.lowercase().let(::collapseSpaces)

    private fun step(rule: NameRuleEntity): ((String) -> String)? = when (rule.type) {
        NameRuleType.BUILTIN -> BuiltinRule.entries.firstOrNull { it.name == rule.pattern }?.let(::builtin)
        NameRuleType.FIND_REPLACE -> rule.pattern.takeIf { it.isNotEmpty() }?.let { find ->
            { s: String -> s.replace(find, rule.replacement.orEmpty(), ignoreCase = true) }
        }
        NameRuleType.REGEX -> runCatching { Regex(rule.pattern) }.getOrNull()?.let { re ->
            { s: String -> runCatching { re.replace(s, rule.replacement.orEmpty()) }.getOrDefault(s) }
        }
    }

    private fun builtin(rule: BuiltinRule): (String) -> String = { s -> applyBuiltin(rule, s) }

    companion object {
        // Most names have nothing for a rule to find: a plain look first spares the regex, over every channel of a playlist.
        fun applyBuiltin(rule: BuiltinRule, s: String): String = when (rule) {
            BuiltinRule.COUNTRY_PREFIX -> s.replace(COUNTRY_PREFIX, "")
            BuiltinRule.QUALITY_SUFFIX -> s.replace(QUALITY_SUFFIX, "")
            BuiltinRule.PLUS_ONE -> if ('+' !in s) s else s.replace(PLUS_ONE, " ")
            BuiltinRule.BRACKETS -> if (s.none { it == '(' || it == '[' || it == '{' }) s else s.replace(BRACKETS, " ")
            BuiltinRule.VIP -> if (!s.contains("vip", ignoreCase = true)) s else s.replace(VIP, " ")
        }

        /** `UK:`, `|UK|`, `[UK]`, `UK -` — an upper-case 2–3 letter code at the start. */
        private val COUNTRY_PREFIX = Regex("""^[\s\p{Z}]*(?:\|[A-Z]{2,3}\||\[[A-Z]{2,3}\]|[A-Z]{2,3}[\s\p{Z}]*[:|]|[A-Z]{2,3}[\s\p{Z}]+-)[\s\p{Z}]*""")
        /** One or more trailing quality tokens. */
        private val QUALITY_SUFFIX = Regex("""(?i)(?:[\s\p{Z}\-|]+(?:FHD|UHD|HD|SD|4K))+[\s\p{Z}]*$""")
        private val PLUS_ONE = Regex("""[\s\p{Z}]*\+[\s\p{Z}]*1(?!\d)""")
        private val BRACKETS = Regex("""\([^)]*\)|\[[^\]]*\]|\{[^}]*\}""")
        private val VIP = Regex("""(?i)\[VIP\]|\bVIP\b""")
    }
}
