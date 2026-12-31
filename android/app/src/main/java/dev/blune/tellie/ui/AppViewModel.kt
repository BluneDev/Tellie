package dev.blune.tellie.ui

import dev.blune.tellie.data.source.uiText
import dev.blune.tellie.R
import android.app.Application
import android.net.Uri
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import dev.blune.tellie.data.parental.parentalLocked
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.launch
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.withContext
import dev.blune.tellie.IptvApp
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.stateIn
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.catalogue.parseStripList
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.model.StreamFormat
import dev.blune.tellie.data.source.XtreamAuthException
import dev.blune.tellie.ui.vod.VodItem
import dev.blune.tellie.ui.vod.item
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.work.EpgRefreshWorker

sealed interface Screen {
    data object Loading : Screen
    data object Home : Screen
    /** Add a playlist, or edit [editId]. */
    data class Setup(val editId: Long? = null) : Screen
    data class Settings(val group: dev.blune.tellie.ui.settings.SettingsGroup? = null, val servers: Boolean = false) : Screen {
        /** The group showing (null: the panels), kept here so a rebuild of the screen (a theme change) comes back to it. */
        var open: dev.blune.tellie.ui.settings.SettingsGroup? = group
    }
    data object Live : Screen
    data object Vod : Screen
    data object Search : Screen
    data class Detail(val item: VodItem) : Screen
    /** [recordingId]: a recording is playing; its position is saved on Back. [kept]: a film or episode brought back full screen from the small picture. */
    data class Player(val title: String, val live: Boolean, val recordingId: Long? = null, val kept: Kind? = null) : Screen
    data object Recordings : Screen
    data object Sports : Screen
    data class SportsMatch(val game: dev.blune.tellie.data.sports.Game) : Screen
    /** #65: up to four live channels at once (AppViewModel.multi). */
    data object MultiWatch : Screen
}

/** A film or an episode left playing after Back: shown small, top right, until it is stopped or something else plays. */
data class KeptVod(val url: String, val title: String, val kind: Kind)

enum class RootBack { FOCUS_MENU, SHOW_HINT, EXIT }

/**
 * Back at a root screen: first press jumps to the top menu, the next shows the exit prompt, the one after exits.
 * With [confirmExit] off, Back at a root exits at once.
 */
fun rootBack(top: Screen, menuFocused: Boolean, hintShowing: Boolean, confirmExit: Boolean) = when {
    !confirmExit || (top != Screen.Live && top != Screen.Vod && top != Screen.Search && top != Screen.Recordings && top != Screen.Sports) -> RootBack.EXIT
    !menuFocused -> RootBack.FOCUS_MENU
    !hintShowing -> RootBack.SHOW_HINT
    else -> RootBack.EXIT
}

/** Play on Start › First favourite: [s] pointed at the first favourite of the playlist in use, played from Favourites. */
fun startingOn(s: AppSettings, favourites: List<ChannelEntity>, active: Long): AppSettings {
    val first = favourites.firstOrNull { it.providerId == active }
    return if (!s.lastChannelOnStart || !s.startOnFavourite || first == null) s
    else s.copy(lastLiveChannelId = first.id, lastLiveEntryKey = dev.blune.tellie.data.repo.RailEntry.Favourites.key)
}

/** The screens at launch; the Player's title is filled in once the channel has loaded. */
fun startStack(hasProvider: Boolean, s: AppSettings, lastChannelExists: Boolean): List<Screen> = when {
    !hasProvider -> listOf(Screen.Setup())
    s.lastChannelOnStart && s.lastLiveChannelId != null && lastChannelExists -> listOf(Screen.Live, Screen.Player("", live = true))
    s.homePage -> listOf(Screen.Home)
    else -> listOf(Screen.Live)
}

/** What the loading screen is for. */
enum class FormJob { ADD, EDIT, RESTORE, FOLLOW }

/**
 * The add / edit playlist form: [load] while it imports ([busy]), then [countries] to show and [popular] channels to pick favourites from (adding),
 * then [result]. These say what is being imported themselves: the form may have been left and opened for another playlist.
 */
