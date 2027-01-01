package dev.blune.tellie.data.settings

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.MutablePreferences
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map

/** AppSettings in the app's DataStore, alongside ProviderRepository's "active_provider_id". */
class SettingsRepository(private val prefs: DataStore<Preferences>) {
    private val theme = stringPreferencesKey("theme")
    private val themeColour = stringPreferencesKey("theme_colour")
    private val interfaceSize = intPreferencesKey("interface_size")
    private val autoplay = booleanPreferencesKey("autoplay_on_scroll")
    private val okFullScreen = booleanPreferencesKey("ok_full_screen")
    private val decoder = stringPreferencesKey("audio_decoder")
    private val boost = stringPreferencesKey("volume_boost")
    private val logoMatches = booleanPreferencesKey("logo_matches_theme")
    private val audioDelay = intPreferencesKey("audio_delay_ms")
    private val channelAudioDelays = stringPreferencesKey("channel_audio_delays")
    private val bufferSeconds = intPreferencesKey("buffer_seconds")
    private val lastChannelOnStart = booleanPreferencesKey("last_channel_on_start")
    private val startOnFavourite = booleanPreferencesKey("start_favourite_on") // newer name: every install saved "false" while the last channel was the default
    private val backLastChannel = booleanPreferencesKey("back_last_channel")
    private val subtitleBackground = booleanPreferencesKey("subtitle_background")
    private val vodAudioLanguage = stringPreferencesKey("vod_audio_language")
    private val removeTitlePrefixes = booleanPreferencesKey("remove_title_prefixes")
    private val scrollLongText = booleanPreferencesKey("scroll_long_text")
    private val openingStyle = stringPreferencesKey("opening_style")
    private val openingSoundOn = androidx.datastore.preferences.core.booleanPreferencesKey("opening_sound_on")
    private val openingTune = stringPreferencesKey("opening_tune")
    private val remoteButtons = stringPreferencesKey("remote_buttons")
    private val numberButtonsForChannels = booleanPreferencesKey("number_buttons_for_channels")
    private val confirmExit = booleanPreferencesKey("confirm_exit")
    private val zapLeftRight = booleanPreferencesKey("zap_left_right")
    private val dpadKeys = stringPreferencesKey("dpad_keys")
    private val backToFullScreen = booleanPreferencesKey("back_to_full_screen")
    private val backToCategories = booleanPreferencesKey("back_to_categories")
    private val showChannelNumbers = booleanPreferencesKey("show_channel_numbers")
    private val themeDark = booleanPreferencesKey("theme_dark")
    private val clock24h = booleanPreferencesKey("clock_24h")
    private val oldPlayerClock = booleanPreferencesKey("player_clock") // before Live TV only / Universal: true = Universal
    private val playerClock = stringPreferencesKey("player_clock_mode")
    private val playerClockCorner = stringPreferencesKey("player_clock_corner")
    private val showDate = booleanPreferencesKey("show_date")
    private val themeLooks = stringPreferencesKey("theme_looks")
    private val guidesOff = androidx.datastore.preferences.core.stringSetPreferencesKey("guides_off")
    private val seenThemes = androidx.datastore.preferences.core.stringSetPreferencesKey("seen_themes")
    private val sportsTab = booleanPreferencesKey("sports_tab")
    private val vodTabs = booleanPreferencesKey("vod_tabs")
    private val vodAllOneList = booleanPreferencesKey("vod_all_one_list")
    private val spoilerFree = booleanPreferencesKey("spoiler_free")
    private val sportsReminders = booleanPreferencesKey("sports_reminders")
    private val matchFrameRate = booleanPreferencesKey("match_frame_rate")
    private val homeLive = booleanPreferencesKey("home_live")
    private val homeVod = booleanPreferencesKey("home_vod")
    private val nameGuideAuto = booleanPreferencesKey("name_guide_auto")
    private val nameGuideChannels = androidx.datastore.preferences.core.stringSetPreferencesKey("name_guide_channels")
    private val sports = androidx.datastore.preferences.core.stringSetPreferencesKey("sports")
    /** The sports that existed when [sports] was saved: one added since starts switched on. */
    private val sportsKnown = androidx.datastore.preferences.core.stringSetPreferencesKey("sports_known")
    private val sportsSport = stringPreferencesKey("sports_sport")
    private val sportsLeagues = androidx.datastore.preferences.core.stringSetPreferencesKey("sports_leagues")
    private val sportsLeagueOrder = stringPreferencesKey("sports_league_order")
    private val sportsTeams = androidx.datastore.preferences.core.stringSetPreferencesKey("sports_teams")
    private val sportsPreviewFade = booleanPreferencesKey("sports_preview_fade")
    private val sportsTeamResults = booleanPreferencesKey("sports_team_results")
    private val sportsFocusPreview = booleanPreferencesKey("sports_focus_preview")
    private val scoreboardOn = booleanPreferencesKey("scoreboard_on")
    private val scoreboardSide = stringPreferencesKey("scoreboard_side")
    private val scoreboardShow = stringPreferencesKey("scoreboard_show")
    private val scoreboardLiveTable = booleanPreferencesKey("scoreboard_live_table")
    private val scoreboardOtherLeagues = booleanPreferencesKey("scoreboard_other_leagues")
    private val scoreboardLeague = stringPreferencesKey("scoreboard_league")
    private val scoreboardRows = intPreferencesKey("scoreboard_rows")
    private val scoreboardSize = intPreferencesKey("scoreboard_size")
    private val liveSubtitlesOn = booleanPreferencesKey("live_subtitles_on")
    private val videoAspect = stringPreferencesKey("video_aspect")
    private val mergeChannels = booleanPreferencesKey("merge_channels")
    private val mergeAcross = booleanPreferencesKey("merge_across")
    private val mergeBy = stringPreferencesKey("merge_by")
    private val vodTwoRows = booleanPreferencesKey("vod_two_rows")
    private val logoSize = stringPreferencesKey("logo_size")
    private val titleSize = stringPreferencesKey("title_size")
    private val vodTitleSize = stringPreferencesKey("vod_title_size")
    private val epgTextSize = stringPreferencesKey("epg_text_size")
    private val guideLogos = booleanPreferencesKey("guide_logos") // read-only: the pre-"Channel display" switch
    private val guideDisplay = stringPreferencesKey("guide_display")
    private val vodSort = stringPreferencesKey("vod_sort")
    private val parentalOn = booleanPreferencesKey("parental_on")
    private val parentalPin = stringPreferencesKey("parental_pin")
    private val parentalWord = stringPreferencesKey("parental_word")
    private val ageLimit = stringPreferencesKey("age_limit")
    private val unlockFor = stringPreferencesKey("unlock_for")
    private val lockUnrated = booleanPreferencesKey("lock_unrated")
    private val lockSettings = booleanPreferencesKey("lock_settings")
    private val lockApp = booleanPreferencesKey("lock_app")
    private val hideAdult = booleanPreferencesKey("hide_adult")
    private val catchUpOn = booleanPreferencesKey("catch_up_on")
    private val holdBackOther = booleanPreferencesKey("hold_back_other")
    private val reminderSwitchesChannel = booleanPreferencesKey("reminder_switches_channel")
    private val wrapChannelList = booleanPreferencesKey("wrap_channel_list")
    private val showRecentlyAdded = booleanPreferencesKey("show_recently_added")
    private val skipSeconds = intPreferencesKey("skip_seconds")
    private val skipSecondsCatchUp = intPreferencesKey("skip_seconds_catchup")
    private val skipSecondsLive = intPreferencesKey("skip_seconds_live")
    private val liveFfSkips = booleanPreferencesKey("live_ff_skips")
    private val showChannelCount = booleanPreferencesKey("show_channel_count")
    private val showNavHints = booleanPreferencesKey("show_nav_hints")
    private val guideTimeoutMin = intPreferencesKey("guide_timeout_min")
    private val descScrollSec = intPreferencesKey("desc_scroll_sec")
    private val favouritesSortBy = stringPreferencesKey("favourites_sort_by")
    private val headerSize = stringPreferencesKey("header_size")
    private val previewFade = booleanPreferencesKey("preview_fade")
    private val startOnBoot = booleanPreferencesKey("start_on_boot")
    private val interval = intPreferencesKey("epg_update_interval_hours")
    private val playlistHours = intPreferencesKey("playlist_update_hours")
    private val serverHours = intPreferencesKey("server_update_hours")
    private val epgOnStart = booleanPreferencesKey("epg_update_on_start")
    private val epgOnPlaylist = booleanPreferencesKey("epg_update_on_playlist_change")
    private val daysToKeep = intPreferencesKey("epg_days_to_keep")
    private val pastDays = intPreferencesKey("epg_past_days")
    private val lastChannel = longPreferencesKey("last_live_channel_id")
    private val lastEntry = stringPreferencesKey("last_live_entry_key")
    private val matchLanguage = booleanPreferencesKey("match_tv_language")
    private val logoOrder = stringPreferencesKey("logo_order")
    private val logoCountries = androidx.datastore.preferences.core.stringSetPreferencesKey("logo_countries")
    private val guideOrder = stringPreferencesKey("guide_order")
    /** Since "Your EPG sources" became a kind: an order here may leave it out on purpose; one under [guideOrder] predates it. */
    private val guideKinds = stringPreferencesKey("guide_kinds")
    // Single-choice settings before 2026-11-12, read once to seed the orders.
    private val oldLogoSource = stringPreferencesKey("logo_source")
    private val oldGuideSource = stringPreferencesKey("guide_source")
    private val borrowSibling = booleanPreferencesKey("borrow_sibling_guide")
    private val hideHeaders = booleanPreferencesKey("hide_header_channels")
    private val nameSymbols = booleanPreferencesKey("remove_name_symbols")
    private val capitaliseNames = booleanPreferencesKey("capitalise_names")
    private val showDateTime = booleanPreferencesKey("show_date_time")
    private val showPing = booleanPreferencesKey("show_ping")
    private val showRecent = booleanPreferencesKey("show_recent")
    private val showLiveBadge = booleanPreferencesKey("show_live_badge")
    private val railHoldJump = booleanPreferencesKey("rail_hold_jump")
    private val railHoldSides = booleanPreferencesKey("rail_hold_sides")
    private val genreGroups = booleanPreferencesKey("genre_groups")
    private val allChannels = booleanPreferencesKey("all_channels")
    private val numberPerCategory = booleanPreferencesKey("number_per_category")
    private val onlineSubs = stringPreferencesKey("online_subs")
    private val globalGroups = booleanPreferencesKey("global_groups_on") // newer name: every install saved "false" while off was the default
    private val restartVideoFullScreen = booleanPreferencesKey("restart_video_full_screen")
    private val customColours = stringPreferencesKey("custom_colours")
    private val railOtherPlaylists = booleanPreferencesKey("rail_other_playlists")
    private val dateMonthFirst = booleanPreferencesKey("date_month_first") // before Date format: read once to carry month-first over
    private val dateFormat = stringPreferencesKey("date_format")
    private val clock12Colon = booleanPreferencesKey("clock_12_colon")
    private val categoriesAz = booleanPreferencesKey("categories_az")
    private val oldWideGuideNames = booleanPreferencesKey("wide_guide_names") // before the four widths: on = the widest
    private val oldChannelNameWidth = stringPreferencesKey("channel_name_width") // while Medium was the default
    private val channelNameWidth = stringPreferencesKey("channel_name_width_2")
    private val multiPip = booleanPreferencesKey("multi_pip")
    private val timeshiftMinutes = intPreferencesKey("timeshift_minutes")
    private val markPlaying = booleanPreferencesKey("mark_playing")
    private val playlistInPlayer = booleanPreferencesKey("playlist_in_player")
    private val playlistInGuide = booleanPreferencesKey("playlist_in_guide")
    private val railDocked = booleanPreferencesKey("rail_docked")
    private val autoHideMenu = booleanPreferencesKey("auto_hide_menu")
    private val alternativeUi = booleanPreferencesKey("alternative_ui")
    private val railOpenOnFocus = booleanPreferencesKey("rail_open_on_focus")
    private val autoplayNext = booleanPreferencesKey("autoplay_next_episode")
    private val keepPlayingVod = booleanPreferencesKey("keep_playing_vod")
    private val markWatchedButtons = booleanPreferencesKey("mark_watched_buttons")
    private val titlePageVideo = booleanPreferencesKey("title_page_video")
    private val externalPlayer = booleanPreferencesKey("external_player")
    private val guideRows = intPreferencesKey("guide_rows")
    private val multiLineGuide = booleanPreferencesKey("multi_line_guide")
    private val subtitlesOn = booleanPreferencesKey("subtitles_on")
    private val subtitleLanguage = stringPreferencesKey("subtitle_language")
    private val backupFolder = stringPreferencesKey("backup_folder")
    private val recordingOn = booleanPreferencesKey("recording_on")
    private val homePage = booleanPreferencesKey("home_page_on") // not "home_page": that was saved while Home was on by default
    private val homeRows = androidx.datastore.preferences.core.stringPreferencesKey("home_rows")
    private val hiddenHomeRows = androidx.datastore.preferences.core.stringSetPreferencesKey("hidden_home_rows")
    private val hiddenTabs = androidx.datastore.preferences.core.stringSetPreferencesKey("hidden_tabs")
    private val tabNames = androidx.datastore.preferences.core.stringSetPreferencesKey("tab_names")
    private val recordingRules = androidx.datastore.preferences.core.stringSetPreferencesKey("recording_rules")
    private val recordingSkips = androidx.datastore.preferences.core.stringSetPreferencesKey("recording_skips")
    private val recordButtons = booleanPreferencesKey("record_buttons")
    private val recordTo = stringPreferencesKey("record_to")
    private val shiftTo = stringPreferencesKey("shift_to")
    private val recordUsbPath = stringPreferencesKey("record_usb_path")
    private val startEarly = intPreferencesKey("start_early_min")
    private val endLate = intPreferencesKey("end_late_min")
    private val keepAwake = booleanPreferencesKey("keep_awake")
    private val smbServer = stringPreferencesKey("smb_server")
    private val smbShare = stringPreferencesKey("smb_share")
    private val smbFolder = stringPreferencesKey("smb_folder")
    private val smbUser = stringPreferencesKey("smb_user")
    private val smbPassword = stringPreferencesKey("smb_password")
    private val onlineSubsKey = stringPreferencesKey("online_subs_key")
    private val tmdbKey = stringPreferencesKey("tmdb_key")
    private val tmdbRatings = booleanPreferencesKey("tmdb_ratings")
    private val tmdbGenres = booleanPreferencesKey("tmdb_genres")
    private val tmdbTrending = booleanPreferencesKey("tmdb_trending")
    private val tmdbAllPlaylists = booleanPreferencesKey("tmdb_all_playlists")
    private val tmdbCast = booleanPreferencesKey("tmdb_cast")

