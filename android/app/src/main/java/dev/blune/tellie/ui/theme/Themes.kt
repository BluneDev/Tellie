package dev.blune.tellie.ui.theme

import androidx.compose.runtime.Composable
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import dev.blune.tellie.R
import dev.blune.tellie.data.settings.CustomColours
import dev.blune.tellie.data.settings.ThemeColour
import dev.blune.tellie.data.settings.ThemeId

/**
 * One theme's colours, as Windows Tellie's ScreenPalette: [bg] is the background gradient (top, middle, bottom), [glow] the soft
 * light at the top right, [cell] a guide programme, [cellDim] a programme that is over or off the focused row, [vodBg] the page of
 * Movies / Series / Settings, [vodCard] a card on it, [panel] a panel over the picture, [menu] a pop-up menu.
 */
data class ThemeColors(
    val bg: List<Color>, val panel: Color, val cell: Color, val cellDim: Color, val focus: Color, val onFocus: Color,
    val accent: Color, val text: Color, val muted: Color, val vodBg: Color, val vodCard: Color,
    val glow: Color = Color.Transparent, val menu: Color = panel, val cursor: Color = Color(0x40FFFFFF), val dark: Boolean = true,
    /** How solid the guide's programme cells are: Black and White draw them solid, the rest let the background through. */
    val solidCells: Boolean = false,
    /** A theme whose accent would turn muddy over its own cells names another colour for [played]. */
    val playedShade: Color? = null,
) {
    /** The wash over the part of a programme already shown. */
    val played: Color get() = playedShade ?: accent
}

private fun c(argb: Long) = Color(argb)

/** The seven colour themes (Windows `ScreenPalettes`). */
private fun palette(id: ThemeId): ThemeColors? = when (id) {
    ThemeId.BLUE -> pal(true, 0xFF0A1753, 0xFF1A39A6, 0xFF3459CA, 0x5978A0FF, 0xFFEEF2FF, 0xFFEEF3FF, 0xFF0A1753, 0x8C7891AA, 0x8C3F63CF, 0x59365ABD, 0xFF0A1440, 0xFF16245E, 0xF0071040, 0xF2101A3A, 0xFFE5A00D, played = 0xFFA8C4FF) // amber over blue reads as grey
    ThemeId.GREEN -> pal(true, 0xFF04201A, 0xFF0A4632, 0xFF12694A, 0x4D5CE0A8, 0xFFEFFFF7, 0xFFECFFF5, 0xFF04201A, 0x8C6FA890, 0x8C228C60, 0x59237F5A, 0xFF051A14, 0xFF0C3326, 0xF0041C15, 0xF20C2A20, 0xFFFFC53D)
    ThemeId.RED -> pal(true, 0xFF24060A, 0xFF560E17, 0xFF821723, 0x4DFF7A6B, 0xFFFFF2F2, 0xFFFFF1F1, 0xFF24060A, 0x8CB07880, 0x8CB93644, 0x59962B37, 0xFF1C0508, 0xFF3A0D13, 0xF0200609, 0xF22E0B11, 0xFFFFC53D)
    ThemeId.BLACK -> pal(true, 0xFF000000, 0xFF030304, 0xFF0B0C0F, 0x1AFFFFFF, 0xFFF2F3F5, 0xFFF2F3F5, 0xFF000000, 0xFF33363F, 0xFF1C1E25, 0xFF121318, 0xFF000000, 0xFF141519, 0xF5070709, 0xF7111216, 0xFFFFB020)
    ThemeId.WHITE -> pal(false, 0xFFFFFFFF, 0xFFF5F7FB, 0xFFE9EDF5, 0x141D4ED8, 0xFF101828, 0xFF1D4ED8, 0xFFFFFFFF, 0x331D4ED8, 0xFFDFE5F1, 0xFFECEFF6, 0xFFF5F7FB, 0xFFFFFFFF, 0xFAFFFFFF, 0xFCFFFFFF, 0xFF1D4ED8)
    ThemeId.PURPLE -> pal(true, 0xFF160833, 0xFF290F52, 0xFF431454, 0x59B03FCC, 0xFFF8F3FF, 0xFFF7F1FF, 0xFF2A1065, 0x8CB794E8, 0x8C7444D6, 0x595A32A8, 0xFF0E051D, 0xFF200D3E, 0xF00E0420, 0xF2180A32, 0xFFA974FF)
    ThemeId.SLATE -> pal(true, 0xFF0E1115, 0xFF1F252E, 0xFF323B47, 0x268FA3BF, 0xFFEEF1F5, 0xFFEEF1F5, 0xFF0E1115, 0x8C8593A6, 0x8C4A576A, 0x593D4858, 0xFF0E1115, 0xFF1E242D, 0xF00B0E12, 0xF2171C23, 0xFF5EEAD4)
    else -> null
}