data class FormState(
    val busy: Boolean = false, val error: String? = null, val load: LoadState? = null, val result: dev.blune.tellie.data.repo.SyncResult? = null,
    val countries: List<dev.blune.tellie.data.db.CountryCount>? = null,
    val popular: List<dev.blune.tellie.data.catalogue.PopularCountry>? = null, val favourites: Int = 0,
    val job: FormJob = FormJob.ADD, val notice: String? = null, val name: String = "", val m3u: Boolean = false, val guide: Boolean = true, val providerId: Long? = null,
)

/** Navigation stack, provider setup form and the shared player. */
class AppViewModel(app: Application) : AndroidViewModel(app) {
    private val c = (app as IptvApp).container
    private fun str(@androidx.annotation.StringRes id: Int, vararg a: Any): String = getApplication<Application>().getString(id, *a)
    val player get() = c.playerManager

    val stack = MutableStateFlow<List<Screen>>(listOf(Screen.Loading))
    val tab = MutableStateFlow(Tab.LIVE)
    val keptVod = MutableStateFlow<KeptVod?>(null)
    private val keptShowing get() = keptVod.value?.let { it.url == player.playingUrl.value } == true
    val form = MutableStateFlow(FormState())
    val settings: StateFlow<AppSettings> = c.settings.settings.stateIn(viewModelScope, SharingStarted.Eagerly, AppSettings())
    /** Set once at launch when the app opens full screen on the last channel; the activity hands it to LiveViewModel. */
    val startChannel = MutableStateFlow<ChannelEntity?>(null)
    private var hasProvider = false

    init {
        // EPG schedule follows the interval setting (re-enqueued with UPDATE when it changes).
        viewModelScope.launch {
            c.settings.settings.map { it.epgUpdateIntervalHours }.distinctUntilChanged()
                .collect { EpgRefreshWorker.schedule(getApplication(), it) }
        }
        viewModelScope.launch {
            // One periodic run at the shorter interval; each playlist or server is synced only once its own interval is up.
            c.settings.settings.map { minOf(it.playlistUpdateHours, it.serverUpdateHours) }.distinctUntilChanged()
                .collect { dev.blune.tellie.work.CatalogueSyncWorker.schedule(getApplication(), it) }
        }
        viewModelScope.launch {
            // Off: still collapse a backlog of queued runs left by 0.5.1 and older.
            EpgRefreshWorker.runNow(getApplication(), automatic = true, backlogOnly = !c.settings.settings.first().epgUpdateOnStart)
        }
        viewModelScope.launch {
            c.watchNext
            val link = homeCard.also { homeCard = null }
            val active = c.providerRepository.activeProviderId.first()
            hasProvider = active != null
            // A home screen card (#67): its channel plays, whatever Last channel on start says.
            var s = c.settings.settings.first().let { if (link == dev.blune.tellie.home.WatchNext.LIVE) it.copy(lastChannelOnStart = true) else it }
            if (link != dev.blune.tellie.home.WatchNext.LIVE && s.startOnFavourite && active != null) {
                val strip = dev.blune.tellie.data.catalogue.channelStrip(c.db.providerDao().get(active)?.nameStrip, s.removeNameSymbols)
                val from = startingOn(s, dev.blune.tellie.data.repo.ChannelSort.shownFavourites(c.db, c.settings, active, strip), active)
                if (from !== s) c.settings.update { it.copy(lastLiveChannelId = from.lastLiveChannelId, lastLiveEntryKey = from.lastLiveEntryKey) }
                s = from
            }
            // Must belong to the active playlist: the id may be left over from one since switched or deleted.
            val last = s.lastLiveChannelId?.let { c.db.channelDao().get(it) }?.takeIf { it.providerId == active }
            val start = startStack(hasProvider, s, last != null)
            if (start.last() is Screen.Player && last != null) {
                startChannel.value = last
                stack.value = listOf(Screen.Live, Screen.Player(last.displayName(dev.blune.tellie.data.catalogue.channelStrip(c.db.providerDao().get(last.providerId)?.nameStrip, s.removeNameSymbols)), live = true))
            } else {
                stack.value = start
                if (start.last() == Screen.Home) tab.value = Tab.HOME
            }
            val (kind, id) = dev.blune.tellie.home.WatchNext.vodTarget(link) ?: return@launch
            val item = (if (kind == Kind.MOVIE) c.db.movieDao().byIds(listOf(id)).firstOrNull()?.item() else c.db.seriesDao().byIds(listOf(id)).firstOrNull()?.item())
            if (item != null && hasProvider) { tab.value = if (kind == Kind.MOVIE) Tab.MOVIES else Tab.SERIES; stack.value = listOf(Screen.Vod, Screen.Detail(item)) }
        }
    }

