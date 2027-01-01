package dev.blune.tellie.ui.settings

import dev.blune.tellie.ui.theme.ink
import androidx.compose.ui.res.stringResource
import dev.blune.tellie.R

import dev.blune.tellie.data.settings.ThemeColour
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.foundation.verticalScroll
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.height
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.OpeningSound
import dev.blune.tellie.data.settings.OpeningStyle
import dev.blune.tellie.data.settings.DateFormat
import dev.blune.tellie.data.settings.guideRowChoices
import dev.blune.tellie.data.settings.HeaderSize
import dev.blune.tellie.data.settings.PlayerClock
import dev.blune.tellie.data.settings.ThemeId
import dev.blune.tellie.data.settings.TitleSize

private fun AppSettings.glass() = true

/** Appearance › App: theme, its colour and mode, Date and time ›, Reset appearance. */
@Composable
fun AppearanceAppRows(vm: SettingsViewModel, first: FocusRequester, openers: Map<ChannelPage, FocusRequester>, onOpen: (ChannelPage) -> Unit) {
    val s by vm.settings.collectAsState()
    // Glass themes add two rows and padding: more than fits, so the page scrolls (as Live TV does).
    androidx.compose.foundation.layout.Column(verticalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(6.dp)) {
    // Each theme keeps its own colour, mode, rows, header and fade (withTheme).
    SettingsHeading(R.string.set_h_theme, top = false)
    ThemeGrid(s.theme, s.logoMatchesTheme, first) { t -> vm.update { it.withTheme(t) } }
    SwitchRow(stringResource(R.string.set_b_logo_matches), stringResource(R.string.set_b_logo_matches_expl), s.logoMatchesTheme) { on -> vm.update { it.copy(logoMatchesTheme = on) } }
    ChoiceRow(stringResource(R.string.set_a_theme_colour), stringResource(R.string.set_a_theme_colour_expl, stringResource(s.theme.labelRes)), ThemeColour.entries, s.themeColour, { stringResource(it.labelRes) }) { c -> vm.update { it.copy(themeColour = c) } }
    // One colour code, as on Windows; empty keeps the theme's own.
    if (s.themeColour == ThemeColour.CUSTOM) {
        val c = dev.blune.tellie.data.settings.CustomColours.parse(s.customColours)
        val shown = c.accent?.let { "#%06X".format(it and 0xFFFFFF) }
        EditRow(stringResource(R.string.set_a_custom_accent), stringResource(R.string.set_a_custom_colour_expl), shown ?: stringResource(R.string.set_a_colour_default), shown.orEmpty()) { typed ->
            val parsed = dev.blune.tellie.data.settings.CustomColours.hex(typed)
            if (typed.isBlank() || parsed != null) vm.update { it.copy(customColours = dev.blune.tellie.data.settings.CustomColours.parse(it.customColours).copy(accent = parsed).encode()) }
        }
    }
    // A dark version, only for a light theme with no palette of its own (Daylight).
    if (s.theme == ThemeId.DAYLIGHT) ChoiceRow(stringResource(R.string.set_a_theme_mode), stringResource(R.string.set_a_theme_mode_expl), listOf(false, true), s.themeDark, { if (it) stringResource(R.string.set_a_mode_dark) else stringResource(R.string.set_a_mode_light) }, default = AppSettings().themeDark, onPick = { d -> vm.update { it.copy(themeDark = d) } })
    // Straight under the theme, as on Windows: at the foot of the guide rows nobody found it (tester, 22 Dec).
    ChoiceRow(stringResource(R.string.set_a_interface_size), stringResource(R.string.set_a_interface_size_expl), dev.blune.tellie.data.settings.INTERFACE_SIZES, s.interfaceSizePercent, { if (it == 100) stringResource(R.string.set_a_interface_normal) else "$it%" }, default = 100, onPick = { v -> vm.update { it.copy(interfaceSizePercent = v) } })
    // The animation to show and its sound, taken as picked: the saved settings may not have caught up when it starts.
    var opening by androidx.compose.runtime.remember { androidx.compose.runtime.mutableStateOf<Pair<OpeningStyle, OpeningSound?>?>(null) }
    fun show(style: OpeningStyle = s.openingStyle, sound: OpeningSound? = s.openingTune.takeIf { s.openingSoundOn }) { opening = style to sound }
    ChoiceRow(stringResource(R.string.set_a_opening), stringResource(R.string.set_a_opening_expl), OpeningStyle.entries, s.openingStyle, { stringResource(it.labelRes) },
        default = AppSettings().openingStyle, onPick = { v -> vm.update { it.copy(openingStyle = v) }; show(style = v) })
    SwitchRow(stringResource(R.string.set_a_opening_sound), stringResource(R.string.set_a_opening_sound_expl), s.openingSoundOn) { on ->
        vm.update { it.copy(openingSoundOn = on) }; if (on) show(sound = s.openingTune)
    }
    if (s.openingSoundOn) ChoiceRow(stringResource(R.string.set_a_sound_which), stringResource(R.string.set_a_sound_which_expl), OpeningSound.entries, s.openingTune, { stringResource(it.labelRes) },
        default = AppSettings().openingTune, onPick = { v -> vm.update { it.copy(openingTune = v) }; show(sound = v) })
    opening?.let { (style, sound) ->
        // Nothing else is heard until it has finished.
        val app = androidx.compose.ui.platform.LocalContext.current.applicationContext as dev.blune.tellie.IptvApp
        androidx.compose.runtime.DisposableEffect(Unit) {
            val player = app.container.playerIfMade?.player
            val before = player?.volume
            player?.volume = 0f
            onDispose { if (before != null) player.volume = before }
        }
        dev.blune.tellie.ui.OpeningPreview(style, sound) { opening = null }
    }
    SettingsHeading(R.string.set_h_menu_top_bar)
    TopMenuRows(s, vm)

    SwitchRow(stringResource(R.string.set_a_alt_ui), stringResource(R.string.set_a_alt_ui_expl), s.alternativeUi) { on -> vm.update { it.copy(alternativeUi = on) } }
    // The side menu is always put away, so there is nothing for this to hide.
    if (!s.alternativeUi) SwitchRow(stringResource(R.string.set_a_auto_hide_menu), stringResource(R.string.set_a_auto_hide_menu_expl), s.autoHideMenu) { on -> vm.update { it.copy(autoHideMenu = on) } }
    val dt = ChannelPage.DATE_TIME
    SettingRow(stringResource(dt.titleRes), stringResource(dt.explanationRes), "›", Modifier.focusRequester(openers.getValue(dt))) { onOpen(dt) }
    SwitchRow(stringResource(R.string.set_b_show_ping), stringResource(R.string.set_b_show_ping_expl), s.showPing) { on -> vm.update { it.copy(showPing = on) } }
    HomePageRows(s, vm)
    var confirmReset by remember { mutableStateOf(false) }
    val resetNotice = stringResource(R.string.set_b_appearance_reset)
    SettingsHeading(R.string.set_h_reset)
    SettingRow(stringResource(R.string.set_a_reset_appearance), if (confirmReset) stringResource(R.string.set_a_reset_appearance_confirm) else stringResource(R.string.set_a_reset_appearance_expl), null) {
        if (confirmReset) { vm.update { it.resetAppearance() }; confirmReset = false; vm.notice.value = resetNotice } else confirmReset = true
    }
    }
}