private fun pal(dark: Boolean, top: Long, mid: Long, bottom: Long, glow: Long, text: Long, focus: Long, onFocus: Long, cursor: Long,
                cell: Long, cellDim: Long, page: Long, card: Long, panel: Long, menu: Long, accent: Long, played: Long? = null) = ThemeColors(
    bg = listOf(c(top), c(mid), c(bottom)), panel = c(panel), cell = c(cell), cellDim = c(cellDim), focus = c(focus), onFocus = c(onFocus),
    accent = c(accent), text = c(text), muted = c(text).copy(alpha = 0x9E / 255f), vodBg = c(page), vodCard = c(card),
    glow = c(glow), menu = c(menu), cursor = c(cursor), dark = dark, solidCells = (cell ushr 24) == 0xFFL,
    playedShade = played?.let(::c),
)

/** The other themes are a few base colours on the same layout (Windows `ThemeService.Ported`). */
private fun basic(dark: Boolean, bg: Long, panel: Long, panel2: Long, text: Long, accent: Long): ThemeColors {
    val back = c(bg); val fg = c(text); val cell = c(panel2)
    return ThemeColors(
        bg = listOf(back, back), panel = c(panel).copy(alpha = 0xF0 / 255f), cell = cell, cellDim = cell.copy(alpha = 0x8C / 255f),
        focus = fg, onFocus = back, accent = c(accent), text = fg, muted = fg.copy(alpha = 0x9E / 255f), vodBg = back, vodCard = c(panel),
        menu = c(panel).copy(alpha = 0xF2 / 255f), cursor = fg.copy(alpha = 0x40 / 255f), dark = dark,
    )
}

private fun themeColors(id: ThemeId): ThemeColors = palette(id) ?: when (id) {
    ThemeId.MIDNIGHT -> basic(true, 0xFF07090F, 0xFF0F131F, 0xFF171D2E, 0xFFF1F5F9, 0xFFA78BFA)
    ThemeId.OCEAN -> basic(true, 0xFF08121A, 0xFF0E1E2B, 0xFF142D40, 0xFFE6F7FF, 0xFF22D3EE)
    ThemeId.NEON -> basic(true, 0xFF1A1030, 0xFF25184A, 0xFF31205F, 0xFFFFE9F8, 0xFFFF6EC7)
    ThemeId.DAYLIGHT -> basic(false, 0xFFF28C28, 0xFFF9AE5B, 0xFFE07A12, 0xFF2B1600, 0xFF7A2E00)
    ThemeId.TERMINAL -> basic(true, 0xFF000000, 0xFF000000, 0xFF101010, 0xFFFFFFFF, 0xFFFFFF00)
    ThemeId.FROST -> basic(true, 0xFF0E1726, 0xFF1B2A41, 0xFF25395A, 0xFFF2F8FF, 0xFF5EEAD4)
    ThemeId.LIME -> basic(true, 0xFF0A140A, 0xFF122412, 0xFF1B3A1B, 0xFFEAF7E6, 0xFF9BE564)
    ThemeId.INDIGO -> basic(true, 0xFF0A0A23, 0xFF15153D, 0xFF1F1F57, 0xFFF0F0FF, 0xFF0070D1)
    else -> error("no colours for $id")
}