    companion object {
        /** The home screen card the app was opened from, set by MainActivity before this is created. */
        @Volatile var homeCard: String? = null
    }

    private fun push(s: Screen) {
        // #142 Lock settings: the PIN first, remembered like a locked channel's (Ask for the PIN).
        if (s is Screen.Settings && settings.value.let { it.lockSettings && it.parentalOn && it.parentalPin != null }) viewModelScope.launch {
            if (c.parental.allow(true, "settings", 0, ask = true)) stack.value = stack.value + s
        } else stack.value = stack.value + s
    }

    fun selectTab(t: Tab) {
        if (pickingMulti && t != Tab.LIVE) { pickingMulti = false; dropTiles() } // gave up adding: the hidden tiles stop
        if (t == Tab.SETTINGS) { push(Screen.Settings()); return }
        // The live preview shouldn't keep playing behind other pages; a kept film stays in its corner on Movies and Series.
        if (t != Tab.LIVE && !((t == Tab.MOVIES || t == Tab.SERIES) && keptShowing)) player.stop()
        tab.value = t
        stack.value = listOf(when (t) { Tab.HOME -> Screen.Home; Tab.LIVE -> Screen.Live; Tab.SEARCH -> Screen.Search; Tab.RECORDINGS -> Screen.Recordings; Tab.SPORTS -> Screen.Sports; else -> Screen.Vod })
    }

    fun addPlaylist() { resetForm(); push(Screen.Setup()) }

    /** An import left running in the background (an edit) keeps its progress. */
    private fun resetForm() { if (!form.value.busy) form.value = FormState() }

    fun editPlaylist(id: Long) { resetForm(); push(Screen.Setup(id)) }

    suspend fun provider(id: Long): ProviderEntity? = c.db.providerDao().get(id)

    fun open(item: VodItem) = push(Screen.Detail(item))

    /** Gamestation: an XMB Settings item opens Settings on that group. */
    fun openSettings(group: dev.blune.tellie.ui.settings.SettingsGroup) = push(Screen.Settings(group))

    /** The first screen's Plex, Jellyfin or Emby: straight to Media servers. */
    fun openMediaServers() = push(Screen.Settings(dev.blune.tellie.ui.settings.SettingsGroup.PLAYLISTS, servers = true))

    fun playFullScreen(title: String, live: Boolean, kept: Kind? = null) = push(Screen.Player(title, live, kept = kept))

    /** The small picture's Full screen. */
    fun watchKept() { keptVod.value?.takeIf { keptShowing }?.let { playFullScreen(it.title, live = false, kept = it.kind) } }

    /** The catch-up programme left playing in the guide's small picture: its link and title. */
    private var keptCatchUp: Pair<String, String>? = null

    /** The guide's small picture tapped while catch-up plays in it. */
    fun watchCatchUp() { keptCatchUp?.takeIf { it.first == player.playingUrl.value }?.let { playFullScreen(it.second, live = false) } }

    /** The small picture's Stop. */
    fun stopKept() { if (keptShowing) player.stop(); keptVod.value = null }

    /** #71: the next episode took over the full-screen player. */
    fun retitlePlayer(title: String) { (stack.value.last() as? Screen.Player)?.let { stack.value = stack.value.dropLast(1) + it.copy(title = title) } }

    fun openMatch(g: dev.blune.tellie.data.sports.Game) = push(Screen.SportsMatch(g))
    /** #144: channel search over the match page, so Back returns to it. */
    fun openSearch() = push(Screen.Search)

    /** A finished (or stopped) recording, from where it was left. */
    fun playRecording(r: dev.blune.tellie.recording.RecordingEntity) {
        val location = r.location ?: return
        viewModelScope.launch {
            c.parental.awaitOpen()
            val s = c.settings.settings.first()
            if (s.parentalOn) {
                // A recording of a locked channel is as locked as the channel; it keeps no age rating of its own.
                val ch = r.channelId?.let { c.db.channelDao().get(it) }
                val catLocked = ch?.categoryId?.let { c.db.categoryDao().get(it) }?.parentalLock == true
                if (!c.parental.allow(s.parentalLocked(ch?.parentalLock == true || catLocked, null), "r${r.id}", Long.MAX_VALUE, ask = true)) return@launch
            }
            val headers = if (r.serverId == null) emptyMap() else c.serverRecorder.headers(r) ?: run {
                c.recordings.prompt.value = dev.blune.tellie.recording.Prompt.Notice(r.title, res = R.string.v13_dis_no_key)
                return@launch
            }
            player.playRecording(location, r.positionMs, headers)
            push(Screen.Player(r.title, live = false, recordingId = r.id))
        }
    }