/** Appearance › Live TV: guide rows, header size, preview fade (glass themes), multi-line names, title size. */
@Composable
fun AppearanceLiveRows(vm: SettingsViewModel, first: FocusRequester) {
    val s by vm.settings.collectAsState()
    val f = Modifier.focusRequester(first)
    // More rows than fit on screen since Wide channel names and Overlay buttons: the page scrolls (as the logo page does).
    androidx.compose.foundation.layout.Column(verticalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(6.dp)) {
    SettingsHeading(R.string.set_h_guide_layout)
    if (s.glass()) {
        val rowChoices = guideRowChoices(s.headerSize, false)
        ChoiceRow(stringResource(R.string.set_a_guide_rows), stringResource(R.string.set_a_guide_rows_expl), rowChoices, s.guideRows, { "$it" }, f, default = rowChoices.first()) { n -> vm.update { it.copy(guideRows = n) } }
        ChoiceRow(stringResource(R.string.set_a_header_size), stringResource(R.string.set_a_header_size_expl), HeaderSize.entries, s.headerSize, { stringResource(it.labelRes) }, default = AppSettings().headerSize) { h -> vm.update { it.withHeader(h) } }
        run {
            SwitchRow(stringResource(R.string.set_a_preview_fade), stringResource(R.string.set_a_preview_fade_expl), s.previewFade) { on -> vm.update { it.copy(previewFade = on) } }
        }
        SwitchRow(stringResource(R.string.set_a_rail_docked), stringResource(R.string.set_a_rail_docked_expl), s.railDocked) { on -> vm.update { it.copy(railDocked = on) } }
    }
    SwitchRow(stringResource(R.string.set_a_multi_line), stringResource(R.string.set_a_multi_line_expl), s.multiLineGuide, Modifier) { on -> vm.update { it.copy(multiLineGuide = on) } }
    SettingsHeading(R.string.set_h_channel_names)
    ChoiceRow(stringResource(R.string.set_a_wide_names), stringResource(R.string.set_a_wide_names_expl), dev.blune.tellie.data.settings.ChannelNameWidth.entries, s.channelNameWidth, { stringResource(it.labelRes) }, default = AppSettings().channelNameWidth, onPick = { v -> vm.update { it.copy(channelNameWidth = v) } })
    SettingsHeading(R.string.set_h_playlist_name)
    SwitchRow(stringResource(R.string.set_a_playlist_guide), stringResource(R.string.set_a_playlist_guide_expl), s.playlistInGuide) { on -> vm.update { it.copy(playlistInGuide = on) } }
    SwitchRow(stringResource(R.string.set_a_playlist_player), stringResource(R.string.set_a_playlist_player_expl), s.playlistInPlayer) { on -> vm.update { it.copy(playlistInPlayer = on) } }
    SettingsHeading(R.string.set_h_text)
    ChoiceRow(stringResource(R.string.set_a_title_size), stringResource(R.string.set_a_title_size_live_expl), TitleSize.entries, s.titleSize, { stringResource(it.labelRes) }, default = AppSettings().titleSize, onPick = { v -> vm.update { it.copy(titleSize = v) } })
    ChoiceRow(stringResource(R.string.set_a_logo_size), stringResource(R.string.set_a_logo_size_expl), dev.blune.tellie.data.settings.LogoSize.entries, s.logoSize, { stringResource(it.labelRes) }, default = AppSettings().logoSize, onPick = { v -> vm.update { it.copy(logoSize = v) } })
    ChoiceRow(stringResource(R.string.set_a_epg_text_size), stringResource(R.string.set_a_epg_text_size_expl), dev.blune.tellie.data.settings.EpgTextSize.entries, s.epgTextSize, { stringResource(it.labelRes) }, default = AppSettings().epgTextSize, onPick = { v -> vm.update { it.copy(epgTextSize = v) } })
    SwitchRow(stringResource(R.string.set_a_scroll_text), stringResource(R.string.set_a_scroll_text_expl), s.scrollLongText) { on -> vm.update { it.copy(scrollLongText = on) } }
    if (s.scrollLongText) ChoiceRow(stringResource(R.string.set_a_desc_scroll), stringResource(R.string.set_a_desc_scroll_expl), listOf(5, 3, 2), s.descScrollSec, { stringResource(R.string.set_a_desc_scroll_sec, it) }, default = AppSettings().descScrollSec, onPick = { v -> vm.update { it.copy(descScrollSec = v) } })
    }
}