/** Dark Variant (Appearance): for the light themes without a palette (Daylight) a dark version. */
/** Sunburst dark: a deep burnt orange, not the blue-grey the other themes share. */
private fun sunburstDark(t: ThemeColors): ThemeColors {
    val back = c(0xFF2E1503); val fg = c(0xFFFFE8CC); val cell = c(0xFF5A2D0E)
    return t.copy(bg = listOf(back, back), panel = c(0xFF43200A).copy(alpha = 0xF0 / 255f), cell = cell, cellDim = cell.copy(alpha = 0x8C / 255f), focus = fg, onFocus = back,
        text = fg, muted = fg.copy(alpha = 0x9E / 255f), vodBg = back, vodCard = c(0xFF43200A), menu = c(0xFF43200A).copy(alpha = 0xF2 / 255f), cursor = fg.copy(alpha = 0x40 / 255f), accent = c(0xFFFF8A2A), dark = true)
}

private fun darkVariant(t: ThemeColors): ThemeColors {
    val back = c(0xFF10141C); val fg = c(0xFFF1F5F9)
    val cell = c(0xFF242C3C)
    return t.copy(bg = listOf(back, back), panel = c(0xFF1A202C).copy(alpha = 0xF0 / 255f), cell = cell, cellDim = cell.copy(alpha = 0x8C / 255f), focus = fg, onFocus = back,
        text = fg, muted = fg.copy(alpha = 0x9E / 255f), vodBg = back, vodCard = c(0xFF1A202C), menu = c(0xFF1A202C).copy(alpha = 0xF2 / 255f), cursor = fg.copy(alpha = 0x40 / 255f), dark = true)
}

fun colorsOf(id: ThemeId, colour: ThemeColour = ThemeColour.DEFAULT, dark: Boolean = false, custom: CustomColours? = null): ThemeColors {
    var t = themeColors(id)
    if (dark && !t.dark && palette(id) == null) t = if (id == ThemeId.DAYLIGHT) sunburstDark(t) else darkVariant(t) // Sunburst's dark version stays orange
    val accent = when (colour) {
        ThemeColour.DEFAULT -> null
        ThemeColour.CUSTOM -> custom?.accent
        else -> colour.accent
    }
    return if (accent == null) t else t.copy(accent = Color(accent), playedShade = null)
}

/** The logo inside the app for one theme (drawn by tools/make-logo.ps1), and the colours the opening animations light it with (Windows `ThemeLogo`). */
class ThemeLogo(val picture: Int, val large: Int, val light: Color, val deep: Color, val ink: Color)

private fun logo(picture: Int, large: Int, light: Long, deep: Long, ink: Long = 0xFFFFFFFF) = ThemeLogo(picture, large, c(light), c(deep), c(ink))