    /** #65 Multi-Watch's channels, kept until the app closes so more can be added from the player menu or SportsHub. */
    val multi = MutableStateFlow<List<dev.blune.tellie.data.db.ChannelEntity>>(emptyList())

    /** #138 Multi-Watch tiles' players by channel: they outlive the screen while a channel is picked to add, so the others don't reconnect. */
    private val tiles = HashMap<Long, dev.blune.tellie.player.PlayerManager>()
    fun tilePlayer(id: Long, make: () -> dev.blune.tellie.player.PlayerManager) = tiles.getOrPut(id, make)
    /** Releases the tile players of channels not in [keep]. */
    fun dropTiles(keep: Set<Long> = emptySet()) { tiles.keys.filter { it !in keep }.forEach { tiles.remove(it)?.release() } }
    override fun onCleared() = dropTiles()

    /** Adds [ch] (a fifth replaces the last) and opens Multi-Watch; the main player lets go of its stream until it closes. */
    fun addToMulti(ch: dev.blune.tellie.data.db.ChannelEntity) {
        multi.value = withMulti(multi.value, ch)
        dropTiles(multi.value.mapTo(HashSet()) { it.id })
        if (stack.value.last() != Screen.MultiWatch) { player.toBackground(); push(Screen.MultiWatch) }
    }

    fun removeFromMulti(ch: dev.blune.tellie.data.db.ChannelEntity) {
        multi.value = multi.value.filter { it.id != ch.id }
        dropTiles(multi.value.mapTo(HashSet()) { it.id })
        if (multi.value.isEmpty() && stack.value.last() == Screen.MultiWatch) back()
    }

    /** #81: [ch] takes the main picture. */
    fun makeMultiMain(ch: dev.blune.tellie.data.db.ChannelEntity) { multi.value = listOf(ch) + multi.value.filter { it.id != ch.id } }

    fun setMultiPip(on: Boolean) { viewModelScope.launch { c.settings.update { it.copy(multiPip = on) } } }

    /** #65 "Add channel" on a tile: the guide opens, and the next channel picked for full screen joins Multi-Watch instead. */
    var pickingMulti = false
        private set

    fun pickForMulti() {
        if (stack.value.last() != Screen.MultiWatch) return
        player.forgetResume()
        pickingMulti = true
        selectTab(Tab.LIVE)
    }

    /** The guide's full-screen pick while [pickingMulti]: true when it was taken for Multi-Watch. */
    fun takeMultiPick(ch: dev.blune.tellie.data.db.ChannelEntity): Boolean {
        if (!pickingMulti) return false
        pickingMulti = false
        addToMulti(ch)
        return true
    }

    /** Back in the guide while picking: back to Multi-Watch without adding. */
    fun cancelMultiPick(): Boolean {
        if (!pickingMulti) return false
        pickingMulti = false
        if (multi.value.isEmpty()) return false
        player.toBackground(); push(Screen.MultiWatch)
        return true
    }

    /** Leaves Multi-Watch without playing the stream it paused (a tile's channel goes full screen next). */
    fun leaveMulti() {
        if (stack.value.last() != Screen.MultiWatch) return
        player.forgetResume()
        dropTiles()
        stack.value = leftMulti(stack.value)
    }

