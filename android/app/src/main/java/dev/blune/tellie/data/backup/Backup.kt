package dev.blune.tellie.data.backup

import dev.blune.tellie.R
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.JsonPrimitive
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.DateFormat
import dev.blune.tellie.data.settings.AudioDecoder
import dev.blune.tellie.data.settings.GuideKind
import dev.blune.tellie.data.settings.HeaderSize
import dev.blune.tellie.data.settings.LogoKind
import dev.blune.tellie.data.settings.PlayerClock
import dev.blune.tellie.data.settings.ThemeColour
import dev.blune.tellie.data.settings.themeIdOf
import dev.blune.tellie.data.settings.withUserGuides

const val BACKUP_VERSION = 1

class BackupException(message: String, @androidx.annotation.StringRes val resId: Int? = null) : Exception(message) {
    /** The message in the app's language where it has a resource, else the English text. */
    fun localized(context: android.content.Context): String = resId?.let { context.getString(it) } ?: message.orEmpty()
}

/** Backup file (spec §7). Holds a username or password only when asked for; enums are stored by name so unknown ones read as defaults. */
@Serializable
data class Backup(val version: Int = BACKUP_VERSION, val playlists: List<BPlaylist>, val settings: BSettings,
    /** A file made by Tellie for Windows, which has no matching settings: restoring it leaves this box's settings as they are. */
    val keepSettings: Boolean = false)

@Serializable
data class BPlaylist(
    val name: String,
    val type: String,
    val url: String,
    val userAgent: String?,
    val streamFormat: String,
    val nameStrip: String,
    val epgSources: List<BEpgSource>,
    val categories: List<BCategory>,
    val groups: List<BGroup>,
    val favourites: List<BFavourite>,
    val categoryStrip: String = "",
    /** Where movies and episodes were left (older backups have none). */
    val progress: List<BProgress> = emptyList(),
    /** The user's channel order within live categories (older backups have none). */
    val channelOrder: List<BChannelOrder> = emptyList(),
    /** Kinds the playlist doesn't load (older backups: all loaded). */
    val contentOff: String = "",
    /** "Use this playlist" (older backups: on). */
    val enabled: Boolean = true,
    /** Channel numbers the user changed (older backups have none). */
    val channelNumbers: List<BChannelNumber> = emptyList(),
    /** Channels with Parental Lock on, by remote id (older backups have none). */
    val lockedChannels: List<String> = emptyList(),
    /** Channels hidden one by one, by remote id (older backups have none; a sync follower kept showing them, #22). */
    val hiddenChannels: List<String> = emptyList(),
    /** Renamed channels and channels with their own guide offset (older backups have none). */
    val channelEdits: List<BChannelEdit> = emptyList(),
    /** Channels merged by hand (older backups have none). */
    val merges: List<BMerge> = emptyList(),
    /** Merge channels for this playlist (older backups: on). */
    val mergeOn: Boolean = true,
    /** #149: catch-up offset in minutes (older backups: 0). */
    val catchUpOffsetMinutes: Int = 0,
    val allowSelfSigned: Boolean = false,
    /** Guides picked or removed by hand per channel (older backups have none). */
    val guideLinks: List<BGuideLink> = emptyList(),
    val hideNewCategories: Boolean = false,
    /** Films and series hidden one by one. Null from a version that cannot hide them: sync then leaves what is hidden here. */
    val hiddenTitles: List<BFavourite>? = null,
    /** The login, only in a backup made with Include Logins; [url] keeps its place-holders all the same. */
    @OptIn(kotlinx.serialization.ExperimentalSerializationApi::class) @kotlinx.serialization.EncodeDefault(kotlinx.serialization.EncodeDefault.Mode.NEVER)
    val username: String? = null,
    @OptIn(kotlinx.serialization.ExperimentalSerializationApi::class) @kotlinx.serialization.EncodeDefault(kotlinx.serialization.EncodeDefault.Mode.NEVER)
    val password: String? = null,
)

@Serializable
data class BChannelEdit(val channel: String, val name: String? = null, val offsetMinutes: Int? = null,
                        /** A logo picked by its web address (a file on this box can't travel; older backups have none, #62). */
                        val logo: String? = null)

/**
 * "Use guide from…" / "Remove guide" on a channel (#62): [source] = the guide's address, or "own:N" for the playlist's
 * own guide N (its address carries the login); [xmltvId] "" = no guide.
 */
@Serializable
data class BGuideLink(val channel: String, val source: String, val xmltvId: String)

/** [member] plays through [head]; both remote ids. */
@Serializable
data class BMerge(val member: String, val head: String)

@Serializable
data class BChannelNumber(val channel: String, val number: Int)