fun themeLogo(id: ThemeId): ThemeLogo = when (id) {
    ThemeId.PURPLE -> logo(R.drawable.logo_purple, R.drawable.opening_logo_purple, 0xFFEC4899, 0xFF8B5CF6) // the app icon's pink and violet
    ThemeId.BLUE -> logo(R.drawable.logo_blue, R.drawable.opening_logo_blue, 0xFF6FA0FF, 0xFF1D4ED8)
    ThemeId.GREEN -> logo(R.drawable.logo_green, R.drawable.opening_logo_green, 0xFF3DD69A, 0xFF087A52)
    ThemeId.RED -> logo(R.drawable.logo_red, R.drawable.opening_logo_red, 0xFFFF6B6B, 0xFFB91C1C)
    ThemeId.BLACK -> logo(R.drawable.logo_black, R.drawable.opening_logo_black, 0xFF9CA3AF, 0xFF4B5563) // its own near-black would not show as light
    ThemeId.WHITE -> logo(R.drawable.logo_white, R.drawable.opening_logo_white, 0xFFFFFFFF, 0xFF6FA0FF, 0xFF1D4ED8)
    ThemeId.SLATE -> logo(R.drawable.logo_slate, R.drawable.opening_logo_slate, 0xFF8494AD, 0xFF46556B)
    ThemeId.MIDNIGHT -> logo(R.drawable.logo_midnight, R.drawable.opening_logo_midnight, 0xFFC4B5FD, 0xFF34407A, 0xFFC4B5FD)
    ThemeId.OCEAN -> logo(R.drawable.logo_ocean, R.drawable.opening_logo_ocean, 0xFF2BD4EE, 0xFF0B6685)
    ThemeId.NEON -> logo(R.drawable.logo_neon, R.drawable.opening_logo_neon, 0xFFFF7FD0, 0xFF8B1FC0)
    ThemeId.DAYLIGHT -> logo(R.drawable.logo_sunburst, R.drawable.opening_logo_sunburst, 0xFFFFB04D, 0xFFE8690A)
    ThemeId.TERMINAL -> logo(R.drawable.logo_terminal, R.drawable.opening_logo_terminal, 0xFFFFFF00, 0xFF00C040, 0xFFFFFF00)
    ThemeId.FROST -> logo(R.drawable.logo_frost, R.drawable.opening_logo_frost, 0xFFB5E8F5, 0xFF5AA9CE, 0xFF0E2A45)
    ThemeId.LIME -> logo(R.drawable.logo_lime, R.drawable.opening_logo_lime, 0xFFB4F06E, 0xFF4E9E1C)
    ThemeId.INDIGO -> logo(R.drawable.logo_indigo, R.drawable.opening_logo_indigo, 0xFF6D6FF5, 0xFF2A2785)
}

/** [logo] is the theme whose logo shows: [id]'s own, or Purple's when the logo is not to follow the theme. */
data class Theme(val id: ThemeId, val colors: ThemeColors, val logo: ThemeId = id)

fun themeOf(id: ThemeId, colour: ThemeColour = ThemeColour.DEFAULT, dark: Boolean = false, custom: CustomColours? = null) = Theme(id, colorsOf(id, colour, dark, custom))

val LocalTheme = staticCompositionLocalOf { themeOf(ThemeId.PURPLE) }

/** Inter for every theme but Terminal, which is monospaced; Windows Tellie's Ocean, Neon, Lime and Indigo use the system font. */
fun themeFont(id: ThemeId): androidx.compose.ui.text.font.FontFamily? = when (id) {
    ThemeId.TERMINAL -> androidx.compose.ui.text.font.FontFamily.Monospace
    ThemeId.OCEAN, ThemeId.NEON, ThemeId.LIME, ThemeId.INDIGO -> null
    else -> Inter
}

/** Inter, one variable font file at the weights the app uses. */
@OptIn(androidx.compose.ui.text.ExperimentalTextApi::class)
val Inter = androidx.compose.ui.text.font.FontFamily(listOf(400, 500, 600, 700, 800).map { w ->
    androidx.compose.ui.text.font.Font(dev.blune.tellie.R.font.inter, androidx.compose.ui.text.font.FontWeight(w),
        variationSettings = androidx.compose.ui.text.font.FontVariation.Settings(androidx.compose.ui.text.font.FontVariation.weight(w)))
})

/** What was hard-coded white: the theme's text colour, so White and Daylight draw dark text and dark tints on their light pages. */
val ink: Color @Composable @ReadOnlyComposable get() = LocalTheme.current.colors.text
/** The colour that sits on [ink] (a focused pill's label): black on the dark themes, white on the light ones. */
val onInk: Color @Composable @ReadOnlyComposable get() = if (LocalTheme.current.colors.dark) Color.Black else Color.White