    /** Returns false at a root screen, so the activity can finish. */
    fun back(): Boolean {
        val top = stack.value.last()
        if (stack.value.size == 1) return false
        // Live full screen returns to the guide with the same stream still in the preview.
        if (top is Screen.Player && top.recordingId != null) {
            val p = player.player
            val at = p.currentPosition.takeIf { p.duration <= 0 || it < p.duration - 30_000 } ?: 0 // watched to the end: start over next time
            viewModelScope.launch { c.recordings.setPosition(top.recordingId, at) }
        }
        // #140: catch-up opened from the guide carries on in the preview until something else is picked.
        val keepCatchUp = top is Screen.Player && !top.live && top.recordingId == null && stack.value.getOrNull(stack.value.size - 2) == Screen.Live
        // A film or an episode plays on behind the pages it was opened from, as live TV does behind the guide.
        var keep = false
        if (top is Screen.Player && !top.live && top.recordingId == null && settings.value.keepPlayingVod) {
            val kind = (stack.value.getOrNull(stack.value.size - 2) as? Screen.Detail)?.item?.kind ?: top.kept
            val url = player.playingUrl.value
            if (kind != null && url != null && player.isVodPlaying && !player.ended()) {
                keptVod.value = KeptVod(url, top.title, kind)
                keep = true
                player.beforeStop() // the place is saved, as when it stops
            }
        }
        if (top is Screen.Player && !top.live && !keepCatchUp && !keep) player.stop()
        if (keepCatchUp) keptCatchUp = player.playingUrl.value?.let { it to (top as Screen.Player).title }
        stack.value = stack.value.dropLast(1)
        // Search has no small picture.
        if (top is Screen.Detail && stack.value.last() == Screen.Search && keptShowing) stopKept()
        if (top == Screen.MultiWatch) { dropTiles(); player.toForeground() } // the stream it paused
        // A channel played from search: there is no preview to return to.
        if (top is Screen.Player && stack.value.last() == Screen.Search) player.stop()
        // Catch-up opened from live full screen: back to the live stream.
        if (top is Screen.Player && !top.live && (stack.value.last() as? Screen.Player)?.live == true) resumeLive()
        // Back from Settings on the first-run form: a restore there has added playlists, so go on to the guide (#37).
        if (top is Screen.Settings && stack.value == listOf(Screen.Setup())) viewModelScope.launch {
            if (c.providerRepository.activeProviderId.first() != null && stack.value == listOf(Screen.Setup())) done()
        }
        return true
    }

    /** Set by the activity: plays the live channel again (see [back]). */
    var resumeLive: () -> Unit = {}

    /** A blank [name] keeps the automatic one: the URL's host. */
    fun save(type: ProviderType, url: String, username: String, password: String, epgUrls: String, userAgent: String, editing: ProviderEntity? = null, name: String = "",
             allowSelfSigned: Boolean = false, contentOff: String = "") {
        val trimmed = if (type == ProviderType.DISPATCHARR && url.isNotBlank()) dev.blune.tellie.data.source.dispatcharrBase(url) else url.trim().trimEnd('/')
        if (Uri.parse(trimmed).host.isNullOrEmpty()) {
            form.value = FormState(error = str(R.string.set_b_enter_full_url))
            return
        }
        if (type == ProviderType.STALKER && !dev.blune.tellie.data.source.isValidMac(username)) {
            form.value = FormState(error = str(R.string.set_b_enter_mac_pairs))
            return
        }
        // A Dispatcharr playlist has no user name: its login is the API key alone.
        val login = username.trim().ifEmpty { null }?.takeIf { type != ProviderType.DISPATCHARR }?.let { if (type == ProviderType.STALKER) it.uppercase() else it }
        val pass = (if (type == ProviderType.DISPATCHARR) password.trim() else password).ifEmpty { null }
        val agent = userAgent.trim().ifEmpty { null }
        if (editing != null) {
            saveEdit(editing, editing.copy(name = name.trim().ifEmpty { Uri.parse(trimmed).host ?: editing.name }, url = trimmed, username = login, password = pass, userAgent = agent, allowSelfSigned = allowSelfSigned))
            return
        }
        val entity = ProviderEntity(
            name = name.trim().ifEmpty { Uri.parse(trimmed).host!! }, type = type, url = trimmed,
            username = login, password = pass,
            userAgent = agent, streamFormat = StreamFormat.TS,
            epgOverrideUrls = epgUrls.split('\n', ',', ' ').map { it.trim() }.filter { it.isNotEmpty() },
            lastSync = null, allowSelfSigned = allowSelfSigned, contentOff = contentOff,
        )
        startImport(FormState(busy = true, load = LoadState.of(), name = entity.name, m3u = type == ProviderType.M3U)) { show ->
            var id: Long? = null
            try {
                id = withContext(NonCancellable) { c.providerRepository.add(entity) } // cancelled inside, it would be added with no id to undo
                val r = c.providerRepository.syncNow(id, onStage = { s -> show { it.copy(load = it.load?.after(s, System.currentTimeMillis())) } })
                val countries = c.db.categoryDao().countryCounts(id)
                currentCoroutineContext().ensureActive() // cancelled at the very end: removed, not half kept
                if (c.db.channelDao().anyIn(id).first()) c.providerRepository.setActive(id) // a films-only one leaves Live TV on the playlist in use
                hasProvider = true
                sayWhereItRecords(entity)
                show { it.copy(busy = false, load = null, result = r, countries = countries, providerId = id) }
                if (countries.size < 2) chooseCountries(null)
            } catch (e: Exception) {
                // Cancelled or failed: don't leave a half-added provider behind; the user will retry with corrected details.
                withContext(NonCancellable) { id?.let { c.providerRepository.remove(it) } }
                currentCoroutineContext().ensureActive() // cancelled: nothing to say (a timeout inside the import is an error, though)
                android.util.Log.w("AppViewModel", "Add ${type.name} playlist failed", e) // for Send logs on the form
                show { FormState(error = loadError(e)) }
            }
        }
    }

