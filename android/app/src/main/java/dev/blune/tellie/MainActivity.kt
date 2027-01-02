package dev.blune.tellie

import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.foundation.layout.padding
import androidx.compose.ui.Alignment
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.compose.runtime.LaunchedEffect
import dev.blune.tellie.ui.rootBack
import dev.blune.tellie.ui.RootBack
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import android.os.Bundle
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.first
import dev.blune.tellie.data.parental.locksApp
import kotlinx.coroutines.launch
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import dev.blune.tellie.ui.autoHide
import dev.blune.tellie.ui.setContentAfterLogo
import dev.blune.tellie.data.settings.interfaceScale
import androidx.activity.viewModels
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.CompositionLocalProvider
import dev.blune.tellie.ui.sports.sportsBackground
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.themeOf


import androidx.compose.ui.unit.dp
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.graphics.Color
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.darkColorScheme
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.ui.AppViewModel
import dev.blune.tellie.ui.PlayerScreen
import dev.blune.tellie.ui.ProviderFormScreen
import dev.blune.tellie.ui.Screen
import dev.blune.tellie.ui.Tab
import dev.blune.tellie.ui.TopNav
import dev.blune.tellie.ui.live.LiveGuideScreen
import dev.blune.tellie.data.settings.ThemeId
import dev.blune.tellie.ui.live.LiveViewModel
import dev.blune.tellie.ui.vod.VodDetailScreen
import dev.blune.tellie.ui.vod.VodHomeScreen
import dev.blune.tellie.ui.vod.VodViewModel
import dev.blune.tellie.ui.settings.SettingsScreen
import dev.blune.tellie.ui.settings.SettingsViewModel
import dev.blune.tellie.work.CatalogueSyncWorker

class MainActivity : ComponentActivity() {
    override fun attachBaseContext(newBase: android.content.Context) {
        super.attachBaseContext(dev.blune.tellie.ui.AppLanguage.wrap(newBase))
        dev.blune.tellie.ui.namesLocale = resources.configuration.locales[0].let { if (it.language == "en") java.util.Locale.UK else it }
    }