    val settings: Flow<AppSettings> = prefs.data.map { p -> p.toSettings().also { dev.blune.tellie.data.catalogue.NameCase.on = it.capitaliseNames } }.distinctUntilChanged()

    suspend fun update(change: (AppSettings) -> AppSettings) {
        prefs.edit { p -> p.write(change(p.toSettings()).clamped()) }
    }

    private fun Preferences.toSettings(): AppSettings {
        val d = AppSettings()
        return AppSettings(
            theme = themeIdOf(this[theme]),
            themeColour = ThemeColour.entries.find { it.name == this[themeColour] } ?: d.themeColour,
            interfaceSizePercent = this[interfaceSize] ?: d.interfaceSizePercent,
            autoplayOnScroll = this[autoplay] ?: d.autoplayOnScroll, okFullScreen = this[okFullScreen] ?: d.okFullScreen,
            audioDecoder = this[decoder]?.let { n -> AudioDecoder.entries.find { it.name == n } } ?: d.audioDecoder,
            volumeBoost = this[boost]?.let { n -> VolumeBoost.entries.find { it.name == n } } ?: d.volumeBoost,
            logoMatchesTheme = this[logoMatches] ?: d.logoMatchesTheme,
            audioDelayMs = this[audioDelay] ?: d.audioDelayMs,
            channelAudioDelays = this[channelAudioDelays] ?: d.channelAudioDelays,
            bufferSeconds = this[bufferSeconds] ?: d.bufferSeconds,
            lastChannelOnStart = this[lastChannelOnStart] ?: d.lastChannelOnStart,
            startOnFavourite = this[startOnFavourite] ?: d.startOnFavourite,
            backLastChannel = this[backLastChannel] ?: d.backLastChannel,
            subtitleBackground = this[subtitleBackground] ?: d.subtitleBackground,
            vodAudioLanguage = this[vodAudioLanguage],
            removeTitlePrefixes = this[removeTitlePrefixes] ?: d.removeTitlePrefixes,
            scrollLongText = this[scrollLongText] ?: d.scrollLongText,
            openingStyle = OpeningStyle.entries.find { it.name == this[openingStyle] } ?: d.openingStyle,
            openingSoundOn = this[openingSoundOn] ?: d.openingSoundOn,
            openingTune = OpeningSound.entries.find { it.name == this[openingTune] } ?: d.openingTune,
            remoteButtons = this[remoteButtons] ?: d.remoteButtons,
            numberButtonsForChannels = this[numberButtonsForChannels] ?: d.numberButtonsForChannels,
            confirmExit = this[confirmExit] ?: d.confirmExit,
            zapLeftRight = this[zapLeftRight] ?: d.zapLeftRight,
            dpadKeys = this[dpadKeys] ?: d.dpadKeys,
            backToFullScreen = this[backToFullScreen] ?: d.backToFullScreen,
            backToCategories = this[backToCategories] ?: d.backToCategories,
            showChannelNumbers = this[showChannelNumbers] ?: d.showChannelNumbers,
            themeDark = this[themeDark] ?: d.themeDark,
            clock24h = this[clock24h] ?: d.clock24h,
            playerClock = PlayerClock.entries.find { it.name == this[playerClock] }
                ?: this[oldPlayerClock]?.let { if (it) PlayerClock.ALL else PlayerClock.OFF } ?: d.playerClock,
            playerClockCorner = PlayerClockCorner.entries.find { it.name == this[playerClockCorner] } ?: d.playerClockCorner,
            showDate = this[showDate] ?: d.showDate,
            guidesOff = this[guidesOff].orEmpty(),
            seenThemes = this[seenThemes].orEmpty(),
            sportsTab = this[sportsTab] ?: d.sportsTab, vodTabs = this[vodTabs] ?: d.vodTabs, vodAllOneList = this[vodAllOneList] ?: d.vodAllOneList, spoilerFree = this[spoilerFree] ?: d.spoilerFree, sportsReminders = this[sportsReminders] ?: d.sportsReminders, matchFrameRate = this[matchFrameRate] ?: d.matchFrameRate, homeLive = this[homeLive] ?: d.homeLive, homeVod = this[homeVod] ?: d.homeVod, nameGuideAuto = this[nameGuideAuto] ?: d.nameGuideAuto, nameGuideChannels = this[nameGuideChannels] ?: d.nameGuideChannels, sports = this[sports]?.let { it + (d.sports - (this[sportsKnown] ?: SPORTS_0_7)) } ?: d.sports, sportsSport = this[sportsSport] ?: d.sportsSport,
            sportsLeagues = this[sportsLeagues] ?: d.sportsLeagues, sportsTeams = this[sportsTeams] ?: d.sportsTeams,
            sportsLeagueOrder = this[sportsLeagueOrder]?.split('\n')?.filter { it.isNotEmpty() } ?: d.sportsLeagueOrder,
            sportsPreviewFade = this[sportsPreviewFade] ?: d.sportsPreviewFade, sportsTeamResults = this[sportsTeamResults] ?: d.sportsTeamResults,
            sportsFocusPreview = this[sportsFocusPreview] ?: d.sportsFocusPreview,
            scoreboardOn = this[scoreboardOn] ?: d.scoreboardOn, scoreboardSide = this[scoreboardSide] ?: d.scoreboardSide, scoreboardShow = this[scoreboardShow] ?: d.scoreboardShow,
            scoreboardLiveTable = this[scoreboardLiveTable] ?: d.scoreboardLiveTable, scoreboardOtherLeagues = this[scoreboardOtherLeagues] ?: d.scoreboardOtherLeagues,
            scoreboardLeague = this[scoreboardLeague] ?: d.scoreboardLeague, scoreboardRows = this[scoreboardRows] ?: d.scoreboardRows, scoreboardSizePercent = this[scoreboardSize] ?: d.scoreboardSizePercent,
            themeLooks = this[themeLooks]?.split('|')?.mapNotNull { e -> e.split('=', limit = 2).takeIf { it.size == 2 }?.let { it[0] to it[1] } }?.toMap().orEmpty(),
            liveSubtitlesOn = this[liveSubtitlesOn] ?: d.liveSubtitlesOn,
            videoAspect = VideoAspect.entries.find { it.name == this[videoAspect] } ?: d.videoAspect,
            mergeChannels = this[mergeChannels] ?: d.mergeChannels,
            mergeAcross = this[mergeAcross] ?: d.mergeAcross,
            mergeBy = MergeBy.entries.find { it.name == this[mergeBy] } ?: d.mergeBy,
            vodTwoRows = this[vodTwoRows] ?: d.vodTwoRows,
            logoSize = LogoSize.entries.find { it.name == this[logoSize] } ?: d.logoSize,
            titleSize = TitleSize.entries.find { it.name == this[titleSize] } ?: d.titleSize,
            vodTitleSize = TitleSize.entries.find { it.name == this[vodTitleSize] } ?: d.vodTitleSize,
            epgTextSize = EpgTextSize.entries.find { it.name == this[epgTextSize] } ?: d.epgTextSize,
            guideDisplay = GuideChannelDisplay.entries.find { it.name == this[guideDisplay] } ?: if (this[guideLogos] == true) GuideChannelDisplay.LOGO else d.guideDisplay,
            vodSort = VodSort.entries.find { it.name == this[vodSort] } ?: d.vodSort,
            parentalOn = this[parentalOn] ?: d.parentalOn,
            parentalPin = this[parentalPin], parentalWord = this[parentalWord],
            ageLimit = dev.blune.tellie.data.parental.AgeLimit.entries.find { it.name == this[ageLimit] } ?: d.ageLimit,
            unlockFor = dev.blune.tellie.data.parental.UnlockFor.entries.find { it.name == this[unlockFor] } ?: d.unlockFor,
            lockUnrated = this[lockUnrated] ?: d.lockUnrated, lockSettings = this[lockSettings] ?: d.lockSettings, lockApp = this[lockApp] ?: d.lockApp, hideAdult = this[hideAdult] ?: d.hideAdult,
            catchUpOn = this[catchUpOn] ?: d.catchUpOn,
            holdBackOther = this[holdBackOther] ?: d.holdBackOther,
            reminderSwitchesChannel = this[reminderSwitchesChannel] ?: d.reminderSwitchesChannel, wrapChannelList = this[wrapChannelList] ?: d.wrapChannelList,
            showRecentlyAdded = this[showRecentlyAdded] ?: d.showRecentlyAdded,
            skipSecondsCatchUp = this[skipSecondsCatchUp] ?: d.skipSecondsCatchUp, skipSecondsLive = this[skipSecondsLive] ?: d.skipSecondsLive, liveFfSkips = this[liveFfSkips] ?: d.liveFfSkips,
            skipSeconds = (this[skipSeconds] ?: d.skipSeconds).let { if (it in listOf(5, 10, 15, 30, 60)) it else 10 },
            showChannelCount = this[showChannelCount] ?: d.showChannelCount, showNavHints = this[showNavHints] ?: d.showNavHints,
            guideTimeoutMin = this[guideTimeoutMin] ?: d.guideTimeoutMin,
            descScrollSec = this[descScrollSec] ?: d.descScrollSec,
            favouritesSortBy = this[favouritesSortBy]?.let { n -> dev.blune.tellie.data.db.SortBy.entries.find { it.name == n } },
            headerSize = HeaderSize.entries.find { it.name == this[headerSize] } ?: d.headerSize,
            previewFade = this[previewFade] ?: d.previewFade,
            startOnBoot = this[startOnBoot] ?: d.startOnBoot,
            epgUpdateIntervalHours = this[interval] ?: d.epgUpdateIntervalHours,
            playlistUpdateHours = this[playlistHours] ?: d.playlistUpdateHours,
            serverUpdateHours = this[serverHours] ?: this[playlistHours] ?: d.serverUpdateHours,
            epgUpdateOnStart = this[epgOnStart] ?: d.epgUpdateOnStart,
            epgUpdateOnPlaylistChange = this[epgOnPlaylist] ?: d.epgUpdateOnPlaylistChange,
            epgDaysToKeep = this[daysToKeep] ?: d.epgDaysToKeep,
            epgPastDays = this[pastDays] ?: d.epgPastDays,
            lastLiveChannelId = this[lastChannel],
            lastLiveEntryKey = this[lastEntry],
            matchTvLanguage = this[matchLanguage] ?: d.matchTvLanguage,
            logoOrder = order(this[logoOrder] ?: this[oldLogoSource]?.let(OLD_LOGO::get), LogoKind.entries) ?: d.logoOrder,
            logoCountries = this[logoCountries],
            guideOrder = order(this[guideKinds], GuideKind.entries)
                ?: order(this[guideOrder] ?: this[oldGuideSource]?.let(OLD_GUIDE::get), GuideKind.entries)?.let(::withUserGuides)
                ?: d.guideOrder,
            borrowSiblingGuide = this[borrowSibling] ?: d.borrowSiblingGuide,
            hideHeaderChannels = this[hideHeaders] ?: d.hideHeaderChannels,
            removeNameSymbols = this[nameSymbols] ?: d.removeNameSymbols,
            capitaliseNames = this[capitaliseNames] ?: d.capitaliseNames,
            showDateTime = this[showDateTime] ?: d.showDateTime,
            showPing = this[showPing] ?: d.showPing,
            showRecent = this[showRecent] ?: d.showRecent,
            showLiveBadge = this[showLiveBadge] ?: d.showLiveBadge,
            railHoldJump = this[railHoldJump] ?: d.railHoldJump,
            railHoldSides = this[railHoldSides] ?: d.railHoldSides,
            genreGroups = this[genreGroups] ?: d.genreGroups,
            allChannels = this[allChannels] ?: d.allChannels,
            numberPerCategory = this[numberPerCategory] ?: d.numberPerCategory,
            onlineSubs = this[onlineSubs] ?: d.onlineSubs,
            globalGroups = this[globalGroups] ?: d.globalGroups,
            restartVideoFullScreen = this[restartVideoFullScreen] ?: d.restartVideoFullScreen,
            customColours = this[customColours] ?: d.customColours,
            railOtherPlaylists = this[railOtherPlaylists] ?: d.railOtherPlaylists,
            dateFormat = this[dateFormat]?.let { n -> DateFormat.entries.find { it.name == n } } ?: if (this[dateMonthFirst] == true) DateFormat.MD else d.dateFormat,
            clock12Colon = this[clock12Colon] ?: d.clock12Colon,
            categoriesAz = this[categoriesAz] ?: d.categoriesAz,
            // The old key holds Medium on every box that saved anything: that was the default, so it is not carried over.
            channelNameWidth = dev.blune.tellie.data.settings.ChannelNameWidth.entries.firstOrNull { it.name == (this[channelNameWidth] ?: this[oldChannelNameWidth]?.takeUnless { w -> w == "MEDIUM" }) }
                ?: if (this[oldWideGuideNames] == true) dev.blune.tellie.data.settings.ChannelNameWidth.XLARGE else d.channelNameWidth,
            multiPip = this[multiPip] ?: d.multiPip,
            timeshiftMinutes = this[timeshiftMinutes] ?: d.timeshiftMinutes,
            markPlaying = this[markPlaying] ?: d.markPlaying,
            playlistInPlayer = this[playlistInPlayer] ?: d.playlistInPlayer, playlistInGuide = this[playlistInGuide] ?: d.playlistInGuide, railDocked = this[railDocked] ?: d.railDocked, autoHideMenu = this[autoHideMenu] ?: d.autoHideMenu, alternativeUi = this[alternativeUi] ?: d.alternativeUi, railOpenOnFocus = this[railOpenOnFocus] ?: d.railOpenOnFocus,
            autoplayNext = this[autoplayNext] ?: d.autoplayNext, keepPlayingVod = this[keepPlayingVod] ?: d.keepPlayingVod, markWatchedButtons = this[markWatchedButtons] ?: d.markWatchedButtons, titlePageVideo = this[titlePageVideo] ?: d.titlePageVideo, externalPlayer = this[externalPlayer] ?: d.externalPlayer,
            guideRows = this[guideRows] ?: d.guideRows,
            multiLineGuide = this[multiLineGuide] ?: d.multiLineGuide,
            subtitlesOn = this[subtitlesOn] ?: d.subtitlesOn,
            subtitleLanguage = this[subtitleLanguage],
            backupFolder = this[backupFolder],
            recordingOn = this[recordingOn] ?: d.recordingOn,
            homePage = this[homePage] ?: d.homePage, homeRows = this[homeRows] ?: d.homeRows, hiddenHomeRows = this[hiddenHomeRows] ?: d.hiddenHomeRows, hiddenTabs = this[hiddenTabs] ?: d.hiddenTabs, tabNames = this[tabNames] ?: d.tabNames,
            recordingRules = this[recordingRules] ?: d.recordingRules, recordingSkips = this[recordingSkips] ?: d.recordingSkips,
            recordButtons = this[recordButtons] ?: d.recordButtons,
            recordTo = dev.blune.tellie.recording.RecStorage.entries.find { it.name == this[recordTo] } ?: d.recordTo,
            shiftTo = dev.blune.tellie.recording.RecStorage.entries.find { it.name == this[shiftTo] } ?: d.shiftTo,
            recordUsbPath = this[recordUsbPath],
            startEarlyMin = this[startEarly] ?: d.startEarlyMin,
            endLateMin = this[endLate] ?: d.endLateMin,
            keepAwake = this[keepAwake] ?: d.keepAwake,
            smbServer = this[smbServer] ?: "",
            smbShare = this[smbShare] ?: "",
            smbFolder = this[smbFolder] ?: "",
            smbUser = this[smbUser] ?: "",
            smbPassword = dev.blune.tellie.data.security.Secrets.decrypt(this[smbPassword]) ?: "",
            onlineSubsKey = dev.blune.tellie.data.security.Secrets.decrypt(this[onlineSubsKey]) ?: "",
            tmdbKey = dev.blune.tellie.data.security.Secrets.decrypt(this[tmdbKey]) ?: "",
            tmdbRatings = this[tmdbRatings] ?: d.tmdbRatings,
            tmdbGenres = this[tmdbGenres] ?: d.tmdbGenres,
            tmdbTrending = this[tmdbTrending] ?: d.tmdbTrending,
            tmdbAllPlaylists = this[tmdbAllPlaylists] ?: d.tmdbAllPlaylists,
            tmdbCast = this[tmdbCast] ?: d.tmdbCast,
        ).clamped()
    }