    /** Tries a Dispatcharr API key, so that a wrong one is found now and not when something fails to record. */
    private fun sayWhereItRecords(p: ProviderEntity) {
        if (p.type != ProviderType.DISPATCHARR) return
        viewModelScope.launch {
            val res = if (p.password.isNullOrBlank()) R.string.v13_dis_box_records else when (c.dispatcharrApi(p).check()) {
                dev.blune.tellie.data.source.DispatcharrAccess.OK -> R.string.v13_dis_ready
                dev.blune.tellie.data.source.DispatcharrAccess.KEY_REFUSED -> R.string.v13_dis_key_refused
                dev.blune.tellie.data.source.DispatcharrAccess.NO_RECORDINGS -> R.string.v13_dis_no_recordings
                dev.blune.tellie.data.source.DispatcharrAccess.UNREACHABLE -> R.string.v13_dis_unreachable
            }
            c.recordings.prompt.value = dev.blune.tellie.recording.Prompt.Notice(p.name, res = res)
        }
    }

    /** The form is left for the welcome screen. */
    fun clearError() { if (form.value.error != null) form.value = FormState() }

    private var importJob: Job? = null
    /** Which import the form shows: one cancelled may still report for a moment. */
    @Volatile private var importRun = 0

    private fun startImport(start: FormState, work: suspend (show: ((FormState) -> FormState) -> Unit) -> Unit) {
        val run = ++importRun
        form.value = start
        importJob = viewModelScope.launch { work { change -> form.update { if (run == importRun) change(it) else it } } }
    }

    /** The loading screen's Cancel / Back: an add is undone; an edit goes on in the background. */
    fun leaveImport() {
        if (form.value.job == FormJob.EDIT) { back(); return }
        importRun++
        importJob?.cancel()
        // Already added, looking for well-known channels: only that is skipped.
        form.value = if (form.value.result != null) form.value.copy(busy = false, load = null) else FormState(job = form.value.job)
    }

    /** The new playlist's countries to show (null = as they are), [matchTv] = also the "Match TV language" setting, for categories added later; then its well-known channels. Only changed ones are written, so a category hidden by a rule stays hidden. */
    fun chooseCountries(shown: Set<String?>?, matchTv: Boolean = false) {
        val s = form.value
        val id = s.providerId ?: return
        val changed = s.countries.orEmpty().filter { shown != null && it.hidden == it.country in shown }
        startImport(s.copy(countries = null, busy = true, load = LoadState.popular(System.currentTimeMillis()))) { show ->
            withContext(NonCancellable) {
                if (matchTv) c.settings.update { it.copy(matchTvLanguage = true) }
                for (hide in listOf(true, false)) {
                    val cs = changed.filter { it.hidden != hide }.map { it.country }
                    cs.filterNotNull().takeIf { it.isNotEmpty() }?.let { c.db.categoryDao().setHiddenForCountries(id, it, hide) }
                    if (null in cs) c.db.categoryDao().setHiddenForNoCountry(id, hide)
                }
                // The guide starts here, not as the playlist loads: downloading and matching it under the countries page made
                // the remote lag on a TV box, and it fetched guides for countries about to be hidden.
                EpgRefreshWorker.runNow(getApplication())
            }
            val popular = if (s.result?.channels == 0) emptyList() else popularIn(id)
            show { it.copy(busy = false, load = null, popular = popular.ifEmpty { null }) }
        }
    }

