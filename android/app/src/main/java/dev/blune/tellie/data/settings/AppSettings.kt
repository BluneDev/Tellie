package dev.blune.tellie.data.settings

import androidx.annotation.StringRes
import dev.blune.tellie.R

/**
 * The themes, as on Windows Tellie: one layout, many colours. Purple is the default and is listed first; the seven colour themes
 * come first, then the others. Stored by name.
 */
enum class ThemeId(val label: String, @StringRes val labelRes: Int) {
    BLUE("Blue", R.string.set_a_theme_blue), GREEN("Green", R.string.set_a_theme_green), RED("Red", R.string.set_a_theme_red),
    BLACK("Black", R.string.set_a_theme_black), WHITE("White", R.string.set_a_theme_white), PURPLE("Purple", R.string.set_a_theme_purple),
    SLATE("Slate", R.string.set_a_theme_slate), MIDNIGHT("Midnight", R.string.set_a_theme_celestial_q), OCEAN("Ocean", R.string.set_a_theme_celestial_plus),
    NEON("Neon", R.string.set_a_theme_celestial_retro), DAYLIGHT("Sunburst", R.string.set_a_theme_tv_friend), TERMINAL("Terminal", R.string.set_a_theme_teletext),
    FROST("Frost", R.string.set_a_theme_liquid_glass), LIME("Lime", R.string.set_a_theme_xcube), INDIGO("Indigo", R.string.set_a_theme_gamestation),
    ;
    val isNew get() = false
}

/**
 * A stored theme name. Names from before the layouts were merged map to the colour they carried (Celestial Glass was the purple
 * default); one this build doesn't know reads as the default, Purple.
 */
fun themeIdOf(stored: String?): ThemeId = ThemeId.entries.find { it.name == stored } ?: when (stored) {
    "CELESTIAL_Q" -> ThemeId.MIDNIGHT; "CELESTIAL_PLUS" -> ThemeId.OCEAN; "CELESTIAL_RETRO" -> ThemeId.NEON; "TV_FRIEND" -> ThemeId.DAYLIGHT
    "TELETEXT" -> ThemeId.TERMINAL; "LIQUID_GLASS" -> ThemeId.FROST; "XCUBE_180" -> ThemeId.LIME; "GAMESTATION" -> ThemeId.INDIGO
    else -> ThemeId.PURPLE
}

/** Accent Colour (Appearance): the highlight colour over the theme's own. [accent] null = the theme's own. */
enum class ThemeColour(val label: String, @StringRes val labelRes: Int, val accent: Long?) {
    DEFAULT("Default", R.string.set_a_colour_default, null),
    PURPLE("Purple", R.string.set_a_colour_purple, 0xFF8B5CF6),
    TEAL("Teal", R.string.set_a_colour_teal, 0xFF14B8A6),
    GREEN("Green", R.string.set_a_colour_green, 0xFF22C55E),
    RED("Red", R.string.set_a_colour_red, 0xFFEF4444),
    GRAPHITE("Graphite", R.string.set_a_colour_graphite, 0xFF94A3B8),
    /** The colour typed in [AppSettings.customColours]. */
    CUSTOM("Custom", R.string.set_a_colour_custom, null),
}

/** #92: [AppSettings.customColours] parsed; null = not set (or not a 6-digit hex colour). */
data class CustomColours(val accent: Long?, val background: Long?, val text: Long?, val accentText: Long?) {
    fun encode() = listOf(accent, background, text, accentText).joinToString(",") { c -> c?.let { "%06X".format(it and 0xFFFFFF) }.orEmpty() }
    companion object {
        fun parse(s: String): CustomColours {
            val v = s.split(',').map { hex(it) }
            return CustomColours(v.getOrNull(0), v.getOrNull(1), v.getOrNull(2), v.getOrNull(3))
        }
        /** "#E5A00D", "e5a00d" → 0xFFE5A00D; anything else null. */
        fun hex(s: String): Long? = s.trim().removePrefix("#").takeIf { it.length == 6 }?.toLongOrNull(16)?.let { it or 0xFF000000 }
    }
}

enum class AudioDecoder { HARDWARE, SOFTWARE }

/** Picture & Sound › Volume Boost: how much louder than the TV's own volume, in Android's millibels (100 = 1 dB). */
enum class VolumeBoost(val millibels: Int) { OFF(0), LOW(500), MEDIUM(1000), HIGH(1500) }

/** Where a channel logo can come from; the setting is an order of these (first available wins). */
enum class LogoKind(val label: String, @StringRes val labelRes: Int) {
    PLAYLIST("Playlist", R.string.set_a_logo_playlist), OPEN_SOURCE("Open-source logos", R.string.set_a_logo_open_source), PACK("My logo pack", R.string.set_a_logo_pack),
    /** The icon in the channel's guide (XMLTV), e.g. from Your EPG sources (issue #4). */
    EPG("EPG logos", R.string.set_a_logo_epg)
}