/** Appearance › Movies & Series: rows and its own title size. */
@Composable
fun AppearanceVodRows(vm: SettingsViewModel, first: FocusRequester) {
    SettingsHeading(R.string.set_b_movies_series)
    val s by vm.settings.collectAsState()
    ChoiceRow(stringResource(R.string.set_a_vod_rows), stringResource(R.string.set_a_vod_rows_expl), listOf(false, true), s.vodTwoRows, { if (it) stringResource(R.string.set_a_vod_rows_2) else stringResource(R.string.set_a_vod_rows_1) }, Modifier.focusRequester(first), default = AppSettings().vodTwoRows, onPick = { v -> vm.update { it.copy(vodTwoRows = v) } })
    ChoiceRow(stringResource(R.string.set_a_title_size), stringResource(R.string.set_a_title_size_vod_expl), TitleSize.entries, s.vodTitleSize, { stringResource(it.labelRes) }, default = AppSettings().vodTitleSize, onPick = { v -> vm.update { it.copy(vodTitleSize = v) } })
}

/** Appearance › Date and time. */
@Composable
fun DateTimeRows(vm: SettingsViewModel, first: FocusRequester) {
    val s by vm.settings.collectAsState()
    SettingsHeading(R.string.set_h_clock, top = false)
    SwitchRow(stringResource(R.string.set_a_clock), stringResource(R.string.set_a_clock_expl), s.showDateTime, Modifier.focusRequester(first)) { on -> vm.update { it.copy(showDateTime = on) } }
    SwitchRow(stringResource(R.string.set_a_date), stringResource(R.string.set_a_date_expl), s.showDate) { on -> vm.update { it.copy(showDate = on) } }
    SwitchRow(stringResource(R.string.set_a_clock_24h), stringResource(R.string.set_a_clock_24h_expl), s.clock24h) { on -> vm.update { it.copy(clock24h = on) } }
    // #116: the 12-hour style only matters with the 24-hour clock off.
    if (!s.clock24h) SwitchRow(stringResource(R.string.set_a_clock_colon), stringResource(R.string.set_a_clock_colon_expl), s.clock12Colon) { on -> vm.update { it.copy(clock12Colon = on) } }
    // Each with today's date as the example: the codes alone mean little to most people.
    val today = java.time.LocalDate.now()
    SettingsHeading(R.string.set_h_date)
    ChoiceRow(stringResource(R.string.set_a_date_format), stringResource(R.string.set_a_date_format_expl), DateFormat.entries, s.dateFormat,
        // "dd/mm - 15/12 (Default)" (user, 15 Dec).
        { f -> f.code + " - " + java.time.format.DateTimeFormatter.ofPattern(f.pattern, dev.blune.tellie.ui.namesLocale).format(today) }, default = AppSettings().dateFormat) { f ->
        vm.update { it.copy(dateFormat = f) }
    }
    SettingsHeading(R.string.set_h_full_screen)
    ChoiceRow(stringResource(R.string.set_a_player_clock), stringResource(R.string.set_a_player_clock_expl), PlayerClock.entries, s.playerClock, { stringResource(it.labelRes) }, default = AppSettings().playerClock) { c ->
        vm.update { it.copy(playerClock = c) }
    }
    if (s.playerClock != PlayerClock.OFF) ChoiceRow(stringResource(R.string.set_a_clock_corner), stringResource(R.string.set_a_clock_corner_expl), dev.blune.tellie.data.settings.PlayerClockCorner.entries, s.playerClockCorner, { stringResource(it.labelRes) }, default = AppSettings().playerClockCorner) { c ->
        vm.update { it.copy(playerClockCorner = c) }
    }
}