    /** First run only (cancelling removes every playlist): restores [b] with the loading screen. */
    fun restoreBackup(b: dev.blune.tellie.data.backup.Backup, logins: Map<Int, Pair<String, String>>, message: (Exception) -> String) = firstRunImport(FormJob.RESTORE) { onPlaylist, onStage ->
        val r = c.backup.restore(b, logins, { false }, message, onPlaylist, onStage, after = { c.epgMatcher.rematch(it) })
        EpgRefreshWorker.runNow(getApplication())
        val failed = r.failed.takeIf { it.isNotEmpty() }?.let { str(R.string.set_b_not_copied, it.joinToString()) }
        listOfNotNull(failed, str(R.string.pl_media_servers)).joinToString("\n") to failed
    }

    /** First run only: this box was just paired; copies its master with the loading screen. */
    fun followMaster() = firstRunImport(FormJob.FOLLOW) { onPlaylist, onStage ->
        c.sync.pull(force = true, onPlaylist, onStage)
        c.sync.problem.value.let { it to it }
    }

    /** [work] gives the summary's notice and, for when nothing was added, the error. */
    private fun firstRunImport(job: FormJob, work: suspend (onPlaylist: (dev.blune.tellie.data.backup.BPlaylist) -> Unit, onStage: (dev.blune.tellie.data.repo.SyncStage) -> Unit) -> Pair<String?, String?>) =
        startImport(FormState(busy = true, load = LoadState.of(), job = job)) { show ->
            val counts = java.util.concurrent.ConcurrentHashMap<dev.blune.tellie.data.model.Kind, Int>()
            suspend fun undo() = withContext(NonCancellable) {
                c.db.providerDao().ids().forEach { c.providerRepository.remove(it) }
                if (job == FormJob.FOLLOW) c.sync.setRole(dev.blune.tellie.data.sync.SyncRole.OFF)
            }
            try {
                val (notice, error) = work({ p -> show { it.copy(name = p.name, m3u = p.type == ProviderType.M3U.name, load = LoadState.of()) } }, { s ->
                    if (s is dev.blune.tellie.data.repo.SyncStage.Loaded) counts.merge(s.kind, s.items ?: 0, Int::plus)
                    show { it.copy(load = it.load?.after(s, System.currentTimeMillis())) }
                })
                currentCoroutineContext().ensureActive()
                if (counts.isEmpty()) { // no playlist loaded (a wrong login): back to the page, with nothing half added
                    undo()
                    show { FormState(error = error ?: str(R.string.pl_nothing_added), job = job) }
                } else {
                    hasProvider = true
                    fun n(k: dev.blune.tellie.data.model.Kind) = counts[k] ?: 0
                    show { it.copy(busy = false, load = null, notice = notice, result = dev.blune.tellie.data.repo.SyncResult(0, n(dev.blune.tellie.data.model.Kind.LIVE),
                        n(dev.blune.tellie.data.model.Kind.MOVIE), n(dev.blune.tellie.data.model.Kind.SERIES), 0, 0)) }
                }
            } catch (e: Exception) {
                undo()
                currentCoroutineContext().ensureActive()
                android.util.Log.w("AppViewModel", "First run $job failed", e)
                show { FormState(error = loadError(e), job = job) }
            }
        }

    /** Well-known channels of a new playlist; a failure only means nothing to pick from. */
    private suspend fun popularIn(providerId: Long) = try {
        withContext(Dispatchers.Default) {
            val table = dev.blune.tellie.data.catalogue.parsePopular(getApplication<Application>().assets.open("popular_channels.txt").bufferedReader().use { it.readText() })
            dev.blune.tellie.data.catalogue.findPopular(c.db.channelDao().popularRows(providerId), table, dev.blune.tellie.data.catalogue.tvCountry())
        }
    } catch (e: CancellationException) { throw e } catch (e: Exception) {
        android.util.Log.w("AppViewModel", "Popular channels failed", e); emptyList()
    }

    /** The favourites picked for a new playlist, in the order shown. */
    fun pickFavourites(channels: List<Long>) {
        val p = form.value.providerId ?: return
        form.value = form.value.copy(popular = null, favourites = channels.size)
        viewModelScope.launch {
            val now = System.currentTimeMillis()
            c.db.favouriteDao().addAll(channels.mapIndexed { i, id -> dev.blune.tellie.data.db.FavouriteEntity(p, dev.blune.tellie.data.model.Kind.LIVE, id, now + i) })
        }
    }