/** Where the guide can come from; the setting is an order of these (spec §5.1, reversible since 2026-11-12). */
enum class GuideKind(val label: String, @StringRes val labelRes: Int) {
    PLAYLIST("Playlist", R.string.set_a_guide_playlist), USER("Your EPG sources", R.string.set_a_guide_user), OPEN_SOURCE("Open-source guide", R.string.set_a_guide_open_source)
}

val DEFAULT_LOGO_ORDER = listOf(LogoKind.PLAYLIST, LogoKind.OPEN_SOURCE)
val DEFAULT_GUIDE_ORDER = listOf(GuideKind.PLAYLIST, GuideKind.USER, GuideKind.OPEN_SOURCE)

/**
 * An order saved before "Your EPG sources" was its own kind (2026-11-17): those sources ranked with the playlist's,
 * so the new kind goes right after Playlist (nothing changes), or last when Playlist wasn't in the order.
 */
fun withUserGuides(old: List<GuideKind>): List<GuideKind> = when {
    GuideKind.USER in old -> old
    GuideKind.PLAYLIST in old -> old.toMutableList().apply { add(indexOf(GuideKind.PLAYLIST) + 1, GuideKind.USER) }
    else -> old + GuideKind.USER
}

val EPG_INTERVALS = listOf(6, 12, 24, 48)
val START_EARLY = listOf(0, 1, 2, 5, 10)
val END_LATE = listOf(0, 2, 5, 10, 15, 30)

/** App-wide settings (spec §2.1). Per-playlist data lives in Room. */
/** Guide header size: a smaller header leaves the guide taller. */
/** Clock in the full-screen player. */
enum class PlayerClock(val label: String, @StringRes val labelRes: Int) {
    OFF("Off", R.string.set_a_clock_off), LIVE("On (Live TV only)", R.string.set_a_clock_live), ALL("On (Universal)", R.string.set_a_clock_all)
}

/** Which corner of the full-screen player holds the clock. */
enum class PlayerClockCorner(val label: String, @StringRes val labelRes: Int) {
    TOP_RIGHT("Top right", R.string.set_a_corner_top_right), TOP_LEFT("Top left", R.string.set_a_corner_top_left),
    BOTTOM_RIGHT("Bottom right", R.string.set_a_corner_bottom_right), BOTTOM_LEFT("Bottom left", R.string.set_a_corner_bottom_left)
}

/** Full-screen picture shape: the stream's own, forced 16:9 or 4:3, or zoomed to fill the screen. */
enum class VideoAspect(val label: String, @StringRes val labelRes: Int) {
    AUTO("Auto", R.string.set_a_aspect_auto), WIDE("16:9", R.string.set_a_aspect_wide), STANDARD("4:3", R.string.set_a_aspect_standard), FILL("Fill", R.string.set_a_aspect_fill)
}

/** How a merged channel picks which of its sources to play. */
enum class MergeBy(@StringRes val labelRes: Int) { RESOLUTION(R.string.set_a_merge_by_resolution), LATENCY(R.string.set_a_merge_by_latency) }

enum class HeaderSize(val label: String, @StringRes val labelRes: Int) {
    LARGE("Large", R.string.set_a_size_large), MEDIUM("Medium", R.string.set_a_size_medium), SMALL("Small", R.string.set_a_size_small)
}

/** Scales programme, channel and movie/series titles (Appearance › Title size). */
enum class TitleSize(val label: String, @StringRes val labelRes: Int, val scale: Float) {
    LARGE("Large", R.string.set_a_size_large, 1f), MEDIUM("Medium", R.string.set_a_size_medium, .85f), SMALL("Small", R.string.set_a_size_small, .72f)
}

/** Scales all TV guide text, on top of Title size (Appearance › Live TV › Text size); short rows still cap it to fit. */
enum class EpgTextSize(@StringRes val labelRes: Int, val scale: Float) {
    XLARGE(R.string.set_a_size_xlarge, 1.2f), LARGE(R.string.set_a_size_large, 1.1f), MEDIUM(R.string.set_a_size_medium, 1f), SMALL(R.string.set_a_size_small, .88f)
}

/** Channel Name Width: how many times the usual channel column the guide gives to names. */
enum class ChannelNameWidth(@StringRes val labelRes: Int, val scale: Float) {
    SMALL(R.string.set_a_size_small, .75f), MEDIUM(R.string.set_a_size_medium, 1f), LARGE(R.string.set_a_size_large, 1.5f), XLARGE(R.string.set_a_size_xlarge, 2f);

    /** Wide enough that the name is also shown beside the logo at the top. */
    val wide get() = scale > 1f
}

/** Channel logo in the guide header and the info overlay (Appearance › Live TV, #80). */
enum class LogoSize(@StringRes val labelRes: Int, val scale: Float) { MEDIUM(R.string.set_a_size_medium, 1f), LARGE(R.string.set_a_size_large, 1.35f), XLARGE(R.string.set_a_size_xlarge, 1.8f) }

/** Settings › Channels › Channel display: what the TV guide's channel column shows. */
enum class GuideChannelDisplay(@StringRes val labelRes: Int) { NAME(R.string.set_a_guide_display_name), LOGO(R.string.set_a_guide_display_logo), BOTH(R.string.set_a_guide_display_both) }