/** [url] null = the playlist's own guide, whose URL carries the login: restored from the new login. */
@Serializable
data class BEpgSource(val url: String?, val name: String?, val priority: Int, val offsetMinutes: Int)

@Serializable
data class BCategory(val kind: String, val remoteId: String, val hidden: Boolean, val sortOrder: Int, val pinned: Boolean, val sortBy: String? = null, val parentalLock: Boolean = false)

/** [channels] are the category's own playlist's channel remoteIds in group order; [others] the channels of other playlists. */
@Serializable
data class BGroup(val name: String, val sortOrder: Int, val channels: List<String>, val placement: String = "NORMAL", val sortBy: String? = null,
    @OptIn(kotlinx.serialization.ExperimentalSerializationApi::class) @kotlinx.serialization.EncodeDefault(kotlinx.serialization.EncodeDefault.Mode.NEVER)
    val others: List<BOtherChannel> = emptyList())

/**
 * A channel of another playlist in a category, at place [at] among all its channels. That playlist is named as this same
 * file lists it (a channel id repeats between playlists, so it cannot stand alone in [BGroup.channels]).
 */
@Serializable
data class BOtherChannel(val at: Int, val type: String, val url: String, val playlist: String, val channel: String)

@Serializable
data class BFavourite(val kind: String, val remoteId: String)

/** [category] is a LIVE category remoteId; [channels] are the placed channels' remoteIds in order. */
@Serializable
data class BChannelOrder(val category: String, val channels: List<String>)

/** [remoteId] of the movie or series; [episode] the episode's remoteId ("" for a movie). */
@Serializable
data class BProgress(val kind: String, val remoteId: String, val episode: String, val positionMs: Long, val durationMs: Long,
                     val updatedAt: Long, val completed: Boolean)