    /** Saves the edit and re-syncs with it; if the playlist no longer loads, the old details are put back. A new name alone needs no sync. */
    private fun saveEdit(old: ProviderEntity, new: ProviderEntity) {
        if (new.name != old.name && new == old.copy(name = new.name)) {
            viewModelScope.launch { c.providerRepository.update(new); if (stack.value.last() is Screen.Setup) back() }
            return
        }
        val guide = settings.value.epgUpdateOnPlaylistChange
        startImport(FormState(busy = true, load = LoadState.of(), job = FormJob.EDIT, name = new.name, m3u = new.type == ProviderType.M3U, guide = guide)) { show ->
            c.providerRepository.update(new)
            try {
                val r = c.providerRepository.syncNow(new.id, onStage = { s -> show { it.copy(load = it.load?.after(s, System.currentTimeMillis())) } })
                show { it.copy(busy = false, load = null, result = r) }
                sayWhereItRecords(new)
                // Not waited for (seconds on a big playlist, with every line ticked), and its failure isn't the edit's.
                viewModelScope.launch {
                    try { c.epgMatcher.rematch(new.id) } catch (e: CancellationException) { throw e } catch (e: Exception) { android.util.Log.w("AppViewModel", "Guide match after an edit failed", e) }
                    if (guide) EpgRefreshWorker.runNow(getApplication())
                }
            } catch (e: Exception) {
                withContext(NonCancellable) { c.providerRepository.update(old) }
                android.util.Log.w("AppViewModel", "Edit ${new.type.name} playlist failed", e)
                show { FormState(error = loadError(e) + str(R.string.set_b_not_saved), job = FormJob.EDIT) }
            }
        }
    }

    private fun loadError(e: Exception) = when (e) {
        is XtreamAuthException -> str(R.string.set_b_login_failed, e.uiText(getApplication()) ?: "")
        is dev.blune.tellie.data.source.StalkerException -> str(R.string.set_b_portal_login_failed, e.uiText(getApplication()) ?: "")
        else -> str(R.string.set_b_load_failed, e.uiText(getApplication()) ?: e::class.simpleName ?: "")
    }


    /** Deleting the active playlist restarts at Live on the next one, or at first-run setup if none is left. */
    fun deletePlaylist(id: Long) {
        viewModelScope.launch {
            val wasActive = c.providerRepository.activeProviderId.first() == id
            if (wasActive) player.stop()
            c.providerRepository.remove(id)
            c.logoPack.remove(id) // its unpacked pack folder
            c.logos.pruneCustom() // hand-picked logos of its channels
            hasProvider = c.providerRepository.activeProviderId.first() != null
            if (wasActive) {
                importRun++
                form.value = FormState() // first-run setup must not show the last add/edit result
                tab.value = Tab.LIVE
                stack.value = startStack(hasProvider, settings.value, lastChannelExists = false)
            }
        }
    }

    /** Switches the active playlist and restarts at its Live guide (the Live/VOD/search screens follow the active id). */
    fun usePlaylist(id: Long) {
        viewModelScope.launch {
            player.stop()
            c.providerRepository.setActive(id) // stays in Settings: the playlist page's switch shows it took
        }
    }

    fun done() { importRun++; form.value = FormState(); tab.value = Tab.LIVE; stack.value = listOf(Screen.Live) }

}

/** Four tiles: more is beyond most TV boxes' video decoders. */
const val MULTI_MAX = 4

/** [ch] added to Multi-Watch's [list] once; a fifth replaces the last. */
internal fun withMulti(list: List<dev.blune.tellie.data.db.ChannelEntity>, ch: dev.blune.tellie.data.db.ChannelEntity) =
    if (list.any { it.id == ch.id }) list else (if (list.size >= MULTI_MAX) list.dropLast(1) else list) + ch

/** Multi-Watch closed for a tile's channel full screen: opened from live full screen, that goes too (Back = the guide, not a stale player). */
internal fun leftMulti(stack: List<Screen>): List<Screen> = stack.dropLast(1).let { s -> if ((s.last() as? Screen.Player)?.live == true && s.size > 1) s.dropLast(1) else s }