/** An arrow key while live TV plays full screen (#21). */
enum class Dpad { UP, DOWN, LEFT, RIGHT }

/** What an arrow does full screen; DEFAULT = what Change channel with / View Previous Channel With set. */
enum class DpadAction(@StringRes val labelRes: Int) {
    DEFAULT(R.string.set_b_dpad_default),
    /** Saved before 26 Nov: direction from the arrow; [dpadAction] turns them into the named ones below. Not offered. */
    CHANNEL(R.string.set_b_dpad_channel), PREVIOUS(R.string.set_b_dpad_previous),
    CHANNEL_PREV(R.string.set_b_dpad_channel_prev), CHANNEL_NEXT(R.string.set_b_dpad_channel_next),
    WATCHED_BACK(R.string.set_b_dpad_watched_back), WATCHED_FORWARD(R.string.set_b_dpad_watched_forward),
    GUIDE(R.string.live_tv_guide), CATEGORIES(R.string.set_a_page_categories), INFO(R.string.set_b_dpad_info),
    SETTINGS(R.string.set_b_settings), MULTI_WATCH(R.string.multi_add), NOTHING(R.string.set_b_dpad_nothing),
}

/** "LEFT=GUIDE,UP=INFO" → the arrows set; unknown names are skipped, so an old or hand-edited value can't break the keys. */
fun parseDpadKeys(s: String): Map<Dpad, DpadAction> = s.split(',').mapNotNull { kv ->
    val k = Dpad.entries.find { it.name == kv.substringBefore('=') } ?: return@mapNotNull null
    val a = DpadAction.entries.find { it.name == kv.substringAfter('=', "") } ?: return@mapNotNull null
    k to a
}.toMap()

fun Map<Dpad, DpadAction>.encodeDpadKeys() = filterValues { it != DpadAction.DEFAULT }.entries.joinToString(",") { "${it.key.name}=${it.value.name}" }

/** [key]'s action; DEFAULT becomes CHANNEL on the change-channel pair and PREVIOUS on the other, as before #21. */
fun dpadAction(key: Dpad, zapLeftRight: Boolean, custom: Map<Dpad, DpadAction>): DpadAction =
    when (val a = custom[key]?.takeIf { it != DpadAction.DEFAULT } ?: if ((key == Dpad.LEFT || key == Dpad.RIGHT) == zapLeftRight) DpadAction.CHANNEL else DpadAction.PREVIOUS) {
        // Up/Left went down the list (and forward through watched channels); Down/Right up it (and back).
        DpadAction.CHANNEL -> if (key.delta < 0) DpadAction.CHANNEL_PREV else DpadAction.CHANNEL_NEXT
        DpadAction.PREVIOUS -> if (key.delta < 0) DpadAction.WATCHED_FORWARD else DpadAction.WATCHED_BACK
        else -> a
    }

/** The choices offered for an arrow (the old direction-less ones are left out). */
val DPAD_CHOICES = DpadAction.entries - DpadAction.DEFAULT - DpadAction.CHANNEL - DpadAction.PREVIOUS

/** -1 for Up and Left, 1 for Down and Right (the zap and previous-channel step). */
val Dpad.delta get() = if (this == Dpad.UP || this == Dpad.LEFT) -1 else 1

/** A channel's key for [AppSettings.channelAudioDelays]: its playlist and its id there (kept across playlist updates). */
fun channelDelayKey(providerId: Long, remoteId: String) = "$providerId:$remoteId"
/** "key=ms" lines (M3U ids are links, which may hold "=" or ";" but never a line break). */
fun parseChannelDelays(s: String): Map<String, Int> = s.lines().mapNotNull { l ->
    l.substringBeforeLast('=', "").takeIf { it.isNotEmpty() }?.let { k -> l.substringAfterLast('=').toIntOrNull()?.let { k to it } }
}.toMap()
fun Map<String, Int>.encodeChannelDelays() = entries.joinToString("\n") { "${it.key}=${it.value}" }

/** Settings › Movies & Series › Sort by: one order for every movie and series list (issue #11). */
/** Appearance › Opening animation. */
enum class OpeningStyle(@StringRes val labelRes: Int) {
    SWITCH_ON(R.string.set_a_opening_switch), BROADCAST(R.string.set_a_opening_broadcast), COMET(R.string.set_a_opening_comet),
    NEON(R.string.set_a_opening_neon), SPARK(R.string.set_a_opening_spark), MOSAIC(R.string.set_a_opening_mosaic),
}

/** The sounds for the opening animation; Windows reads these names from a backup. */
enum class OpeningSound(@StringRes val labelRes: Int, @androidx.annotation.RawRes val raw: Int) {
    SWELL(R.string.set_a_sound_swell, R.raw.opening_swell), MARIMBA(R.string.set_a_sound_marimba, R.raw.opening_marimba),
    SPARKLE(R.string.set_a_sound_sparkle, R.raw.opening_sparkle), WHOOSH(R.string.set_a_sound_whoosh, R.raw.opening_whoosh),
    SWITCH_ON(R.string.set_a_opening_switch, R.raw.opening_switch_on), OLD_TV(R.string.set_a_sound_oldtv, R.raw.opening_old_tv),
}