/** [AppSettings] minus lastLiveChannelId (a row id, meaningless after restore). */
@Serializable
data class BSettings(
    val theme: String = AppSettings().theme.name,
    val themeColour: String = AppSettings().themeColour.name,
    val autoplayOnScroll: Boolean = AppSettings().autoplayOnScroll,
    val audioDecoder: String = AppSettings().audioDecoder.name,
    val lastChannelOnStart: Boolean = AppSettings().lastChannelOnStart,
    val confirmExit: Boolean = AppSettings().confirmExit,
    val startOnBoot: Boolean = AppSettings().startOnBoot,
    val epgUpdateIntervalHours: Int = AppSettings().epgUpdateIntervalHours,
    val epgUpdateOnStart: Boolean = AppSettings().epgUpdateOnStart,
    val epgUpdateOnPlaylistChange: Boolean = AppSettings().epgUpdateOnPlaylistChange,
    val epgDaysToKeep: Int = AppSettings().epgDaysToKeep,
    val epgPastDays: Int = AppSettings().epgPastDays,
    val matchTvLanguage: Boolean = AppSettings().matchTvLanguage,
    val logoOrder: List<String> = AppSettings().logoOrder.map { it.name },
    val guideOrder: List<String> = AppSettings().guideOrder.map { it.name },
    val borrowSiblingGuide: Boolean = AppSettings().borrowSiblingGuide,
    val hideHeaderChannels: Boolean = AppSettings().hideHeaderChannels,
    val showDateTime: Boolean = AppSettings().showDateTime,
    val showPing: Boolean = AppSettings().showPing,
    val subtitlesOn: Boolean = AppSettings().subtitlesOn,
    val subtitleLanguage: String? = AppSettings().subtitleLanguage,
    val recordingOn: Boolean = AppSettings().recordingOn,
    val recordButtons: Boolean = AppSettings().recordButtons,
    val recordTo: String = AppSettings().recordTo.name,
    val shiftTo: String = AppSettings().shiftTo.name,
    val startEarlyMin: Int = AppSettings().startEarlyMin,
    val endLateMin: Int = AppSettings().endLateMin,
    val keepAwake: Boolean = AppSettings().keepAwake,
    val smbServer: String = "",
    val smbShare: String = "",
    val smbFolder: String = "",
    val smbUser: String = "",
    val playlistUpdateHours: Int = AppSettings().playlistUpdateHours,
    val serverUpdateHours: Int? = null, // null: a backup from before 1.2, when both shared playlistUpdateHours
    val sportsTab: Boolean = AppSettings().sportsTab,
    val vodTabs: Boolean = AppSettings().vodTabs,
    val vodAllOneList: Boolean = AppSettings().vodAllOneList,
    val spoilerFree: Boolean = AppSettings().spoilerFree,
    val okFullScreen: Boolean = AppSettings().okFullScreen,
    val sportsReminders: Boolean = AppSettings().sportsReminders,
    val matchFrameRate: Boolean = AppSettings().matchFrameRate,
    val homeLive: Boolean = AppSettings().homeLive,
    val homeVod: Boolean = AppSettings().homeVod,
    val nameGuideAuto: Boolean = AppSettings().nameGuideAuto,
    val sports: List<String> = AppSettings().sports.toList(),
    val sportsSport: String = AppSettings().sportsSport,
    val sportsLeagues: List<String> = emptyList(),
    val sportsLeagueOrder: List<String> = emptyList(),
    val sportsTeams: List<String> = emptyList(),
    val sportsPreviewFade: Boolean = AppSettings().sportsPreviewFade,
    val sportsTeamResults: Boolean = AppSettings().sportsTeamResults,
    val sportsFocusPreview: Boolean = AppSettings().sportsFocusPreview,
    val scoreboardOn: Boolean = AppSettings().scoreboardOn, val scoreboardSide: String = AppSettings().scoreboardSide, val scoreboardShow: String = AppSettings().scoreboardShow,
    val scoreboardLiveTable: Boolean = AppSettings().scoreboardLiveTable, val scoreboardOtherLeagues: Boolean = AppSettings().scoreboardOtherLeagues,
    val scoreboardLeague: String = AppSettings().scoreboardLeague, val scoreboardRows: Int = AppSettings().scoreboardRows, val scoreboardSizePercent: Int = AppSettings().scoreboardSizePercent,
    val guideRows: Int = AppSettings().guideRows,
    val multiLineGuide: Boolean = AppSettings().multiLineGuide,
    val zapLeftRight: Boolean = AppSettings().zapLeftRight,
    val dpadKeys: String = AppSettings().dpadKeys,
    val backToFullScreen: Boolean = AppSettings().backToFullScreen,
    val backToCategories: Boolean = AppSettings().backToCategories,
    val showChannelNumbers: Boolean = AppSettings().showChannelNumbers,
    val allChannels: Boolean = AppSettings().allChannels,
    val numberPerCategory: Boolean = AppSettings().numberPerCategory,
    val clock24h: Boolean = AppSettings().clock24h,
    /** Before Live TV only / Universal (true = Universal); read only when [playerClockMode] is absent. */
    val playerClock: Boolean = false,
    val playerClockMode: String? = null,
    val playerClockCorner: String? = null,
    val showDate: Boolean = AppSettings().showDate,
    val themeLooks: Map<String, String> = emptyMap(),
    val guidesOff: List<String> = emptyList(),
    val logoCountries: List<String>? = null,
    val liveSubtitlesOn: Boolean = AppSettings().liveSubtitlesOn,
    val videoAspect: String? = null,
    val vodTwoRows: Boolean = AppSettings().vodTwoRows,
    val titleSize: String? = null,
    val logoSize: String? = null,
    val vodTitleSize: String? = null,
    val epgTextSize: String? = null,
    val guideLogos: Boolean = false, // old backups only
    val guideDisplay: String? = null,
    val vodSort: String? = null,
    /** Parental controls: the PIN and backup word as hashes only; sync passes them on to followers. */
    val parentalOn: Boolean = false,
    val parentalPin: String? = null,
    val parentalWord: String? = null,
    val ageLimit: String? = null,
    val unlockFor: String? = null,
    val lockUnrated: Boolean = false,
    val lockSettings: Boolean = false,
    val lockApp: Boolean = false,
    val hideAdult: Boolean = false,
    val catchUpOn: Boolean = AppSettings().catchUpOn,
    val holdBackOther: Boolean = AppSettings().holdBackOther,
    val homePage: Boolean = AppSettings().homePage,
    val homeRows: String = AppSettings().homeRows,
    val showRecentlyAdded: Boolean = AppSettings().showRecentlyAdded,
    val interfaceSizePercent: Int = AppSettings().interfaceSizePercent,
    val skipSeconds: Int = AppSettings().skipSeconds,
    val skipSecondsLive: Int = AppSettings().skipSecondsLive,
    val skipSecondsCatchUp: Int = AppSettings().skipSecondsCatchUp,
    val liveFfSkips: Boolean = AppSettings().liveFfSkips,
    val wrapChannelList: Boolean = AppSettings().wrapChannelList,
    val showNavHints: Boolean = AppSettings().showNavHints,
    val showChannelCount: Boolean = AppSettings().showChannelCount,
    val timeshiftMinutes: Int = AppSettings().timeshiftMinutes,
    val bufferSeconds: Int = AppSettings().bufferSeconds,
    val reminderSwitchesChannel: Boolean = AppSettings().reminderSwitchesChannel,
    val hiddenHomeRows: List<String> = emptyList(),
    val hiddenTabs: List<String> = emptyList(),
    val tabNames: List<String> = emptyList(),
    val guideTimeoutMin: Int = AppSettings().guideTimeoutMin,
    val descScrollSec: Int = AppSettings().descScrollSec,
    val favouritesSortBy: String? = null,
    val showRecent: Boolean = AppSettings().showRecent,
    val showLiveBadge: Boolean = AppSettings().showLiveBadge,
    val railHoldJump: Boolean = AppSettings().railHoldJump,
    val railHoldSides: Boolean = AppSettings().railHoldSides,
    val genreGroups: Boolean = AppSettings().genreGroups,
    val onlineSubs: String = AppSettings().onlineSubs,
    val globalGroups: Boolean = AppSettings().globalGroups,
    val customColours: String = AppSettings().customColours,
    val railOtherPlaylists: Boolean = AppSettings().railOtherPlaylists,
    val autoHideMenu: Boolean = AppSettings().autoHideMenu,
    val alternativeUi: Boolean = AppSettings().alternativeUi,
    val railOpenOnFocus: Boolean = AppSettings().railOpenOnFocus,
    val dateMonthFirst: Boolean = false, // older versions read this; Date format is in [dateFormat]
    val dateFormat: String? = null,
    val clock12Colon: Boolean = AppSettings().clock12Colon,
    val categoriesAz: Boolean = AppSettings().categoriesAz,
    val wideGuideNames: Boolean = false, // read from backups made before channelNameWidth
    val channelNameWidth: String? = null,
    val markPlaying: Boolean = AppSettings().markPlaying,
    val playlistInPlayer: Boolean = AppSettings().playlistInPlayer,
    val playlistInGuide: Boolean = AppSettings().playlistInGuide,
    val railDocked: Boolean = AppSettings().railDocked,
    val multiPip: Boolean = AppSettings().multiPip,
    val autoplayNext: Boolean = AppSettings().autoplayNext,
    val keepPlayingVod: Boolean = AppSettings().keepPlayingVod,
    val markWatchedButtons: Boolean = AppSettings().markWatchedButtons,
    val titlePageVideo: Boolean = AppSettings().titlePageVideo,
    val externalPlayer: Boolean = AppSettings().externalPlayer,
    val headerSize: String = AppSettings().headerSize.name,
    val previewFade: Boolean = AppSettings().previewFade,
    val themeDark: Boolean = AppSettings().themeDark,
    /** The guide order with "Your EPG sources"; absent in older backups, whose [guideOrder] then gets it added. */
    val guideKinds: List<String>? = null,
    // Absent in older backups. Merging changes which channels a list shows, so a follower without them didn't match (#22).
    val removeNameSymbols: Boolean = AppSettings().removeNameSymbols,
    val capitaliseNames: Boolean = AppSettings().capitaliseNames,
    val mergeChannels: Boolean = AppSettings().mergeChannels,
    val mergeAcross: Boolean = AppSettings().mergeAcross,
    val mergeBy: String = AppSettings().mergeBy.name,
    val startOnFavourite: Boolean = AppSettings().startOnFavourite,
    val backLastChannel: Boolean = AppSettings().backLastChannel,
    val subtitleBackground: Boolean = AppSettings().subtitleBackground,
    val vodAudioLanguage: String? = null,
    val removeTitlePrefixes: Boolean = AppSettings().removeTitlePrefixes,
    val scrollLongText: Boolean = AppSettings().scrollLongText,
    val openingStyle: String = AppSettings().openingStyle.name,
    val openingSoundOn: Boolean = AppSettings().openingSoundOn,
    val openingTune: String = AppSettings().openingTune.name,
    val volumeBoost: String = AppSettings().volumeBoost.name,
    val logoMatchesTheme: Boolean = AppSettings().logoMatchesTheme,
    val remoteButtons: String = "",
    val numberButtonsForChannels: Boolean = true,
) {
    fun toAppSettings(lastLiveChannelId: Long?): AppSettings {
        val d = AppSettings()
        return AppSettings(
            theme = themeIdOf(theme),
            themeColour = ThemeColour.entries.find { it.name == themeColour } ?: d.themeColour,
            autoplayOnScroll = autoplayOnScroll,
            audioDecoder = AudioDecoder.entries.find { it.name == audioDecoder } ?: d.audioDecoder,
            volumeBoost = dev.blune.tellie.data.settings.VolumeBoost.entries.find { it.name == volumeBoost } ?: d.volumeBoost,
            logoMatchesTheme = logoMatchesTheme,
            lastChannelOnStart = lastChannelOnStart,
            startOnFavourite = startOnFavourite, backLastChannel = backLastChannel, subtitleBackground = subtitleBackground, vodAudioLanguage = vodAudioLanguage, removeTitlePrefixes = removeTitlePrefixes, scrollLongText = scrollLongText, openingStyle = dev.blune.tellie.data.settings.OpeningStyle.entries.find { it.name == openingStyle } ?: d.openingStyle, openingSoundOn = openingSoundOn, openingTune = dev.blune.tellie.data.settings.OpeningSound.entries.find { it.name == openingTune } ?: d.openingTune, remoteButtons = remoteButtons, numberButtonsForChannels = numberButtonsForChannels,
            confirmExit = confirmExit,
            zapLeftRight = zapLeftRight, dpadKeys = dpadKeys, backToFullScreen = backToFullScreen, backToCategories = backToCategories, showChannelNumbers = showChannelNumbers, allChannels = allChannels, numberPerCategory = numberPerCategory, clock24h = clock24h,
            playerClock = PlayerClock.entries.find { it.name == playerClockMode } ?: if (playerClock) PlayerClock.ALL else PlayerClock.OFF,
            playerClockCorner = dev.blune.tellie.data.settings.PlayerClockCorner.entries.find { it.name == playerClockCorner } ?: dev.blune.tellie.data.settings.PlayerClockCorner.TOP_RIGHT,
            showDate = showDate, themeLooks = themeLooks, guidesOff = guidesOff.toSet(), logoCountries = logoCountries?.toSet(), liveSubtitlesOn = liveSubtitlesOn, showRecent = showRecent, showLiveBadge = showLiveBadge, railHoldJump = railHoldJump, railHoldSides = railHoldSides, genreGroups = genreGroups, onlineSubs = onlineSubs, globalGroups = globalGroups, customColours = customColours, railOtherPlaylists = railOtherPlaylists, autoHideMenu = autoHideMenu, alternativeUi = alternativeUi, railOpenOnFocus = railOpenOnFocus, dateFormat = dateFormat?.let { n -> DateFormat.entries.find { it.name == n } } ?: if (dateMonthFirst) DateFormat.MD else DateFormat.DM, clock12Colon = clock12Colon, categoriesAz = categoriesAz, channelNameWidth = dev.blune.tellie.data.settings.ChannelNameWidth.entries.find { it.name == channelNameWidth } ?: if (wideGuideNames) dev.blune.tellie.data.settings.ChannelNameWidth.XLARGE else AppSettings().channelNameWidth, markPlaying = markPlaying, playlistInPlayer = playlistInPlayer, playlistInGuide = playlistInGuide, railDocked = railDocked, multiPip = multiPip, autoplayNext = autoplayNext, keepPlayingVod = keepPlayingVod, markWatchedButtons = markWatchedButtons, titlePageVideo = titlePageVideo, externalPlayer = externalPlayer,
            videoAspect = dev.blune.tellie.data.settings.VideoAspect.entries.find { it.name == videoAspect } ?: dev.blune.tellie.data.settings.VideoAspect.AUTO,
            vodTwoRows = vodTwoRows,
            logoSize = dev.blune.tellie.data.settings.LogoSize.entries.find { it.name == logoSize } ?: dev.blune.tellie.data.settings.LogoSize.MEDIUM,
            titleSize = dev.blune.tellie.data.settings.TitleSize.entries.find { it.name == titleSize } ?: dev.blune.tellie.data.settings.TitleSize.LARGE,
            vodTitleSize = dev.blune.tellie.data.settings.TitleSize.entries.find { it.name == vodTitleSize } ?: dev.blune.tellie.data.settings.TitleSize.LARGE,
            epgTextSize = dev.blune.tellie.data.settings.EpgTextSize.entries.find { it.name == epgTextSize } ?: dev.blune.tellie.data.settings.EpgTextSize.MEDIUM,
            guideDisplay = dev.blune.tellie.data.settings.GuideChannelDisplay.entries.find { it.name == guideDisplay } ?: if (guideLogos) dev.blune.tellie.data.settings.GuideChannelDisplay.LOGO else dev.blune.tellie.data.settings.GuideChannelDisplay.NAME,
            vodSort = dev.blune.tellie.data.settings.VodSort.entries.find { it.name == vodSort } ?: dev.blune.tellie.data.settings.VodSort.PLAYLIST,
            parentalOn = parentalOn && parentalPin != null, parentalPin = parentalPin, parentalWord = parentalWord,
            ageLimit = dev.blune.tellie.data.parental.AgeLimit.entries.find { it.name == ageLimit } ?: dev.blune.tellie.data.parental.AgeLimit.A12,
            unlockFor = dev.blune.tellie.data.parental.UnlockFor.entries.find { it.name == unlockFor } ?: dev.blune.tellie.data.parental.UnlockFor.APP,
            lockUnrated = lockUnrated, lockSettings = lockSettings, lockApp = lockApp && parentalPin != null, hideAdult = hideAdult,
            catchUpOn = catchUpOn, holdBackOther = holdBackOther, guideTimeoutMin = guideTimeoutMin, descScrollSec = descScrollSec, favouritesSortBy = favouritesSortBy?.let { n -> dev.blune.tellie.data.db.SortBy.entries.find { it.name == n } },
            headerSize = HeaderSize.entries.find { it.name == headerSize } ?: d.headerSize, previewFade = previewFade, themeDark = themeDark,
            removeNameSymbols = removeNameSymbols, capitaliseNames = capitaliseNames, mergeChannels = mergeChannels, mergeAcross = mergeAcross,
            mergeBy = dev.blune.tellie.data.settings.MergeBy.entries.find { it.name == mergeBy } ?: d.mergeBy,
            startOnBoot = startOnBoot,
            epgUpdateIntervalHours = epgUpdateIntervalHours,
            epgUpdateOnStart = epgUpdateOnStart,
            epgUpdateOnPlaylistChange = epgUpdateOnPlaylistChange,
            epgDaysToKeep = epgDaysToKeep,
            epgPastDays = epgPastDays,
            lastLiveChannelId = lastLiveChannelId,
            matchTvLanguage = matchTvLanguage,
            logoOrder = logoOrder.mapNotNull { n -> LogoKind.entries.find { it.name == n } }.distinct().ifEmpty { d.logoOrder },
            guideOrder = guideKinds?.let(::guideKindsOf)?.ifEmpty { null }
                ?: guideKindsOf(guideOrder).ifEmpty { null }?.let(::withUserGuides) ?: d.guideOrder,
            borrowSiblingGuide = borrowSiblingGuide,
            hideHeaderChannels = hideHeaderChannels,
            showDateTime = showDateTime,
            showPing = showPing,
            guideRows = guideRows,
            multiLineGuide = multiLineGuide,
            subtitlesOn = subtitlesOn,
            subtitleLanguage = subtitleLanguage,
            recordingOn = recordingOn,
            recordButtons = recordButtons,
            recordTo = dev.blune.tellie.recording.RecStorage.entries.find { it.name == recordTo } ?: d.recordTo,
            shiftTo = dev.blune.tellie.recording.RecStorage.entries.find { it.name == shiftTo } ?: d.shiftTo,
            startEarlyMin = startEarlyMin,
            endLateMin = endLateMin,
            keepAwake = keepAwake,
            smbServer = smbServer, smbShare = smbShare, smbFolder = smbFolder, smbUser = smbUser,
            playlistUpdateHours = playlistUpdateHours, serverUpdateHours = serverUpdateHours ?: playlistUpdateHours,
            sportsTab = sportsTab, vodTabs = vodTabs, vodAllOneList = vodAllOneList, spoilerFree = spoilerFree, okFullScreen = okFullScreen, sportsReminders = sportsReminders, matchFrameRate = matchFrameRate, homeLive = homeLive, homeVod = homeVod, nameGuideAuto = nameGuideAuto, sports = sports.toSet(), sportsSport = sportsSport, sportsLeagues = sportsLeagues.toSet(),
            sportsTeams = sportsTeams.toSet(), sportsLeagueOrder = sportsLeagueOrder, sportsPreviewFade = sportsPreviewFade, sportsTeamResults = sportsTeamResults, sportsFocusPreview = sportsFocusPreview,
            scoreboardOn = scoreboardOn, scoreboardSide = scoreboardSide, scoreboardShow = scoreboardShow, scoreboardLiveTable = scoreboardLiveTable, scoreboardOtherLeagues = scoreboardOtherLeagues,
            scoreboardLeague = scoreboardLeague, scoreboardRows = scoreboardRows, scoreboardSizePercent = scoreboardSizePercent,
            homePage = homePage, homeRows = homeRows, showRecentlyAdded = showRecentlyAdded, interfaceSizePercent = interfaceSizePercent, skipSeconds = skipSeconds, skipSecondsLive = skipSecondsLive, skipSecondsCatchUp = skipSecondsCatchUp, liveFfSkips = liveFfSkips, wrapChannelList = wrapChannelList, showNavHints = showNavHints, showChannelCount = showChannelCount, timeshiftMinutes = timeshiftMinutes, bufferSeconds = bufferSeconds, reminderSwitchesChannel = reminderSwitchesChannel, hiddenHomeRows = hiddenHomeRows.toSet(), hiddenTabs = hiddenTabs.toSet(), tabNames = tabNames.toSet(),
        ).clamped()
    }

    companion object {
        fun of(s: AppSettings) = BSettings(
            s.theme.name, s.themeColour.name, s.autoplayOnScroll, s.audioDecoder.name, s.lastChannelOnStart, s.confirmExit,
            s.startOnBoot, s.epgUpdateIntervalHours, s.epgUpdateOnStart, s.epgUpdateOnPlaylistChange, s.epgDaysToKeep,
            s.epgPastDays, s.matchTvLanguage, s.logoOrder.map { it.name }, s.guideOrder.map { it.name },
            s.borrowSiblingGuide, s.hideHeaderChannels, s.showDateTime, s.showPing, s.subtitlesOn, s.subtitleLanguage,
            volumeBoost = s.volumeBoost.name, logoMatchesTheme = s.logoMatchesTheme,
            guideRows = s.guideRows, multiLineGuide = s.multiLineGuide,
            zapLeftRight = s.zapLeftRight, dpadKeys = s.dpadKeys, backToFullScreen = s.backToFullScreen, backToCategories = s.backToCategories, showChannelNumbers = s.showChannelNumbers, allChannels = s.allChannels, numberPerCategory = s.numberPerCategory, clock24h = s.clock24h,
            playerClockMode = s.playerClock.name, playerClockCorner = s.playerClockCorner.name, showDate = s.showDate, themeLooks = s.themeLooks, guidesOff = s.guidesOff.toList(), logoCountries = s.logoCountries?.toList(), liveSubtitlesOn = s.liveSubtitlesOn, showRecent = s.showRecent, showLiveBadge = s.showLiveBadge, railHoldJump = s.railHoldJump, railHoldSides = s.railHoldSides, genreGroups = s.genreGroups, onlineSubs = s.onlineSubs, globalGroups = s.globalGroups, customColours = s.customColours, railOtherPlaylists = s.railOtherPlaylists, autoHideMenu = s.autoHideMenu, alternativeUi = s.alternativeUi, railOpenOnFocus = s.railOpenOnFocus, dateMonthFirst = s.dateFormat.monthFirst, dateFormat = s.dateFormat.name, clock12Colon = s.clock12Colon, categoriesAz = s.categoriesAz, channelNameWidth = s.channelNameWidth.name, markPlaying = s.markPlaying, playlistInPlayer = s.playlistInPlayer, playlistInGuide = s.playlistInGuide, railDocked = s.railDocked, multiPip = s.multiPip, autoplayNext = s.autoplayNext, keepPlayingVod = s.keepPlayingVod, markWatchedButtons = s.markWatchedButtons, titlePageVideo = s.titlePageVideo, externalPlayer = s.externalPlayer, videoAspect = s.videoAspect.name, vodTwoRows = s.vodTwoRows, titleSize = s.titleSize.name, logoSize = s.logoSize.name, vodTitleSize = s.vodTitleSize.name, epgTextSize = s.epgTextSize.name, guideDisplay = s.guideDisplay.name, vodSort = s.vodSort.name, parentalOn = s.parentalOn, parentalPin = s.parentalPin, parentalWord = s.parentalWord, ageLimit = s.ageLimit.name, unlockFor = s.unlockFor.name, lockUnrated = s.lockUnrated, lockSettings = s.lockSettings, lockApp = s.lockApp, hideAdult = s.hideAdult, catchUpOn = s.catchUpOn, holdBackOther = s.holdBackOther, guideTimeoutMin = s.guideTimeoutMin, descScrollSec = s.descScrollSec, favouritesSortBy = s.favouritesSortBy?.name,
            headerSize = s.headerSize.name, previewFade = s.previewFade, themeDark = s.themeDark, guideKinds = s.guideOrder.map { it.name },
            removeNameSymbols = s.removeNameSymbols, capitaliseNames = s.capitaliseNames, mergeChannels = s.mergeChannels, mergeAcross = s.mergeAcross, mergeBy = s.mergeBy.name,
            startOnFavourite = s.startOnFavourite, backLastChannel = s.backLastChannel, subtitleBackground = s.subtitleBackground, vodAudioLanguage = s.vodAudioLanguage, removeTitlePrefixes = s.removeTitlePrefixes, scrollLongText = s.scrollLongText, openingStyle = s.openingStyle.name, openingSoundOn = s.openingSoundOn, openingTune = s.openingTune.name, remoteButtons = s.remoteButtons, numberButtonsForChannels = s.numberButtonsForChannels,
            recordingOn = s.recordingOn, recordButtons = s.recordButtons, recordTo = s.recordTo.name, shiftTo = s.shiftTo.name, startEarlyMin = s.startEarlyMin, endLateMin = s.endLateMin,
            keepAwake = s.keepAwake, smbServer = s.smbServer, smbShare = s.smbShare, smbFolder = s.smbFolder, smbUser = s.smbUser, playlistUpdateHours = s.playlistUpdateHours, serverUpdateHours = s.serverUpdateHours,
            sportsTab = s.sportsTab, vodTabs = s.vodTabs, vodAllOneList = s.vodAllOneList, spoilerFree = s.spoilerFree, okFullScreen = s.okFullScreen, sportsReminders = s.sportsReminders, matchFrameRate = s.matchFrameRate, homeLive = s.homeLive, homeVod = s.homeVod, nameGuideAuto = s.nameGuideAuto, sports = s.sports.toList(), sportsSport = s.sportsSport, sportsLeagues = s.sportsLeagues.toList(),
            sportsTeams = s.sportsTeams.toList(), sportsLeagueOrder = s.sportsLeagueOrder, sportsPreviewFade = s.sportsPreviewFade, sportsTeamResults = s.sportsTeamResults, sportsFocusPreview = s.sportsFocusPreview,
            scoreboardOn = s.scoreboardOn, scoreboardSide = s.scoreboardSide, scoreboardShow = s.scoreboardShow, scoreboardLiveTable = s.scoreboardLiveTable, scoreboardOtherLeagues = s.scoreboardOtherLeagues,
            scoreboardLeague = s.scoreboardLeague, scoreboardRows = s.scoreboardRows, scoreboardSizePercent = s.scoreboardSizePercent,
            homePage = s.homePage, homeRows = s.homeRows, showRecentlyAdded = s.showRecentlyAdded, interfaceSizePercent = s.interfaceSizePercent, skipSeconds = s.skipSeconds, skipSecondsLive = s.skipSecondsLive, skipSecondsCatchUp = s.skipSecondsCatchUp, liveFfSkips = s.liveFfSkips, wrapChannelList = s.wrapChannelList, showNavHints = s.showNavHints, showChannelCount = s.showChannelCount, timeshiftMinutes = s.timeshiftMinutes, bufferSeconds = s.bufferSeconds, reminderSwitchesChannel = s.reminderSwitchesChannel, hiddenHomeRows = s.hiddenHomeRows.toList(), hiddenTabs = s.hiddenTabs.toList(), tabNames = s.tabNames.toList(),
        )
    }
}