/** Each theme as a small picture of itself, three to a row: its background, menu, rows and focus colour, and the logo it brings. */
@Composable
private fun ThemeGrid(current: ThemeId, logoMatches: Boolean, first: FocusRequester, onPick: (ThemeId) -> Unit) {
    androidx.compose.foundation.layout.Column(verticalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(10.dp)) {
        ThemeId.entries.chunked(3).forEachIndexed { r, row ->
            androidx.compose.foundation.layout.Row(horizontalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(10.dp)) {
                row.forEachIndexed { i, t ->
                    dev.blune.tellie.ui.FocusBox(onClick = { onPick(t) }, modifier = Modifier.weight(1f).height(108.dp).let { if (r == 0 && i == 0) it.focusRequester(first) else it }) { f ->
                        ThemePicture(t, if (logoMatches) t else ThemeId.PURPLE, chosen = t == current, focused = f)
                    }
                }
            }
        }
    }
}

@Composable
private fun ThemePicture(t: ThemeId, logo: ThemeId, chosen: Boolean, focused: Boolean) {
    val c = dev.blune.tellie.ui.theme.colorsOf(t)
    val shape = androidx.compose.foundation.shape.RoundedCornerShape(10.dp)
    val back = if (c.bg.size > 1) androidx.compose.ui.graphics.Brush.verticalGradient(c.bg) else androidx.compose.ui.graphics.SolidColor(c.bg.first())
    androidx.compose.foundation.layout.Column(Modifier.fillMaxWidth().fillMaxHeight().padding(2.dp).clip(shape).background(back)
        .then(if (focused) Modifier.androidx_border(c) else Modifier).padding(horizontal = 12.dp, vertical = 10.dp),
        verticalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(5.dp)) {
        androidx.compose.foundation.layout.Row(verticalAlignment = androidx.compose.ui.Alignment.CenterVertically,
            horizontalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(6.dp)) {
            androidx.compose.foundation.Image(androidx.compose.ui.res.painterResource(dev.blune.tellie.ui.theme.themeLogo(logo).picture), contentDescription = null,
                modifier = Modifier.width(22.dp).height(22.dp).clip(androidx.compose.foundation.shape.RoundedCornerShape(6.dp)))
            PictureBar(c.focus, Modifier.width(34.dp).height(10.dp))
            PictureBar(c.cell, Modifier.width(24.dp).height(6.dp))
            PictureBar(c.cell, Modifier.width(24.dp).height(6.dp))
        }
        PictureBar(c.focus, Modifier.fillMaxWidth().height(9.dp))
        PictureBar(c.cell, Modifier.fillMaxWidth().height(9.dp))
        androidx.tv.material3.Text((if (chosen) "✓ " else "") + stringResource(t.labelRes), color = c.text, fontSize = 14.sp,
            fontWeight = androidx.compose.ui.text.font.FontWeight.SemiBold, maxLines = 1)
    }
}