enum class VodSort(@StringRes val labelRes: Int) { PLAYLIST(R.string.set_b_vod_sort_playlist), AZ(R.string.set_b_vod_sort_az), ADDED(R.string.set_b_vod_sort_added) }

data class AppSettings(
    val theme: ThemeId = ThemeId.PURPLE,
    val autoplayOnScroll: Boolean = false,
    val audioDecoder: AudioDecoder = AudioDecoder.SOFTWARE,
    val lastChannelOnStart: Boolean = true,
    val confirmExit: Boolean = true,
    val startOnBoot: Boolean = false,
    val epgUpdateIntervalHours: Int = 12,
    val epgUpdateOnStart: Boolean = false,
    val epgUpdateOnPlaylistChange: Boolean = true,
    val epgDaysToKeep: Int = 7,
    val epgPastDays: Int = 1,
    val lastLiveChannelId: Long? = null,
    val matchTvLanguage: Boolean = false,
    val logoOrder: List<LogoKind> = DEFAULT_LOGO_ORDER,
    /** Open-source logos' countries (tv-logos folders, data.logos.LOGO_FOLDERS); null = Automatic. */
    val logoCountries: Set<String>? = null,
    val guideOrder: List<GuideKind> = DEFAULT_GUIDE_ORDER,
    val borrowSiblingGuide: Boolean = true,
    val hideHeaderChannels: Boolean = false,
    /** Channel names lose superscript / circled letters and symbols (ᴿᴬᵂ, ⓋⒾⓅ, ◉). */
    val removeNameSymbols: Boolean = false,
    /** Show channel names written all in capitals in ordinary case. */
    val capitaliseNames: Boolean = false,
    val themeColour: ThemeColour = ThemeColour.DEFAULT,
    /** Interface Size: the whole app bigger or smaller, 80 to 115 percent (as on Windows). */
    val interfaceSizePercent: Int = 100,
    /** Celestial Glass / Liquid Glass: near-black versions of the theme colour. */
    val themeDark: Boolean = false,
    /** The clock at the top of the screen. */
    val showDateTime: Boolean = true,
    /** The date beside that clock. */
    val showDate: Boolean = true,
    val showPing: Boolean = false,
    /** #164: the LIVE tag over the guide preview. */
    val showLiveBadge: Boolean = true,
    /** The "Recently watched" category in the TV guide. */
    val showRecent: Boolean = true,
    /** The "All channels" category in the TV guide. */
    val allChannels: Boolean = false,
    /** Channels are numbered by their place in the list shown (1, 2, 3…), and the number buttons follow that. */
    val numberPerCategory: Boolean = false,
    /** Holding Up/Down in a category rail jumps to the top/bottom or the next playlist (#35); off = it scrolls row by row. */
    val railHoldJump: Boolean = true,
    /** #129: the hold jump is on Left/Right instead of Up/Down (only with [railHoldJump]). */
    val railHoldSides: Boolean = false,
    /** #124: the rail also shows genres (Sports, News, Kids…) gathering the playlist categories named for them. */
    val genreGroups: Boolean = true,
    /** #133: OnlineSubs name: where movies and series look for subtitles online. */
    val onlineSubs: String = "OFF",
    /** #132: your categories from every playlist in use show in every playlist's guide (they can hold channels from several playlists). */
    val globalGroups: Boolean = true,
    /** For a box that leaves the picture in the preview's corner in full screen. Off: the move has no black pause. */
    val restartVideoFullScreen: Boolean = false,
    /** #92: Theme colour › Custom: "accent,background,text,accentText" as RRGGBB hex, each may be empty (= the theme's own). */
    val customColours: String = "",
    /** #118: the other playlists' sections in the live category list; off = only this playlist, and its header row picks another. */
    val railOtherPlaylists: Boolean = true,
    /** #116: how dates show beside the clock (was a month-first switch). */
    val dateFormat: DateFormat = DateFormat.DM,
    /** #116: 12-hour times as 11:20pm instead of 11.20pm. */
    val clock12Colon: Boolean = false,
    /** #136: the guide's playlist categories in A–Z order instead of the playlist's (or the hand-moved) order. */
    val categoriesAz: Boolean = false,
    /** Channel rows the Celestial/Liquid Glass guide shows: one of [guideRowChoices] for the header size. */
    val guideRows: Int = 5,
    /** Channel names and programme titles may wrap onto 2 lines in the guide grid. */
    val multiLineGuide: Boolean = false,
    /** Twice the guide's channel column, and the channel name beside the header logo (#20). */
    /** How much of the guide the channel names get. */
    val channelNameWidth: ChannelNameWidth = ChannelNameWidth.LARGE,
    /** #57: ▶ before the playing channel's name in the guide. */
    val markPlaying: Boolean = false,
    /** #105 / #106: the playlist's name in the player overlay / the guide's header (off by default). */
    val playlistInPlayer: Boolean = false,
    val playlistInGuide: Boolean = false,
    /** #101: Celestial Glass / Liquid Glass keep the category list on the left of the guide (off by default). */
    val railDocked: Boolean = false,
    /** The menu (top bar or TV Friend's side menu) fades out until focus moves onto it, like an auto-hiding taskbar. */
    val autoHideMenu: Boolean = false,
    /** Alternative UI: the menu is put away and slides out from the left, in place of the top bar (off by default). */
    val alternativeUi: Boolean = false,
    /** #146: moving onto a category in the list shows its channels in the guide straight away, without OK. */
    val railOpenOnFocus: Boolean = false,
    /** Series: the next episode starts when one ends (#71); the Next episode button counts down to it. */
    val autoplayNext: Boolean = true,
    /** Back leaves a film or an episode playing, as live TV does, with a Stop button. */
    val keepPlayingVod: Boolean = true,
    /** "Mark watched" on films and episodes. What is watched to the end is marked without it. */
    val markWatchedButtons: Boolean = false,
    /** On a film's or series' own page, what is still playing shows in place of the cover art. It is heard either way. */
    val titlePageVideo: Boolean = false,
    /** Live pause (#79): minutes of the channel watched kept on disk; 0 = off. */
    val timeshiftMinutes: Int = 0,
    /** #131: where live pause keeps the channel: this box, the Recording USB drive or the Recording network share. */
    val shiftTo: dev.blune.tellie.recording.RecStorage = dev.blune.tellie.recording.RecStorage.INTERNAL,
    /** Multi-Watch as picture in picture (#81); off = tiles. */
    val multiPip: Boolean = false,
    /** Movies and series open in another video player app (#77). */
    val externalPlayer: Boolean = false,
    /** Movies and series start with subtitles in [subtitleLanguage] when the file has that language. */
    val subtitlesOn: Boolean = false,
    /** ISO 639-1 code; null = the TV's language. */
    val subtitleLanguage: String? = null,
    /** Folder backups are saved to (absolute path; needs all files access). Null = Downloads. Not backed up: per box. */
    val backupFolder: String? = null,
    /** Record and Stop Recording in the live player's menu; recording from the guide still works without them. */
    val recordButtons: Boolean = true,
    /** The Home tab, and whether the app opens there when it isn't going back to the last channel. */
    val homePage: Boolean = false,
    /** The Home page's rows in the order wanted ([homeRowOrder]), and those switched off. */
    val homeRows: String = "",
    val hiddenHomeRows: Set<String> = emptySet(),
    /** Tabs taken off the top menu, and names given to them as "MOVIES=Films". */
    val hiddenTabs: Set<String> = emptySet(),
    val tabNames: Set<String> = emptySet(),
    /** Recording rules ([dev.blune.tellie.recording.RecordingRule.encode]) and the showings cancelled by hand, which they leave alone. */
    val recordingRules: Set<String> = emptySet(),
    val recordingSkips: Set<String> = emptySet(),
    val recordingOn: Boolean = true,
    val recordTo: dev.blune.tellie.recording.RecStorage = dev.blune.tellie.recording.RecStorage.INTERNAL,
    /** The chosen USB drive's recordings folder; null = the first drive found. Not backed up: per box. */
    val recordUsbPath: String? = null,
    val startEarlyMin: Int = 2,
    val endLateMin: Int = 5,
    val keepAwake: Boolean = true,
    val smbServer: String = "",
    val smbShare: String = "",
    val smbFolder: String = "",
    val smbUser: String = "",
    /** Stored encrypted (Secrets); never backed up. */
    val smbPassword: String = "",
    /** #133: the user's OpenSubtitles/SubDL API key. Encrypted, not backed up (like smbPassword). */
    val onlineSubsKey: String = "",
    /** The user's own TMDB key. Encrypted, not backed up. */
    val tmdbKey: String = "",
    val tmdbRatings: Boolean = false,
    /** Genre categories on Movies and Series, from TMDB. */
    val tmdbGenres: Boolean = false,
    val tmdbTrending: Boolean = true,
    /** Genres and Trending are filled from every playlist in use, not only the one on screen. */
    val tmdbAllPlaylists: Boolean = true,
    /** Pictures, names and roles from TMDB on film pages (with a key). */
    val tmdbCast: Boolean = true,
    /** Live full screen: Left/Right zaps (Left = previous) instead of Up/Down. */
    val zapLeftRight: Boolean = false,
    /** Arrow actions full screen (#21), as [encodeDpadKeys] writes them; "" = every arrow DEFAULT. */
    val dpadKeys: String = "",
    /** Back in the live TV guide opens the playing channel full screen instead of going to the menu. */
    val backToFullScreen: Boolean = false,
    /** Back in a guide with a category rail opens the rail; Back there goes on to the menu (#31). Only while [backToFullScreen] is off. */
    val backToCategories: Boolean = false,
    /** Holding Back in the live TV guide does what a tap doesn't (full screen or the menu). */
    val holdBackOther: Boolean = true,
    /** A reminder also changes to its channel when the programme starts. */
    val reminderSwitchesChannel: Boolean = false,
    /** Down on the last guide channel goes to the first. A held key stops at either end. */
    val wrapChannelList: Boolean = true,
    /** Movies and Series show a row of the newest titles. */
    val showRecentlyAdded: Boolean = true,
    /** Seconds the skip keys jump (5, 10, 15, 30 or 60). */
    val skipSeconds: Int = 10,
    /** The same for catch-up (0 = as for films) and for paused live TV. */
    val skipSecondsCatchUp: Int = 0,
    val skipSecondsLive: Int = 30,
    /** Fast forward and rewind jump by [skipSecondsLive] in paused live TV; off, they scan at 2x to 4x. */
    val liveFfSkips: Boolean = false,
    val showChannelCount: Boolean = true,
    val showNavHints: Boolean = true,
    /** Minutes without a key press in the live TV guide before the playing channel goes full screen; 0 = never. */
    val guideTimeoutMin: Int = 0,
    /** Seconds a long programme description waits at each end before it scrolls. */
    val descScrollSec: Int = 3,
    /** Sort by for Favourites (categories keep theirs in the database); null = not picked yet (see ChannelSort). */
    val favouritesSortBy: dev.blune.tellie.data.db.SortBy? = null,
    val showChannelNumbers: Boolean = true,
    /** 13:05 instead of 1.05pm. */
    val clock24h: Boolean = true,
    val playerClock: PlayerClock = PlayerClock.OFF,
    val playerClockCorner: PlayerClockCorner = PlayerClockCorner.TOP_RIGHT,
    val liveSubtitlesOn: Boolean = false,
    val videoAspect: VideoAspect = VideoAspect.AUTO,
    /** Settings › Channels › Merge channels, and its Merge options (each playlist also has its own switch). */
    val mergeChannels: Boolean = false,
    val mergeAcross: Boolean = false,
    val mergeBy: MergeBy = MergeBy.RESOLUTION,
    val vodTwoRows: Boolean = false,
    val titleSize: TitleSize = TitleSize.LARGE,
    val vodTitleSize: TitleSize = TitleSize.LARGE,
    val epgTextSize: EpgTextSize = EpgTextSize.MEDIUM,
    val logoSize: LogoSize = LogoSize.MEDIUM,
    val guideDisplay: GuideChannelDisplay = GuideChannelDisplay.NAME,
    val vodSort: VodSort = VodSort.PLAYLIST,
    /** Parental controls (App behaviour); [parentalPin] and [parentalWord] are hashes (Pin.hash), never the PIN itself. */
    val parentalOn: Boolean = false,
    val parentalPin: String? = null,
    val parentalWord: String? = null,
    val ageLimit: dev.blune.tellie.data.parental.AgeLimit = dev.blune.tellie.data.parental.AgeLimit.A12,
    val unlockFor: dev.blune.tellie.data.parental.UnlockFor = dev.blune.tellie.data.parental.UnlockFor.APP,
    /** #141: programmes and films with no age rating need the PIN too. */
    val lockUnrated: Boolean = false,
    /** The PIN is needed to open the app at all, not only what is locked. */
    val lockApp: Boolean = false,
    /** #142: opening Settings needs the PIN. */
    val lockSettings: Boolean = false,
    /** Leave adult (XXX) categories and tagged titles out of the lists and search. */
    val hideAdult: Boolean = false,
    /** Playback › Catch-up: off hides every catch-up control, even on channels that have it. */
    val catchUpOn: Boolean = true,
    val headerSize: HeaderSize = HeaderSize.LARGE,
    val previewFade: Boolean = true,
    /** Other themes' [look]s by theme name, so a glass theme's colour/header/rows don't carry to another theme. */
    val themeLooks: Map<String, String> = emptyMap(),
    /** Open-source guide files (URLs) turned off in EPG sources: kept in the list, never imported or matched. */
    val guidesOff: Set<String> = emptySet(),
    /** New themes ([ThemeId.isNew]) highlighted once in the theme list: their NEW! badge is gone. By name. */
    val seenThemes: Set<String> = emptySet(),
    /** Settings › Playlists & servers › Update playlists every: each playlist is synced again once this old. */
    val playlistUpdateHours: Int = 24,
    /** Media servers › Update media servers every (was shared with playlists until 1.2; starts from the playlists' value). */
    val serverUpdateHours: Int = 24,
    /** SportsHub (#26): its tab after Recordings; nothing is fetched until the screen opens. */
    val sportsTab: Boolean = true,
    /** SportsHub › Spoiler-free (#90): scores, results and match events hidden. */
    val spoilerFree: Boolean = false,
    /** SportsHub › Game reminders (#96): a popup before a followed team's game; ESPN is then asked while the app is open. */
    val sportsReminders: Boolean = false,
    /** Playback › Match frame rate (#100): full screen asks the TV for a mode at the stream's rate (25 fps → 50 Hz). */
    val matchFrameRate: Boolean = false,
    /** Playback › OK opens full screen (#97): one OK on a channel goes full screen, no preview first. */
    val okFullScreen: Boolean = false,
    /** App behaviour › home screen (#67): the TV's Play Next row shows the last channel / movies and series part-way. */
    val homeLive: Boolean = true,
    val homeVod: Boolean = true,
    /** TV guide › Event channels: name as guide (off by default); and the channels set to it by hand ("providerId:remoteId"). */
    val nameGuideAuto: Boolean = false,
    val nameGuideChannels: Set<String> = emptySet(),
    /** Movies & Series › Show Movies & Series tabs (#95): off for live-TV-only use. */
    val vodTabs: Boolean = true,
    /** #134: Movies and Series' All is one poster grid of every shown category, in [vodSort] order, instead of a row per category. */
    val vodAllOneList: Boolean = false,
    /** Sport keys (data.sports.Sport.key) Change sport cycles through. */
    val sports: Set<String> = dev.blune.tellie.data.sports.Sport.entries.map { it.key }.toSet(),
    /** The sport SportsHub shows. */
    val sportsSport: String = "soccer",
    /** Followed leagues ("soccer/eng.1") and favourite teams ("soccer:362:Aston Villa"). */
    val sportsLeagues: Set<String> = emptySet(),
    /** The order competitions were moved into (league ids); those not named follow, followed ones first. */
    val sportsLeagueOrder: List<String> = emptyList(),
    val sportsTeams: Set<String> = emptySet(),
    val sportsPreviewFade: Boolean = true,
    /** A favourite team's finished game stays in the favourites box (off: it moves to the league list). */
    val sportsTeamResults: Boolean = false,
    /** A SportsHub card in focus for a moment switches the preview to its game; off: only the card menu's Preview does. */
    val sportsFocusPreview: Boolean = true,
    /** Scoreboard on the picture (Tellie): scores and the league table over live TV. [scoreboardOn] is the button; Blue on the remote toggles it. */
    val scoreboardOn: Boolean = false,
    /** "Right" or "Left". */ val scoreboardSide: String = "Right",
    /** "Both", "Scores" or "Table". */ val scoreboardShow: String = "Both",
    /** The table as the scores would leave it, not ESPN's own, which waits for games to end. */ val scoreboardLiveTable: Boolean = true,
    /** Games in other leagues that are live or about to start. */ val scoreboardOtherLeagues: Boolean = true,
    /** League id ("soccer/eng.1"); empty = the watched game's league. */ val scoreboardLeague: String = "",
    val scoreboardRows: Int = 10,
    /** 70..150. */ val scoreboardSizePercent: Int = 100,
    /** #52 Audio sync, -1000..1000 ms in 50 ms steps; + = sound later. */
    val audioDelayMs: Int = 0,
    /** Audio sync per live channel, overriding [audioDelayMs]: see [parseChannelDelays]. */
    val channelAudioDelays: String = "",
    /** #53 Buffer before playing, seconds; 0 = default. */
    val bufferSeconds: Int = 0,
    /** The custom category or Favourites [lastLiveChannelId] was played from (#63); null = its own category. */
    val lastLiveEntryKey: String? = null,
    /** With [lastChannelOnStart]: open on the first favourite instead of the last channel. */
    val startOnFavourite: Boolean = true,
    /** In full screen Live TV, Back flips between the last two channels. */
    val backLastChannel: Boolean = false,
    /** The dark box behind subtitles; off = white text with a black outline. */
    val subtitleBackground: Boolean = true,
    /** Sound language for films and series; null = the file's own. */
    val vodAudioLanguage: String? = null,
    /** Hide tags such as "TOP -" or "UK:" at the start of film and series titles. */
    val removeTitlePrefixes: Boolean = false,
    /** Remote buttons the user gave an action (RemoteButtons.kt): "keycode:ACTION,…". */
    val remoteButtons: String = "",
    /** Typing a channel number changes channel; off, the number buttons can be given actions. */
    val numberButtonsForChannels: Boolean = true,
    /** Titles and descriptions too long for their space move; off, they end in "…". */
    val scrollLongText: Boolean = true,
    /** What plays when the app opens from cold. */
    val openingStyle: OpeningStyle = OpeningStyle.SWITCH_ON,
    /** Whether a sound is heard with the opening animation, and which. */
    val openingSoundOn: Boolean = false,
    val openingTune: OpeningSound = OpeningSound.SWELL,
    val volumeBoost: VolumeBoost = VolumeBoost.OFF,
    /** Off: the purple logo with every theme, in the menus and the opening animation. */
    val logoMatchesTheme: Boolean = true,
) {
    /** The per-theme appearance: colour, mode, guide rows, header size, preview fade. */
    fun look() = listOf(themeColour.name, themeDark, guideRows, headerSize.name, previewFade).joinToString(";")

    /** Switch theme (one layout; only the colours change). */
    /** The theme whose logo is shown. */
    val logoTheme: ThemeId get() = if (logoMatchesTheme) theme else ThemeId.PURPLE

    fun withTheme(t: ThemeId): AppSettings = if (t == theme) this else copy(theme = t)

    /** Header size change: Channels in guide follows, so the guide keeps about the same row height. */
    fun withHeader(h: HeaderSize): AppSettings {
        val liquid = false
        val n = Math.round(guideRows / headerRowFactor(headerSize, liquid) * headerRowFactor(h, liquid))
        val choices = guideRowChoices(h, liquid)
        return copy(headerSize = h, guideRows = n.coerceIn(choices.first(), choices.last()))
    }

    /** Appearance › Reset: every Appearance setting (all themes' looks too) back to its default. */
    fun resetAppearance() = AppSettings().let { d ->
        copy(theme = d.theme, themeColour = d.themeColour, themeDark = d.themeDark, guideRows = d.guideRows, headerSize = d.headerSize,
            previewFade = d.previewFade, themeLooks = emptyMap(), multiLineGuide = d.multiLineGuide, channelNameWidth = d.channelNameWidth, markPlaying = d.markPlaying, playlistInPlayer = d.playlistInPlayer, playlistInGuide = d.playlistInGuide, railDocked = d.railDocked, autoHideMenu = d.autoHideMenu, alternativeUi = d.alternativeUi, showDateTime = d.showDateTime,
            showDate = d.showDate, clock24h = d.clock24h, playerClock = d.playerClock, epgTextSize = d.epgTextSize, logoSize = d.logoSize, customColours = d.customColours, clock12Colon = d.clock12Colon, dateFormat = d.dateFormat)
    }

    fun clamped() = copy(
        epgUpdateIntervalHours = epgUpdateIntervalHours.takeIf { it in EPG_INTERVALS } ?: 12,
        playlistUpdateHours = playlistUpdateHours.takeIf { it in EPG_INTERVALS } ?: 24,
        serverUpdateHours = serverUpdateHours.takeIf { it in EPG_INTERVALS } ?: 24,
        epgDaysToKeep = epgDaysToKeep.coerceIn(1, 14),
        scoreboardRows = scoreboardRows.coerceIn(3, 20), scoreboardSizePercent = scoreboardSizePercent.coerceIn(70, 150),
        scoreboardSide = if (scoreboardSide == "Left") "Left" else "Right", scoreboardShow = scoreboardShow.takeIf { it in listOf("Both", "Scores", "Table") } ?: "Both",
        epgPastDays = epgPastDays.coerceIn(0, 7),
        startEarlyMin = startEarlyMin.takeIf { it in START_EARLY } ?: 2,
        endLateMin = endLateMin.takeIf { it in END_LATE } ?: 5,
        guideRows = guideRows.coerceIn(GUIDE_ROWS.first(), 15),
    )
}