    private val app: AppViewModel by viewModels()
    private val live: LiveViewModel by viewModels()
    private val vod: VodViewModel by viewModels()
    private val settingsVm: SettingsViewModel by viewModels()
    private val searchVm: dev.blune.tellie.ui.search.SearchViewModel by viewModels()
    private val sportsVm: dev.blune.tellie.ui.sports.SportsViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) AppViewModel.homeCard = intent?.takeIf { it.action == dev.blune.tellie.home.WatchNext.ACTION }?.getStringExtra(dev.blune.tellie.home.WatchNext.EXTRA)
        crashScreen = dev.blune.tellie.data.support.CrashReport.showIfPending(this) { recreate() }
        if (crashScreen) return
        // Phones and tablets (#60): Android 15 draws apps under the status bar, which sat over the top of every screen.
        // Hides the status bar only. Hiding the navigation bar too made Android read an edge swipe as "show the bars", so the
        // Back gesture did nothing on any screen (checked on a gesture-navigation phone: it works with the bar left in place).
        // Never fatal: uncertified boxes that report themselves as phones (Ugoos) stopped opening after 0.8.x (Reddit, #69).
        if (!isTv(this)) runCatching { androidx.core.view.WindowCompat.getInsetsController(window, window.decorView).run {
            systemBarsBehavior = androidx.core.view.WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(androidx.core.view.WindowInsetsCompat.Type.statusBars())
        } }
        CatalogueSyncWorker.runOnLaunch(this)
        lifecycleScope.launch { (application as IptvApp).container.updater.checkWhatsNew() }
        // Audio decoder (spec §4.4): the player rebuilds when idle, else from the next stream.
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { it.audioDecoder }.distinctUntilChanged()
                .collect { app.player.setAudioDecoder(it) }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { it.restartVideoFullScreen }.distinctUntilChanged()
                .collect { app.player.restartVideoFullScreen = it }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { it.volumeBoost }.distinctUntilChanged()
                .collect { app.player.setVolumeBoost(it) }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { it.audioDelayMs to it.bufferSeconds }.distinctUntilChanged()
                .collect { (delay, buffer) -> app.player.audioDelayMs = delay; app.player.setBufferSeconds(buffer) }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { it.removeTitlePrefixes }.distinctUntilChanged()
                .collect { dev.blune.tellie.data.catalogue.VodTitles.tidy = it }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { it.vodAudioLanguage to it.subtitleBackground }.distinctUntilChanged()
                .collect { (language, background) -> app.player.setVodAudioLanguage(language); app.player.subtitleBackground = background }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { Triple(it.subtitlesOn, it.subtitleLanguage, it.liveSubtitlesOn) }.distinctUntilChanged()
                .collect { (on, language, live) -> app.player.setSubtitles(on, language, live) }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { Triple(it.clock24h, it.clock12Colon, it.dateFormat) }.distinctUntilChanged()
                .collect { (h24, colon, md) -> dev.blune.tellie.ui.use24Hour = h24; dev.blune.tellie.ui.clockColon = colon; dev.blune.tellie.ui.dateFormat = md }
        }
        lifecycleScope.launch {
            (application as IptvApp).container.settings.settings.map { it.timeshiftMinutes }.distinctUntilChanged().collect { app.player.timeshiftMinutes = it }
        }
        lifecycleScope.launch {
            val c = (application as IptvApp).container
            c.settings.settings.map { s -> Triple(s.shiftTo, s.recordUsbPath, c.smbSettings(s)) }.distinctUntilChanged().collect { (to, usb, smb) ->
                val place = shiftPlace(to, usb, smb)
                // A drive newly chosen: what an earlier run left there goes (not on every settings change: a channel may be saving there).
                if (place is dev.blune.tellie.player.ShiftPlace.Folder && place != app.player.shiftPlace)
                    java.io.File(place.dir, "timeshift").listFiles()?.let { old -> Thread { old.forEach { it.deleteRecursively() } }.start() }
                app.player.shiftPlace = place
            }
        }
        // Cold start only: not on coming back, a language change or the crash screen.
        val stored = (application as IptvApp).container.settings.settings
        opening = dev.blune.tellie.ui.Opening(play = savedInstanceState == null && !opened, style = { stored.first().openingStyle }, sound = { stored.first().let { if (it.openingSoundOn) it.openingTune else null } }, theme = { stored.first().logoTheme })
        opened = true
        // Where to start is known a moment later (settings and playlists are read from storage).
        if (opening.playing) {
            opening.waiting = true
            lifecycleScope.launch {
                val start = app.stack.first { it != listOf(dev.blune.tellie.ui.Screen.Loading) }
                if (!dev.blune.tellie.ui.opensWithLogo(start)) opening.skip()
                opening.waiting = false
            }
        }
        setContentAfterLogo(opening, onShown = { app.player.fadeIn() }) {
            val themeId = app.settings.collectAsState().value.theme
            val themeColour = app.settings.collectAsState().value.themeColour
            val themeDark = app.settings.collectAsState().value.themeDark
            val customColours = app.settings.collectAsState().value.customColours
            val logoTheme = app.settings.collectAsState().value.logoTheme
            val theme = remember(themeId, themeColour, themeDark, customColours, logoTheme) { themeOf(themeId, themeColour, themeDark, dev.blune.tellie.data.settings.CustomColours.parse(customColours)).copy(logo = logoTheme) }
            val density = androidx.compose.ui.platform.LocalDensity.current
            val conf = androidx.compose.ui.platform.LocalConfiguration.current
            // Every screen is a fixed 10-foot layout in dp: a box's larger system text size (font scale) made text overrun it
            // (guide hero over the timeline, user photo 2026-11-18), so text keeps its designed size.
            // The same goes for density: layouts are designed on a 960x540 dp canvas (1080p at 320 dpi); a box reporting a lower
            // dpi (ugoos SK4, issue #3) drew everything smaller and the guide stopped short of the right edge.
            val fit = minOf(conf.screenWidthDp / 960f, conf.screenHeightDp / 540f) * density.density
            CompositionLocalProvider(androidx.compose.ui.platform.LocalDensity provides androidx.compose.ui.unit.Density(fit * app.settings.collectAsState().value.interfaceScale, 1f),
                LocalTheme provides theme,
                dev.blune.tellie.ui.LocalShowNumbers provides app.settings.collectAsState().value.showChannelNumbers,
                dev.blune.tellie.ui.LocalRailHoldJump provides app.settings.collectAsState().value.railHoldJump,
                dev.blune.tellie.ui.LocalShowChannelCount provides app.settings.collectAsState().value.showChannelCount,
                dev.blune.tellie.ui.LocalShowNavHints provides app.settings.collectAsState().value.showNavHints,
                dev.blune.tellie.ui.LocalRailHoldSides provides app.settings.collectAsState().value.let { it.railHoldJump && it.railHoldSides },
                dev.blune.tellie.ui.LocalLogoScale provides app.settings.collectAsState().value.logoSize.scale,
                dev.blune.tellie.ui.LocalDescScrollMs provides app.settings.collectAsState().value.descScrollSec * 1000L,
                dev.blune.tellie.ui.LocalScrollLongText provides app.settings.collectAsState().value.scrollLongText,
                dev.blune.tellie.ui.LocalTitleScale provides app.settings.collectAsState().value.titleSize.scale,
                dev.blune.tellie.ui.LocalVodTitleScale provides app.settings.collectAsState().value.vodTitleSize.scale) {
            val catchUp = app.settings.collectAsState().value.catchUpOn
            androidx.compose.runtime.SideEffect { dev.blune.tellie.ui.catchUpOn = catchUp }
            val vodTabs = app.settings.collectAsState().value.vodTabs
            androidx.compose.runtime.SideEffect { dev.blune.tellie.ui.vodTabsOn = vodTabs }
            val menu = app.settings.collectAsState().value
            androidx.compose.runtime.SideEffect { dev.blune.tellie.ui.hiddenTabsNow = dev.blune.tellie.ui.hiddenTabs(menu) }
            MaterialTheme(colorScheme = darkColorScheme()) {
            // Celestial Glass and Liquid Glass: every TV Text in Inter (the website's font). Inside MaterialTheme, which
            // otherwise sets its own sans-serif text style over anything provided outside it.
            CompositionLocalProvider(androidx.tv.material3.LocalTextStyle provides androidx.tv.material3.LocalTextStyle.current.copy(
                fontFamily = dev.blune.tellie.ui.theme.themeFont(themeId) ?: androidx.tv.material3.LocalTextStyle.current.fontFamily)) {
                val stack by app.stack.collectAsState()
                val tab by app.tab.collectAsState()
                ForgetSearch(tab, searchVm.query, vod.query)
                val grid by vod.gridCategory.collectAsState()
                val top = stack.last()
                // #78: live full screen stays over the guide until the guide has been laid out (two frames). Building the guide takes
                // ~200 ms on a box, and the picture froze for that long when its surface went in the same frame.
                var lastTop by remember { mutableStateOf(top) }
                var leaving by remember { mutableStateOf<Screen.Player?>(null) }
                if (lastTop != top) { leaving = (lastTop as? Screen.Player)?.takeIf { it.live && top == Screen.Live }; lastTop = top }
                LaunchedEffect(leaving) { if (leaving != null) { androidx.compose.runtime.withFrameNanos { }; androidx.compose.runtime.withFrameNanos { }; leaving = null } }
                val settings by app.settings.collectAsState()
                // #100: full screen sets the rate and leaves it for the guide's mini player; it goes back on other screens, when playback stops
                // or the switch is off (leaving Live TV only pauses the player).
                val idle = app.player.playingUrl.collectAsState().value == null || !settings.matchFrameRate || top != Screen.Live && top !is Screen.Player
                LaunchedEffect(idle) { if (idle) dev.blune.tellie.ui.releaseFrameRate(this@MainActivity) }
                // Pings run only while shown and the app is in the foreground (collection stops below STARTED).
                val lastPing by remember(settings.showPing) { if (settings.showPing) dev.blune.tellie.data.net.pings() else kotlinx.coroutines.flow.emptyFlow() }
                    .collectAsStateWithLifecycle(null)
                val pingMs = lastPing.takeIf { settings.showPing }
                val startChannel by app.startChannel.collectAsState()
                LaunchedEffect(startChannel) { startChannel?.let { live.startOn(it); app.startChannel.value = null } }
                val menuFocus = remember { FocusRequester() }
                var menuFocused by remember { mutableStateOf(false) }
                var exitHint by remember { mutableStateOf(false) }
                // Alternative UI: the menu slides out from the side, and being open is what being on it means.
                val side = settings.alternativeUi
                var menuOpen by remember { mutableStateOf(false) }
                val onMenu = if (side) menuOpen else menuFocused
                val toMenu = { if (side) menuOpen = true else runCatching { menuFocus.requestFocus() }; Unit }
                LaunchedEffect(exitHint, onMenu) {
                    if (!onMenu) exitHint = false
                    if (exitHint) { delay(3_000); exitHint = false }
                }
                // The live guide with a channel playing (Retro: only inside its guide): where Back, hold Back and the timeout apply.
                val previewingId by live.previewingId.collectAsState()
                val inGuide = top == Screen.Live && tab == Tab.LIVE && previewingId != null
                val guideToFull = {
                    live.previewing?.let { playing ->
                        live.focused.value = playing; live.watched(playing)
                        app.playFullScreen(playing.displayName(live.strip.value), live = true)
                    }
                    Unit
                }
                val guideToMenu = toMenu
                // Uptime of the last key press, for the guide timeout; plain, so a key press doesn't recompose this screen.
                val lastKey = remember { longArrayOf(0) }
                // Hold Back: 1 = pressed, 2 = held (the other action done; its release must not also be a Back).
                val backHold = remember { IntArray(1) }
                LaunchedEffect(inGuide, settings.guideTimeoutMin, menuOpen) {
                    if (!inGuide || settings.guideTimeoutMin == 0 || menuOpen) return@LaunchedEffect
                    val timeout = settings.guideTimeoutMin * 60_000L
                    lastKey[0] = android.os.SystemClock.uptimeMillis()
                    while (true) {
                        val wait = lastKey[0] + timeout - android.os.SystemClock.uptimeMillis()
                        if (wait <= 0) { guideToFull(); break }
                        delay(wait)
                    }
                }
                BackHandler {
                    when {
                        top == Screen.Live && app.cancelMultiPick() -> Unit
                        // Back in the live guide opens the playing channel (menu focused keeps the usual Back).
                        inGuide && settings.backToFullScreen && !onMenu -> guideToFull()
                        top == Screen.Vod && grid != null -> vod.gridCategory.value = null
                        app.back() -> Unit
                        else -> when (rootBack(top, onMenu, exitHint, settings.confirmExit)) {
                            RootBack.FOCUS_MENU -> toMenu()
                            RootBack.SHOW_HINT -> exitHint = true
                            RootBack.EXIT -> finishAndRemoveTask() // closed fully: it leaves Recents too
                        }
                    }
                }
                val selectTab = { t: Tab ->
                    if (t == Tab.MOVIES) vod.setKind(Kind.MOVIE)
                    if (t == Tab.SERIES) vod.setKind(Kind.SERIES)
                    app.selectTab(t)
                }
                // A channel from search: its category becomes the guide's, so zapping and Back behave as from the guide.
                val searchChannel = { ch: dev.blune.tellie.data.db.ChannelEntity ->
                    live.startOn(ch); app.playFullScreen(ch.displayName(live.strip.value), live = true)
                }
                // Back to live full screen from anywhere in the guide: another category, the past, or catch-up left in the small picture.
                val scope = androidx.compose.runtime.rememberCoroutineScope()
                val goLive = {
                    if (live.previewing != null) guideToFull()
                    else scope.launch {
                        val box = (application as IptvApp).container
                        box.settings.settings.first().lastLiveChannelId?.let { box.db.channelDao().get(it) }?.let(searchChannel)
                    }
                    Unit
                }
                // The tab chosen in either menu; Live TV chosen from its own guide goes full screen.
                val chooseTab = { t: Tab -> if (t == Tab.LIVE && tab == Tab.LIVE && top == Screen.Live) goLive() else selectTab(t) }
                val menuTabs = dev.blune.tellie.ui.visibleTabs(settings.recordingOn, settings.sportsTab)
                val nav = @androidx.compose.runtime.Composable {
                    // The guide shows the ping on its hint line instead (LiveGuideScreen).
                    val ping = pingMs.takeUnless { tab == Tab.LIVE }
                    val playlist = live.playlistName.collectAsState().value.takeIf { settings.playlistInGuide && tab == Tab.LIVE }
                    if (side) dev.blune.tellie.ui.MenuCorner(settings.showDateTime, settings.showDate, ping, playlist)
                    else TopNav(tab, onSelect = chooseTab, Modifier.onFocusChanged { menuFocused = it.hasFocus }.autoHide(settings.autoHideMenu, menuFocused), menuFocus,
                        showClock = settings.showDateTime, showDate = settings.showDate, pingMs = ping, tabs = menuTabs, playlist = playlist)
                }
                // The side menu doesn't stay open over another screen.
                LaunchedEffect(top, tab, side) { menuOpen = false }
                // Recording switched off while its tab is open: back to Live.
                LaunchedEffect(settings.recordingOn) { if (!settings.recordingOn && tab == Tab.RECORDINGS) selectTab(Tab.LIVE) }
                LaunchedEffect(settings.sportsTab) { if (!settings.sportsTab && tab == Tab.SPORTS) selectTab(Tab.LIVE) }
                LaunchedEffect(settings.homePage, settings.hiddenTabs) { if (tab.name in dev.blune.tellie.ui.hiddenTabs(settings)) selectTab(Tab.LIVE) }
                LaunchedEffect(settings.vodTabs) { if (!settings.vodTabs && (tab == Tab.MOVIES || tab == Tab.SERIES)) selectTab(Tab.LIVE) }
                val keptVod by app.keptVod.collectAsState()
                val nowPlaying by app.player.playingUrl.collectAsState()
                val kept = keptVod?.takeIf { it.url == nowPlaying }?.let { dev.blune.tellie.ui.vod.KeptPicture(app.player, it.kind, app::watchKept, app::stopKept) }
                Box(Modifier.fillMaxSize().background(Color.Black).onPreviewKeyEvent { e ->
                    lastKey[0] = android.os.SystemClock.uptimeMillis()
                    // The remote's Stop key ends a film left playing.
                    if (e.key == Key.MediaStop && kept != null && app.stack.value.last() !is Screen.Player) {
                        if (e.type == KeyEventType.KeyDown) app.stopKept()
                        return@onPreviewKeyEvent true
                    }
                    // Play in the live guide: the channel full screen, wherever the guide has been browsed to.
                    if ((e.key == Key.MediaPlayPause || e.key == Key.MediaPlay) && app.stack.value.last() == Screen.Live && tab == Tab.LIVE && kept == null) {
                        if (e.type == KeyEventType.KeyDown && e.nativeKeyEvent.repeatCount == 0) goLive()
                        return@onPreviewKeyEvent true
                    }
                    if (e.key != Key.Back) return@onPreviewKeyEvent false
                    when {
                        e.type == KeyEventType.KeyDown && e.nativeKeyEvent.repeatCount == 0 -> { backHold[0] = 1; false }
                        e.type == KeyEventType.KeyDown -> {
                            if (backHold[0] == 1 && settings.holdBackOther && inGuide && !onMenu) {
                                backHold[0] = 2
                                if (settings.backToFullScreen) guideToMenu() else guideToFull()
                            }
                            backHold[0] == 2
                        }
                        else -> (backHold[0] == 2).also { backHold[0] = 0 }
                    }
                }) {
                    // A catch-up programme picked in a guide menu opens with the movie controls (pause, seek).
                    androidx.compose.runtime.LaunchedEffect(live) { live.openCatchUp.collect { app.playFullScreen(it, live = false) } }
                    androidx.compose.runtime.LaunchedEffect(vod) {
                        app.player.ended.collect { url ->
                            if ((app.stack.value.last() as? Screen.Player)?.live != false) {
                                if (url == app.keptVod.value?.url) app.stopKept() // a kept film that reached its end
                                return@collect
                            }
                            vod.playNext(url)?.let { (item, ep) -> app.retitlePlayer(getString(dev.blune.tellie.R.string.vod_episode_title, item.name, ep.season, ep.number)) }
                        }
                    }
                    androidx.compose.runtime.LaunchedEffect(live) { live.multiWatch.collect(app::addToMulti) }
                    app.resumeLive = { live.focused.value?.let(live::preview) }
                    val full: (dev.blune.tellie.data.db.ChannelEntity) -> Unit = { ch ->
                        if (!app.takeMultiPick(ch)) {
                        live.focused.value = ch // #88/#99: from SportsHub the guide never focused it, so OK showed the old channel's info
                        live.preview(ch)
                        live.watched(ch)
                        app.playFullScreen(ch.displayName(live.strip.value), live = true)
                        }
                    }
                    // #65: a tile's channel full screen, as from search: Back lands on it in its own category. The paused stream isn't played again.
                    val MultiWatchHost = @androidx.compose.runtime.Composable {
                        val multi by app.multi.collectAsState()
                        dev.blune.tellie.ui.MultiWatchScreen(multi, live, settings.multiPip, onPip = app::setMultiPip, onMain = app::makeMultiMain, onFull = { ch -> app.leaveMulti(); searchChannel(ch) }, onRemove = app::removeFromMulti, onAdd = app::pickForMulti, tilePlayer = { id -> app.tilePlayer(id, live::tilePlayer) })
                    }
                    val screens = @androidx.compose.runtime.Composable {
                    CompositionLocalProvider(dev.blune.tellie.ui.live.LocalHoldPreview provides (leaving != null), dev.blune.tellie.ui.vod.LocalKeptPicture provides kept) { when (top) {
                        Screen.Loading -> Unit
                        is Screen.Setup -> Box(Modifier.sportsBackground()) { ProviderFormScreen(app, settingsVm, top.editId) }
                        is Screen.Settings -> SettingsScreen(settingsVm, onAddPlaylist = app::addPlaylist, onEditPlaylist = app::editPlaylist,
                            onDeletePlaylist = app::deletePlaylist, onUsePlaylist = { live.resetForPlaylistSwitch(); app.usePlaylist(it) }, initialGroup = top.open,
                            onShown = { top.open = it }, initialServers = top.servers)
                        // The small picture tapped: whatever it is showing goes full screen.
                        Screen.Live -> LiveGuideScreen(live, nav, full, menuFocus, pingMs, onPreviewTap = {
                            if (kept != null) kept.onFull() else if (live.previewing != null) guideToFull() else app.watchCatchUp()
                        })
                        Screen.Home -> dev.blune.tellie.ui.HomeScreen(vod, live, sportsVm, nav, onOpen = { item ->
                            vod.setKind(item.kind); app.open(item) // Home stays underneath, so Back lands on it
                        }, onChannel = searchChannel, onGame = app::openMatch)
                        Screen.Vod -> VodHomeScreen(vod, nav, onOpen = app::open, twoRows = settings.vodTwoRows, onUsePlaylist = { live.usePlaylistAt(it.providerId, null) })
                        Screen.Search -> dev.blune.tellie.ui.search.SearchScreen(searchVm, nav, searchChannel, app::open, live = live, onExternal = if (settings.externalPlayer) vod::playExternally else null)
                        Screen.Recordings -> dev.blune.tellie.recording.RecordingsScreen(nav, app::playRecording)
                        // SportsHub (#26).
                        Screen.Sports -> dev.blune.tellie.ui.sports.SportsScreen(sportsVm, live, nav, { ch -> sportsVm.returning = true; full(ch) }, { g -> sportsVm.returning = true; app.openMatch(g) })
                        is Screen.SportsMatch -> dev.blune.tellie.ui.sports.MatchScreen(sportsVm, live, top.game, full, onFind = { searchVm.query.value = ""; app.openSearch() })
                        is Screen.Detail -> VodDetailScreen(vod, top.item, onPlay = { url, title, episode, startMs ->
                            // Resume on the title already playing in the corner: just bring it up, without starting it again.
                            if (startMs > 0 && url == app.keptVod.value?.url && url == app.player.playingUrl.value) app.watchKept()
                            // The live preview's last picture showed until the movie loaded (Celestial Q keeps the preview playing).
                            else { live.player.stop(); vod.play(url, top.item, episode, startMs); app.playFullScreen(title, live = false) }
                        }, onTrailer = { url -> live.player.stop(); vod.playTrailer(url, top.item); app.playFullScreen(top.item.name, live = false) }, onOpen = app::open)
                        Screen.MultiWatch -> MultiWatchHost()
                        is Screen.Player -> Unit // drawn over the screens, below
                    } }
                    }
                    // Alternative UI: the screens that had the top menu get the side one.
                    val paged = side && (top == Screen.Live || top == Screen.Home || top == Screen.Vod || top == Screen.Search || top == Screen.Recordings || top == Screen.Sports)
                    dev.blune.tellie.ui.SideMenuHost(paged, menuOpen, { menuOpen = it }, tab, menuTabs, onSelect = chooseTab,
                        // Back in the menu does what Back on the top menu does.
                        onBack = {
                            if (top == Screen.Vod && grid != null) { vod.gridCategory.value = null; menuOpen = false }
                            else if (app.back()) menuOpen = false else when (rootBack(top, true, exitHint, settings.confirmExit)) {
                                RootBack.FOCUS_MENU -> Unit
                                RootBack.SHOW_HINT -> exitHint = true
                                RootBack.EXIT -> finishAndRemoveTask()
                            }
                        },
                        footer = { dev.blune.tellie.ui.MenuCorner(settings.showDateTime, settings.showDate, null, null) },
                        over = { if (exitHint) ExitHint(Modifier.align(Alignment.BottomCenter).padding(bottom = 40.dp)) }) { screens() }
                    dev.blune.tellie.ui.live.ProgrammeInfoDialog(live)
                    // keyed: live → catch-up (Restart) swaps one Player for another here, and PlayerScreen's live-only state calls must not be reused
                    (top as? Screen.Player ?: leaving)?.let { p -> androidx.compose.runtime.key(p) { PlayerScreen(app.player, p.title, live.takeIf { p.live }, onGuide = { app.back() }, matchFrameRate = settings.matchFrameRate, clockCorner = settings.playerClockCorner, showClock = settings.playerClock == dev.blune.tellie.data.settings.PlayerClock.ALL ||
                            settings.playerClock == dev.blune.tellie.data.settings.PlayerClock.LIVE && p.live, aspect = settings.videoAspect,
                            intro = vod.intro.collectAsState().value?.takeIf { !p.live && it.first == app.player.playingUrl.collectAsState().value }?.second,
                            next = app.player.playingUrl.collectAsState().value?.takeIf { !p.live }?.let { url ->
                                val auto = vod.autoplayNext.collectAsState().value
                                val after = remember(url) { vod.nextAfter(url) }
                                if (after == null) null else dev.blune.tellie.ui.NextUp(url, auto, onStay = { vod.stayOn(url) }, onPlay = {
                                    vod.playNext(url, pressed = true)?.let { (item, ep) -> app.retitlePlayer(getString(dev.blune.tellie.R.string.vod_episode_title, item.name, ep.season, ep.number)) }
                                })
                            },
                            // Plus, Retro and Gamestation show their categories with the guide already.
                            onCategories = { live.openRail = true; app.back() },
                            onSettings = { app.openSettings(dev.blune.tellie.ui.settings.SettingsGroup.PLAYLISTS) }) } }
                    // Connection questions and recording notices, over every screen.
                    val gate = (application as IptvApp).container.parental
                    val locked by gate.locked.collectAsState(initial = false)
                    // Lock Now locks while on screen: the sound goes too, and comes back once the PIN opens the app again.
                    LaunchedEffect(locked) {
                        if (locked) app.player.toBackground() else if (app.stack.value.last() != Screen.MultiWatch) app.player.toForeground()
                        if (locked) menuOpen = false // the menu is a window of its own: not over the PIN
                    }
                    // Nothing pops up over, or names what's on behind, a locked app.
                    if (!locked) {
                    dev.blune.tellie.recording.PromptHost((application as IptvApp).container.recordings) {
                        if ((app.stack.value.last() as? Screen.Player)?.live == true) app.back()
                    }
                    dev.blune.tellie.ui.live.NumberEntryBox(live)
                    // Watch from a reminder: leave any player (a recording keeps its place), then the channel as from search.
                    dev.blune.tellie.ui.live.ReminderPrompt(live) { ch ->
                        while (app.stack.value.last() is Screen.Player && app.back()) Unit
                        selectTab(Tab.LIVE); searchChannel(ch)
                    }
                    // #96: a followed team's game about to start; Watch as from the reminder above.
                    LaunchedEffect(settings.sportsReminders, settings.sportsTeams) { if (settings.sportsReminders) sportsVm.watchReminders() }
                    dev.blune.tellie.ui.sports.GameReminderPrompt(sportsVm, live, onWatch = { ch ->
                        while (app.stack.value.last() is Screen.Player && app.back()) Unit
                        selectTab(Tab.LIVE); searchChannel(ch)
                    }, onMatch = app::openMatch)
                    dev.blune.tellie.ui.settings.PairingPrompt((application as IptvApp).container.sync)
                    val box = (application as IptvApp).container
                    dev.blune.tellie.ui.settings.PairLinkPrompt(box.sync,
                        allowed = { !box.settings.settings.first().let { it.parentalOn && it.parentalPin != null } || box.parental.askPin() },
                        firstRun = { box.db.providerDao().ids().isEmpty() }, onFirstRun = app::followMaster)
                    dev.blune.tellie.ui.ParentalPrompt((application as IptvApp).container.parental, settings)
                    dev.blune.tellie.data.update.UpdatePrompt((application as IptvApp).container.updater, (application as IptvApp).container.background)
                    dev.blune.tellie.data.update.WhatsNewPrompt((application as IptvApp).container.updater)
                    }
                    if (locked) dev.blune.tellie.ui.LockScreen(gate) { moveTaskToBack(true) }
                    if (exitHint && !menuOpen) ExitHint(Modifier.align(Alignment.BottomCenter).padding(bottom = 40.dp))
                }
            }
            }
            }
        }
    }

    /** "Press ↩ to exit", after Back on the menu. */
    @androidx.compose.runtime.Composable
    private fun ExitHint(modifier: Modifier) = dev.blune.tellie.ui.InfoBar(
        buildAnnotatedString {
            val hint = androidx.compose.ui.res.stringResource(dev.blune.tellie.R.string.live_exit_hint, "\u0000")
            val at = hint.indexOf('\u0000')
            append(hint.substring(0, at))
            withStyle(SpanStyle(fontSize = 22.sp, fontWeight = FontWeight.Bold)) { append("↩") }
            append(hint.substring(at + 1))
        },
        modifier,
    )

    private var opening = dev.blune.tellie.ui.Opening(play = false)
    /** The key that skipped the opening logo: its release mustn't reach the screen under it. */
    private var skipKey = 0

    override fun dispatchKeyEvent(event: android.view.KeyEvent): Boolean {
        val down = event.action == android.view.KeyEvent.ACTION_DOWN
        // Not volume or media keys, which are system keys too.
        if (opening.playing && down && (!event.isSystem || event.keyCode == android.view.KeyEvent.KEYCODE_BACK)) {
            skipKey = event.keyCode
            opening.end()
            return true
        }
        if (skipKey != 0 && event.keyCode == skipKey) {
            if (!down) skipKey = 0
            return true
        }
        if (remoteButton(event)) return true
        return super.dispatchKeyEvent(event)
    }

    private var buttonKey = 0 // a button handled below: its release (and repeats) mustn't reach the screen either

    /** Settings › Remote: "press the button" first, then any button the user gave an action. */
    private fun remoteButton(event: android.view.KeyEvent): Boolean {
        val code = event.keyCode
        if (event.action != android.view.KeyEvent.ACTION_DOWN) return (code == buttonKey).also { if (it && event.action == android.view.KeyEvent.ACTION_UP) buttonKey = 0 }
        if (event.repeatCount > 0) return code == buttonKey
        val settings = app.settings.value
        dev.blune.tellie.data.settings.RemoteCapture.listener?.let { listener ->
            if (code == android.view.KeyEvent.KEYCODE_BACK) { listener(-1); buttonKey = code; return true } // -1: cancelled
            if (!dev.blune.tellie.data.settings.assignableKey(code, settings.numberButtonsForChannels)) return false
            listener(code); buttonKey = code; return true
        }
        // Info shows the programme without being set up, where there is one to show, and Guide opens the guide.
        val action = dev.blune.tellie.data.settings.activeRemoteButtons(settings)[code]
            ?: dev.blune.tellie.data.settings.RemoteAction.PROGRAMME_INFO.takeIf { code == android.view.KeyEvent.KEYCODE_INFO && onLive() }
            ?: dev.blune.tellie.data.settings.RemoteAction.GUIDE.takeIf { code == android.view.KeyEvent.KEYCODE_GUIDE }
            ?: return false
        // Not while a playlist is being added: there is nowhere to go yet.
        if (app.stack.value.any { it is dev.blune.tellie.ui.Screen.Setup }) return false
        buttonKey = code
        runRemoteAction(action)
        return true
    }

    /** The guide, or a channel full screen. */
    private fun onLive() = app.stack.value.last().let { it == dev.blune.tellie.ui.Screen.Live || (it as? dev.blune.tellie.ui.Screen.Player)?.live == true }

    private fun runRemoteAction(action: dev.blune.tellie.data.settings.RemoteAction) {
        fun go(tab: dev.blune.tellie.ui.Tab) {
            if (tab != dev.blune.tellie.ui.Tab.SETTINGS || app.stack.value.last() !is dev.blune.tellie.ui.Screen.Settings) app.selectTab(tab)
        }
        when (action) {
            dev.blune.tellie.data.settings.RemoteAction.LAST_CHANNEL -> {
                if (app.stack.value.last() !is dev.blune.tellie.ui.Screen.Player) go(dev.blune.tellie.ui.Tab.LIVE)
                live.lastChannel()
            }
            dev.blune.tellie.data.settings.RemoteAction.RECORD -> live.focused.value?.let(live::recordNow)
            // In the guide, the programme highlighted; full screen, what is on now.
            dev.blune.tellie.data.settings.RemoteAction.PROGRAMME_INFO -> if (onLive()) live.focused.value?.let {
                if (app.stack.value.last() == dev.blune.tellie.ui.Screen.Live) live.showInfo(it, live.highlightedTime()) else live.showInfo(it)
            }
            // The guide is Live's page: from a channel full screen it closes back to it, the channel still playing.
            dev.blune.tellie.data.settings.RemoteAction.LIVE_TV, dev.blune.tellie.data.settings.RemoteAction.GUIDE -> go(dev.blune.tellie.ui.Tab.LIVE)
            dev.blune.tellie.data.settings.RemoteAction.HOME -> go(dev.blune.tellie.ui.Tab.HOME)
            dev.blune.tellie.data.settings.RemoteAction.MOVIES -> go(dev.blune.tellie.ui.Tab.MOVIES)
            dev.blune.tellie.data.settings.RemoteAction.SERIES -> go(dev.blune.tellie.ui.Tab.SERIES)
            dev.blune.tellie.data.settings.RemoteAction.SPORTS -> go(dev.blune.tellie.ui.Tab.SPORTS)
            dev.blune.tellie.data.settings.RemoteAction.SEARCH -> go(dev.blune.tellie.ui.Tab.SEARCH)
            dev.blune.tellie.data.settings.RemoteAction.RECORDINGS -> go(dev.blune.tellie.ui.Tab.RECORDINGS)
            dev.blune.tellie.data.settings.RemoteAction.SETTINGS -> go(dev.blune.tellie.ui.Tab.SETTINGS)
        }
    }

    override fun dispatchTouchEvent(event: android.view.MotionEvent): Boolean {
        if (opening.playing) { if (event.actionMasked == android.view.MotionEvent.ACTION_DOWN) opening.end(); return true }
        return super.dispatchTouchEvent(event)
    }

    private companion object { /** This process has opened the app before. */ var opened = false }

    /** The last start crashed (#69): only its report is shown, so nothing else may touch the view models. */
    private var crashScreen = false

    override fun onStop() {
        super.onStop()
        if (crashScreen) return
        resumeJob?.cancel()
        // A locked app comes back to its lock screen: Multi-Watch's tiles mustn't play behind it.
        if (app.settings.value.locksApp() && !isChangingConfigurations) app.leaveMulti()
        // Don't keep streaming (or holding the provider's connection) after the user leaves the app.
        app.player.toBackground()
        if (app.stack.value.last() != Screen.MultiWatch) app.dropTiles() // tiles kept while picking a channel (#138) stop too
        if (!isChangingConfigurations) (application as IptvApp).container.parental.relock() // "Until the app closes"
    }

    /**
     * Picture-in-picture, phones and tablets only: leaving the app (Home, the gesture bar, the recents key) from a full-screen
     * channel or film keeps it playing in a small window. On a TV the player stops with the app, as onStop does.
     */
    override fun onUserLeaveHint() {
        super.onUserLeaveHint()
        // Leanback and no-touchscreen too: some boxes report themselves as phones (see onCreate).
        val tv = isTv(this) || packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK) ||
            !packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_TOUCHSCREEN)
        if (tv || crashScreen || opening.playing || android.os.Build.VERSION.SDK_INT < 26) return
        if (app.stack.value.lastOrNull() !is Screen.Player || !packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_PICTURE_IN_PICTURE)) return
        runCatching {
            enterPictureInPictureMode(android.app.PictureInPictureParams.Builder().setAspectRatio(android.util.Rational(16, 9)).build())
        }
    }

    override fun onPictureInPictureModeChanged(isInPictureInPictureMode: Boolean, newConfig: android.content.res.Configuration) {
        super.onPictureInPictureModeChanged(isInPictureInPictureMode, newConfig)
        dev.blune.tellie.ui.PipState.active = isInPictureInPictureMode
    }

    override fun onStart() {
        super.onStart()
        if (crashScreen) return
        // TV boxes keep the app alive for days: check on every return to it, at most once an hour.
        lifecycleScope.launch { (application as IptvApp).container.updater.check() }
        (application as IptvApp).container.sync.onForeground()
        // Something may have been watched in Jellyfin's or Plex's own app since Tellie was last on screen.
        lifecycleScope.launch { (application as IptvApp).container.providerRepository.importResumeAll(minGapMs = 30_000) }
        dev.blune.tellie.work.EpgRefreshWorker.runOverdue(this)
    }

    private var resumeJob: kotlinx.coroutines.Job? = null

    /** Not in onStart: the "Open with" list only pauses the app, and cancelling it must bring the channel back (#77). */
    override fun onResume() {
        super.onResume()
        if (crashScreen) return
        // Multi-Watch's tiles start again by themselves; the main player's stream waits until it closes.
        // A locked app: the stream comes back once the PIN has been given.
        resumeJob?.cancel()
        resumeJob = lifecycleScope.launch {
            (application as IptvApp).container.parental.awaitOpen()
            if (app.stack.value.last() != Screen.MultiWatch) app.player.toForeground()
        }
    }
}