@Composable
private fun PictureBar(colour: androidx.compose.ui.graphics.Color, modifier: Modifier) =
    androidx.compose.foundation.layout.Box(modifier.background(colour, androidx.compose.foundation.shape.RoundedCornerShape(5.dp)))

private fun Modifier.androidx_border(c: dev.blune.tellie.ui.theme.ThemeColors) =
    this.then(Modifier.border(2.5.dp, androidx.compose.ui.graphics.Color.White, androidx.compose.foundation.shape.RoundedCornerShape(10.dp)))

/** Settings › System › Language. Not an AppSettings value: Android (13+) or AppLanguage keeps it, and the screen restarts in the new language. */
@Composable
fun LanguageChoiceRow() {
    val ctx = androidx.compose.ui.platform.LocalContext.current
    val activity = remember(ctx) { generateSequence(ctx) { (it as? android.content.ContextWrapper)?.baseContext }.filterIsInstance<android.app.Activity>().first() }
    ChoiceRow(stringResource(R.string.set_b_language), stringResource(R.string.set_b_language_expl), listOf("") + dev.blune.tellie.ui.AppLanguage.TAGS,
        remember(activity) { dev.blune.tellie.ui.AppLanguage.get(activity).substringBefore('-').substringBefore(',') },
        { if (it.isEmpty()) stringResource(R.string.set_b_system_default) else dev.blune.tellie.ui.AppLanguage.nativeName(it) }) { tag -> // no "(Default)": the option is already called System default
        dev.blune.tellie.ui.AppLanguage.set(activity, tag)
    }
}


/** Appearance: one page, as on Windows. Theme and menu first, then Live TV, then Movies & Series; the pane scrolls. */
@Composable
fun AppearanceRows(vm: SettingsViewModel, first: FocusRequester, openers: Map<ChannelPage, FocusRequester>, onOpen: (ChannelPage) -> Unit) {
    // The theme grid takes the first focus; the other sections get requesters nobody asks.
    val live = androidx.compose.runtime.remember { FocusRequester() }
    val vod = androidx.compose.runtime.remember { FocusRequester() }
    AppearanceAppRows(vm, first, openers, onOpen)
    AppearanceLiveRows(vm, live)
    AppearanceVodRows(vm, vod)
}

/** Which tabs the top menu has. */
@Composable
private fun TopMenuRows(s: AppSettings, vm: SettingsViewModel) {
    for (tab in listOf(dev.blune.tellie.ui.Tab.MOVIES, dev.blune.tellie.ui.Tab.SERIES, dev.blune.tellie.ui.Tab.SPORTS, dev.blune.tellie.ui.Tab.RECORDINGS, dev.blune.tellie.ui.Tab.SEARCH)) {
        val label = stringResource(tab.labelRes)
        SwitchRow(stringResource(R.string.v13_menu_show, label), stringResource(R.string.v13_menu_show_expl), dev.blune.tellie.ui.tabSwitchOn(s, tab)) { on ->
            vm.update { dev.blune.tellie.ui.withTabShown(it, tab, on) }
        }
    }
}

/** The Home page: on or off, and where each of its rows comes. */
@Composable
private fun HomePageRows(s: AppSettings, vm: SettingsViewModel) {
    SwitchRow(stringResource(R.string.v13_home_page), stringResource(R.string.v13_home_page_expl), s.homePage) { on -> vm.update { it.copy(homePage = on) } }
    // The Home page's rows: each one's place from the top, or off.
    val order = dev.blune.tellie.data.settings.homeRowOrder(s.homeRows)
    val titles = mapOf("continue" to R.string.v13_home_continue, "sport" to R.string.v13_home_sport, "favourites" to R.string.v13_home_favourites,
        "soon" to R.string.v13_home_soon, "tonight" to R.string.v13_home_tonight, "recent" to R.string.v13_home_recent)
    val places = stringResource(R.string.v13_home_row_place)
    if (s.homePage) order.forEachIndexed { i, key ->
        ChoiceRow(stringResource(titles.getValue(key)), places, (0..order.size).toList(), if (key in s.hiddenHomeRows) 0 else i + 1,
            { p -> if (p == 0) stringResource(R.string.set_b_off) else stringResource(R.string.v13_home_row_number, p) }) { place ->
            vm.update {
                if (place == 0) it.copy(hiddenHomeRows = it.hiddenHomeRows + key)
                else it.copy(hiddenHomeRows = it.hiddenHomeRows - key, homeRows = dev.blune.tellie.data.settings.moveHomeRow(it.homeRows, key, place))
            }
        }
    }
}