/** Channels in guide choices with the Large header. */
val GUIDE_ROWS = listOf(5, 6, 7, 8, 9)

/**
 * How many more rows a header size fits than Large, on a 540dp-tall TV (1080p): the grid starts [shift] higher
 * (LiveGuideScreen: grid top 306dp Glass / 334dp Liquid, 12dp foot).
 */
fun headerRowFactor(h: HeaderSize, liquid: Boolean): Float {
    val area = 540f - (if (liquid) 334f else 306f) - 12f
    return (area + headerShiftDp(h)) / area
}

fun headerShiftDp(h: HeaderSize) = when (h) { HeaderSize.LARGE -> 0f; HeaderSize.MEDIUM -> 70f; HeaderSize.SMALL -> 130f }

/** Large's 5–9 rows, scaled to the header size (e.g. Small in Celestial Glass: 8–14). */
fun guideRowChoices(h: HeaderSize, liquid: Boolean): List<Int> =
    headerRowFactor(h, liquid).let { f -> (Math.round(GUIDE_ROWS.first() * f)..Math.round(GUIDE_ROWS.last() * f)).toList() }

/** The Subtitle language choices besides "TV language" (ISO 639-1); shown sorted by display name. */
val SUBTITLE_LANGUAGES = listOf("ar", "bg", "cs", "da", "de", "el", "en", "es", "et", "fa", "fi", "fr", "he", "hi", "hr",
    "hu", "id", "it", "ja", "ko", "nl", "no", "pl", "pt", "ro", "ru", "sk", "sv", "th", "tr")

/** Appearance › Date format: [pattern] for java.time, [code] shown in the list before today's date as an example. */
enum class DateFormat(val pattern: String, val code: String) {
    DM("d/M", "dd/mm"), MD("M/d", "mm/dd"), DMY("dd/MM/yy", "dd/mm/yy"), MDY("MM/dd/yy", "mm/dd/yy"),
    D_MON("d MMM", "dd mmm"), MON_D("MMM d", "mmm dd"), D_MON_Y("d MMM yyyy", "dd mmm yyyy"), ISO("yyyy-MM-dd", "yyyy-mm-dd"),
    FULL("EEEE d MMMM yyyy", "dddd dd mmmm yyyy");
    /** For backups read by older versions, which only knew month-first or not. */
    val monthFirst get() = this == MD || this == MDY || this == MON_D
}

/** The sizes Settings › Appearance › Interface Size offers. */
val INTERFACE_SIZES = listOf(80, 90, 100, 115)

/** [AppSettings.interfaceSizePercent] as a multiplier, kept to a range the screens can still lay out in. */
val AppSettings.interfaceScale: Float get() = interfaceSizePercent.coerceIn(80, 115) / 100f