private fun guideKindsOf(names: List<String>) = names.mapNotNull { n -> GuideKind.entries.find { it.name == n } }.distinct()

private val backupJson = Json { ignoreUnknownKeys = true; prettyPrint = true; encodeDefaults = true }

fun encodeBackup(b: Backup): String = backupJson.encodeToString(Backup.serializer(), b)

/** The version is read before the body, so a newer file is named as such even when its shape has changed. */
fun decodeBackup(s: String): Backup {
    val tree = try {
        backupJson.parseToJsonElement(s).jsonObject
    } catch (e: SerializationException) {
        throw BackupException("Not a readable backup file", R.string.set_b_backup_unreadable)
    } catch (e: IllegalArgumentException) {
        throw BackupException("Not a readable backup file", R.string.set_b_backup_unreadable)
    }
    val version = (tree["version"] as? JsonPrimitive)?.intOrNull ?: throw BackupException("Not a readable backup file", R.string.set_b_backup_unreadable)
    if (version > BACKUP_VERSION) throw BackupException("This backup was made by a newer version of the app", R.string.set_b_backup_newer)
    return try {
        backupJson.decodeFromJsonElement(Backup.serializer(), tree)
    } catch (e: SerializationException) {
        throw BackupException("Not a readable backup file", R.string.set_b_backup_unreadable)
    } catch (e: IllegalArgumentException) {
        throw BackupException("Not a readable backup file", R.string.set_b_backup_unreadable)
    }
}

/** The login the backup itself carries, as restore takes a typed one; null when it was made without. */
fun savedLogin(p: BPlaylist): Pair<String, String>? = if (p.username == null && p.password == null) null else p.username.orEmpty() to p.password.orEmpty()

/** Xtream and Stalker (MAC) always; M3U when its backed-up address had its login taken out. */
fun needsLogin(p: BPlaylist) = p.type == dev.blune.tellie.data.db.ProviderType.XTREAM.name || p.type == dev.blune.tellie.data.db.ProviderType.STALKER.name ||
    (p.type == dev.blune.tellie.data.db.ProviderType.M3U.name && dev.blune.tellie.data.security.hasLoginPlaceholders(p.url))