internal fun isTv(c: android.content.Context) =
    (c.getSystemService(android.content.Context.UI_MODE_SERVICE) as? android.app.UiModeManager)?.currentModeType == android.content.res.Configuration.UI_MODE_TYPE_TELEVISION

/** Live pause › Save to as the player's [dev.blune.tellie.player.ShiftPlace]; a missing drive or unset share falls back to this box. */
private fun android.app.Activity.shiftPlace(to: dev.blune.tellie.recording.RecStorage, usb: String?, smb: dev.blune.tellie.recording.SmbSettings) = when (to) {
    dev.blune.tellie.recording.RecStorage.INTERNAL -> dev.blune.tellie.player.ShiftPlace.Internal
    dev.blune.tellie.recording.RecStorage.USB -> dev.blune.tellie.recording.usbDirs(this).let { d -> d.firstOrNull { it.path == usb } ?: d.firstOrNull() }
        ?.let { dev.blune.tellie.player.ShiftPlace.Folder(it) }
        ?: dev.blune.tellie.player.ShiftPlace.Internal
    dev.blune.tellie.recording.RecStorage.SMB -> if (!smb.complete) dev.blune.tellie.player.ShiftPlace.Internal
        else dev.blune.tellie.player.ShiftPlace.Smb(smb, android.provider.Settings.Secure.getString(contentResolver, android.provider.Settings.Secure.ANDROID_ID) ?: android.os.Build.MODEL)
}

/** What was typed to search is not kept once another page is chosen. A title opened from the results, and Back, leave it. */
@androidx.compose.runtime.Composable
private fun ForgetSearch(tab: dev.blune.tellie.ui.Tab, search: kotlinx.coroutines.flow.MutableStateFlow<String>, titles: kotlinx.coroutines.flow.MutableStateFlow<String>) {
    androidx.compose.runtime.LaunchedEffect(tab) {
        if (tab != dev.blune.tellie.ui.Tab.SEARCH) search.value = ""
        if (tab != dev.blune.tellie.ui.Tab.MOVIES && tab != dev.blune.tellie.ui.Tab.SERIES) titles.value = ""
    }
}