    private fun MutablePreferences.write(s: AppSettings) {
        this[theme] = s.theme.name
        this[themeColour] = s.themeColour.name
        this[interfaceSize] = s.interfaceSizePercent
        this[autoplay] = s.autoplayOnScroll
        this[okFullScreen] = s.okFullScreen
        this[decoder] = s.audioDecoder.name
        this[boost] = s.volumeBoost.name
        this[logoMatches] = s.logoMatchesTheme
        this[audioDelay] = s.audioDelayMs
        this[channelAudioDelays] = s.channelAudioDelays
        this[bufferSeconds] = s.bufferSeconds
        this[lastChannelOnStart] = s.lastChannelOnStart
        this[startOnFavourite] = s.startOnFavourite
        this[backLastChannel] = s.backLastChannel
        this[subtitleBackground] = s.subtitleBackground
        s.vodAudioLanguage?.let { this[vodAudioLanguage] = it } ?: remove(vodAudioLanguage)
        this[removeTitlePrefixes] = s.removeTitlePrefixes
        this[scrollLongText] = s.scrollLongText
        this[openingStyle] = s.openingStyle.name
        this[openingSoundOn] = s.openingSoundOn
        this[openingTune] = s.openingTune.name
        this[remoteButtons] = s.remoteButtons
        this[numberButtonsForChannels] = s.numberButtonsForChannels
        this[confirmExit] = s.confirmExit
        this[zapLeftRight] = s.zapLeftRight
        this[dpadKeys] = s.dpadKeys
        this[backToFullScreen] = s.backToFullScreen
        this[backToCategories] = s.backToCategories
        this[showChannelNumbers] = s.showChannelNumbers
        this[themeDark] = s.themeDark
        this[clock24h] = s.clock24h
        this[playerClock] = s.playerClock.name
        this[playerClockCorner] = s.playerClockCorner.name
        this[showDate] = s.showDate
        this[guidesOff] = s.guidesOff
        this[seenThemes] = s.seenThemes
        this[sportsTab] = s.sportsTab; this[vodTabs] = s.vodTabs; this[vodAllOneList] = s.vodAllOneList; this[spoilerFree] = s.spoilerFree; this[sportsReminders] = s.sportsReminders; this[matchFrameRate] = s.matchFrameRate; this[homeLive] = s.homeLive; this[homeVod] = s.homeVod; this[nameGuideAuto] = s.nameGuideAuto; this[nameGuideChannels] = s.nameGuideChannels; this[sports] = s.sports; this[sportsKnown] = AppSettings().sports; this[sportsSport] = s.sportsSport
        this[sportsLeagueOrder] = s.sportsLeagueOrder.joinToString("\n")
        this[sportsLeagues] = s.sportsLeagues; this[sportsTeams] = s.sportsTeams; this[sportsPreviewFade] = s.sportsPreviewFade; this[sportsTeamResults] = s.sportsTeamResults; this[sportsFocusPreview] = s.sportsFocusPreview
        this[scoreboardOn] = s.scoreboardOn; this[scoreboardSide] = s.scoreboardSide; this[scoreboardShow] = s.scoreboardShow; this[scoreboardLiveTable] = s.scoreboardLiveTable
        this[scoreboardOtherLeagues] = s.scoreboardOtherLeagues; this[scoreboardLeague] = s.scoreboardLeague; this[scoreboardRows] = s.scoreboardRows; this[scoreboardSize] = s.scoreboardSizePercent
        this[themeLooks] = s.themeLooks.entries.joinToString("|") { "${it.key}=${it.value}" }
        this[liveSubtitlesOn] = s.liveSubtitlesOn
        this[videoAspect] = s.videoAspect.name
        this[mergeChannels] = s.mergeChannels
        this[mergeAcross] = s.mergeAcross
        this[mergeBy] = s.mergeBy.name
        this[vodTwoRows] = s.vodTwoRows
        this[titleSize] = s.titleSize.name
        this[logoSize] = s.logoSize.name
        this[vodTitleSize] = s.vodTitleSize.name
        this[epgTextSize] = s.epgTextSize.name
        this[guideDisplay] = s.guideDisplay.name
        this[vodSort] = s.vodSort.name
        this[parentalOn] = s.parentalOn
        if (s.parentalPin != null) this[parentalPin] = s.parentalPin else remove(parentalPin)
        if (s.parentalWord != null) this[parentalWord] = s.parentalWord else remove(parentalWord)
        this[ageLimit] = s.ageLimit.name
        this[unlockFor] = s.unlockFor.name
        this[lockUnrated] = s.lockUnrated
        this[lockSettings] = s.lockSettings
        this[lockApp] = s.lockApp
        this[hideAdult] = s.hideAdult
        this[catchUpOn] = s.catchUpOn
        this[holdBackOther] = s.holdBackOther
        this[reminderSwitchesChannel] = s.reminderSwitchesChannel; this[wrapChannelList] = s.wrapChannelList; this[showRecentlyAdded] = s.showRecentlyAdded
        this[skipSecondsCatchUp] = s.skipSecondsCatchUp; this[skipSecondsLive] = s.skipSecondsLive; this[liveFfSkips] = s.liveFfSkips
        this[skipSeconds] = s.skipSeconds; this[showChannelCount] = s.showChannelCount; this[showNavHints] = s.showNavHints
        this[guideTimeoutMin] = s.guideTimeoutMin
        this[descScrollSec] = s.descScrollSec
        s.favouritesSortBy?.let { this[favouritesSortBy] = it.name } ?: remove(favouritesSortBy)
        this[headerSize] = s.headerSize.name
        this[previewFade] = s.previewFade
        this[startOnBoot] = s.startOnBoot
        this[interval] = s.epgUpdateIntervalHours
        this[playlistHours] = s.playlistUpdateHours
        this[serverHours] = s.serverUpdateHours
        this[epgOnStart] = s.epgUpdateOnStart
        this[epgOnPlaylist] = s.epgUpdateOnPlaylistChange
        this[daysToKeep] = s.epgDaysToKeep
        this[pastDays] = s.epgPastDays
        this[matchLanguage] = s.matchTvLanguage
        this[logoOrder] = s.logoOrder.joinToString(",") { it.name }
        s.logoCountries?.let { this[logoCountries] = it } ?: this.remove(logoCountries)
        this[guideKinds] = s.guideOrder.joinToString(",") { it.name }
        this[borrowSibling] = s.borrowSiblingGuide
        this[hideHeaders] = s.hideHeaderChannels
        this[nameSymbols] = s.removeNameSymbols
        this[capitaliseNames] = s.capitaliseNames
        this[showDateTime] = s.showDateTime
        this[showPing] = s.showPing
        this[showRecent] = s.showRecent
        this[showLiveBadge] = s.showLiveBadge
        this[railHoldJump] = s.railHoldJump
        this[railHoldSides] = s.railHoldSides
        this[genreGroups] = s.genreGroups
        this[allChannels] = s.allChannels
        this[numberPerCategory] = s.numberPerCategory
        this[onlineSubs] = s.onlineSubs
        this[globalGroups] = s.globalGroups
        this[restartVideoFullScreen] = s.restartVideoFullScreen
        this[customColours] = s.customColours
        this[railOtherPlaylists] = s.railOtherPlaylists
        this[dateFormat] = s.dateFormat.name
        this[clock12Colon] = s.clock12Colon
        this[categoriesAz] = s.categoriesAz
        this[channelNameWidth] = s.channelNameWidth.name
        this[markPlaying] = s.markPlaying
        this[playlistInPlayer] = s.playlistInPlayer; this[playlistInGuide] = s.playlistInGuide; this[railDocked] = s.railDocked; this[autoHideMenu] = s.autoHideMenu; this[alternativeUi] = s.alternativeUi; this[railOpenOnFocus] = s.railOpenOnFocus
        this[timeshiftMinutes] = s.timeshiftMinutes
        this[multiPip] = s.multiPip
        this[autoplayNext] = s.autoplayNext; this[keepPlayingVod] = s.keepPlayingVod; this[markWatchedButtons] = s.markWatchedButtons; this[titlePageVideo] = s.titlePageVideo; this[externalPlayer] = s.externalPlayer
        this[subtitlesOn] = s.subtitlesOn
        this[guideRows] = s.guideRows
        this[multiLineGuide] = s.multiLineGuide
        s.subtitleLanguage?.let { this[subtitleLanguage] = it } ?: remove(subtitleLanguage)
        s.backupFolder?.let { this[backupFolder] = it } ?: remove(backupFolder)
        s.lastLiveChannelId?.let { this[lastChannel] = it } ?: remove(lastChannel)
        s.lastLiveEntryKey?.let { this[lastEntry] = it } ?: remove(lastEntry)
        this[recordingOn] = s.recordingOn
        this[homePage] = s.homePage; this[homeRows] = s.homeRows; this[hiddenHomeRows] = s.hiddenHomeRows; this[hiddenTabs] = s.hiddenTabs; this[tabNames] = s.tabNames
        this[recordingRules] = s.recordingRules; this[recordingSkips] = s.recordingSkips
        this[recordButtons] = s.recordButtons
        this[recordTo] = s.recordTo.name
        this[shiftTo] = s.shiftTo.name
        s.recordUsbPath?.let { this[recordUsbPath] = it } ?: remove(recordUsbPath)
        this[startEarly] = s.startEarlyMin
        this[endLate] = s.endLateMin
        this[keepAwake] = s.keepAwake
        this[smbServer] = s.smbServer
        this[smbShare] = s.smbShare
        this[smbFolder] = s.smbFolder
        this[smbUser] = s.smbUser
        // Re-encrypt only when changed: Secrets.encrypt of the same text gives a new ciphertext each time.
        if (dev.blune.tellie.data.security.Secrets.decrypt(this[smbPassword]).orEmpty() != s.smbPassword) {
            this[smbPassword] = dev.blune.tellie.data.security.Secrets.encrypt(s.smbPassword).orEmpty()
        }
        if (dev.blune.tellie.data.security.Secrets.decrypt(this[onlineSubsKey]).orEmpty() != s.onlineSubsKey) {
            this[onlineSubsKey] = dev.blune.tellie.data.security.Secrets.encrypt(s.onlineSubsKey).orEmpty()
        }
        if (dev.blune.tellie.data.security.Secrets.decrypt(this[tmdbKey]).orEmpty() != s.tmdbKey) {
            this[tmdbKey] = dev.blune.tellie.data.security.Secrets.encrypt(s.tmdbKey).orEmpty()
        }
        this[tmdbRatings] = s.tmdbRatings; this[tmdbGenres] = s.tmdbGenres; this[tmdbTrending] = s.tmdbTrending; this[tmdbAllPlaylists] = s.tmdbAllPlaylists
        this[tmdbCast] = s.tmdbCast
    }

    private companion object {
        val OLD_LOGO = mapOf("PLAYLIST" to "PLAYLIST", "PLAYLIST_FILLED" to "PLAYLIST,OPEN_SOURCE", "TV_LOGOS" to "OPEN_SOURCE",
            "MY_PACK" to "PACK,PLAYLIST", "MY_PACK_FILLED" to "PACK,OPEN_SOURCE,PLAYLIST")
        val OLD_GUIDE = mapOf("PLAYLIST" to "PLAYLIST", "PLAYLIST_FILLED" to "PLAYLIST,OPEN_SOURCE", "EPGSHARE" to "OPEN_SOURCE")

        /** Known names in order, no repeats; null when nothing usable is left (the first priority can't be empty). */
        fun <T : Enum<T>> order(s: String?, all: List<T>): List<T>? =
            s?.split(',')?.mapNotNull { n -> all.find { it.name == n.trim() } }?.distinct()?.takeIf { it.isNotEmpty() }
    }
}

/** The sports before "sports_known" was saved (0.7.x). */
private val SPORTS_0_7 = setOf("soccer", "football", "basketball", "hockey", "rugby", "cricket")
