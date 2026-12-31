package dev.blune.tellie.ui.settings

import dev.blune.tellie.R
import android.util.Log
import androidx.room.withTransaction
import android.app.Application
import android.net.Uri
import dev.blune.tellie.data.files.SharedFile
import dev.blune.tellie.data.files.listSharedFiles
import dev.blune.tellie.data.logos.PackException
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.withLock
import dev.blune.tellie.IptvApp
import dev.blune.tellie.data.backup.BPlaylist
import dev.blune.tellie.data.backup.Backup
import dev.blune.tellie.data.backup.BackupException
import dev.blune.tellie.data.backup.decodeBackup
import dev.blune.tellie.data.backup.encodeBackup
import dev.blune.tellie.data.backup.listBackups
import dev.blune.tellie.data.backup.needsLogin
import dev.blune.tellie.data.backup.readBackup
import dev.blune.tellie.data.backup.writeBackup
import dev.blune.tellie.data.catalogue.countryLabel
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.catalogue.languageOf
import dev.blune.tellie.data.catalogue.parseStripList
import dev.blune.tellie.data.catalogue.cleaned
import dev.blune.tellie.data.catalogue.tvLanguage
import dev.blune.tellie.data.db.CategoryCount
import dev.blune.tellie.data.db.CategoryEntity
import dev.blune.tellie.data.db.CustomGroupEntity
import dev.blune.tellie.data.db.EpgSourceEntity
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.epg.clearGuide
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.repo.CategoryRepository
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.data.settings.LogoKind
import dev.blune.tellie.data.settings.GuideKind
import dev.blune.tellie.work.EpgRefreshWorker

data class CategoryRow(val category: CategoryEntity, val count: Int)
data class CountryRow(val country: String?, val label: String, val shown: Boolean)
data class LanguageRow(val language: String, val countries: List<CountryRow>)

@OptIn(ExperimentalCoroutinesApi::class)
class SettingsViewModel(app: Application) : AndroidViewModel(app) {
    private val c = (app as IptvApp).container
    val plex = PlexAddFlow(c, viewModelScope)
    val jellyfin = JellyfinAddFlow(c, viewModelScope)
    val emby = JellyfinAddFlow(c, viewModelScope, emby = true)
    val smb = SmbAddFlow(c, viewModelScope)
    val stremio = StremioAddFlow(c, viewModelScope)
    val deletingPlaylists = c.providerRepository.removing
    /** The guide addresses that came with [p] (its own, or typed when it was added): EPG sources' "From your provider". */
    fun ownGuideUrls(p: dev.blune.tellie.data.db.ProviderEntity): Set<String> = p.epgOverrideUrls.toSet() + runCatching { c.providerRepository.ownEpgUrls(p) }.getOrDefault(emptyList())
    val sync get() = c.sync
    private val categoryRepo = CategoryRepository(c.db)

    val settings: StateFlow<AppSettings> = c.settings.settings.stateIn(viewModelScope, SharingStarted.Eagerly, AppSettings())

    fun update(change: (AppSettings) -> AppSettings) { viewModelScope.launch { c.settings.update(change) } }
    fun setTmdbKey(key: String) { c.tmdb.keyChanged(); update { it.copy(tmdbKey = key) } }

    // --- Recording (Settings › Playback › Recording) ---
    fun recordingOff() { viewModelScope.launch { c.settings.update { it.copy(recordingOn = false) }; c.recordings.turnOff() } }
    suspend fun recordingFreeBytes(s: AppSettings): Long? = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) { c.recordingStore(s)?.freeBytes() }
    suspend fun testShare(s: AppSettings): String? = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) { dev.blune.tellie.recording.testShare(c.smbSettings(s)) }
    private fun str(@androidx.annotation.StringRes id: Int, vararg a: Any): String = getApplication<Application>().getString(id, *a)
    fun notice(text: String) { c.recordings.prompt.value = dev.blune.tellie.recording.Prompt.Notice(text) }

    val guideUpdating: StateFlow<Boolean> = EpgRefreshWorker.updating(app).stateIn(viewModelScope, SharingStarted.Eagerly, false)

    /** #162: the running guide update's stage, for "Update now" and the guide's status line. */

    val guideProgress: StateFlow<dev.blune.tellie.work.GuideProgress?> = dev.blune.tellie.work.EpgRefreshWorker.progress(app).stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), null)
    val guideWaiting: StateFlow<Long?> = EpgRefreshWorker.waiting(app).stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), null)
    /** A second press while one runs used to REPLACE (cancel and restart) it. */
    fun refreshGuide() { if (!guideUpdating.value) EpgRefreshWorker.runNow(getApplication()) }
    /** Re-links only; nothing is downloaded. */
    fun setBorrowSiblingGuide(on: Boolean) = launchFor { p ->
        c.settings.update { it.copy(borrowSiblingGuide = on) }
        val m = c.epgMatcher.rematch(p, borrow = on)
        android.util.Log.i("IptvEpg", "Provider $p: ${m.matched} matched (${m.borrowed} borrowed), ${m.unmatched} unmatched")
    }
    /** A short message at the foot of Settings, e.g. after Reset appearance. */
    val notice = kotlinx.coroutines.flow.MutableStateFlow<String?>(null)
    val parental get() = c.parental

    /** EPG sources › an open-source file On/Off; the refresh re-matches without (or with) it. */
    fun setGuideOn(url: String, on: Boolean) {
        viewModelScope.launch { c.settings.update { it.copy(guidesOff = if (on) it.guidesOff - url else it.guidesOff + url) }; EpgRefreshWorker.runNow(getApplication()) }
    }
    fun setGuideOrder(order: List<GuideKind>) {
        viewModelScope.launch { c.settings.update { it.copy(guideOrder = order) }; EpgRefreshWorker.runNow(getApplication()) }
    }

    // --- Playlists and TV guide ---

    val providers: StateFlow<List<ProviderEntity>> = c.db.providerDao().observeAll().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    fun sources(providerId: Long): Flow<List<EpgSourceEntity>> = c.db.epgDao().observeSources(providerId)

    /** The active playlist's EPG sources (TV guide page). */
    val activeSources: StateFlow<List<EpgSourceEntity>> by lazy { perProvider(emptyList()) { sources(it) } } // providerId is declared below

    fun renameSource(id: Long, name: String) { viewModelScope.launch { c.db.epgDao().renameSource(id, name.trim().ifEmpty { null }) } }
    fun setOffset(id: Long, minutes: Int) { viewModelScope.launch { c.db.epgDao().setOffset(id, minutes) } }
    fun setCatchUpOffset(providerId: Long, minutes: Int) { viewModelScope.launch { c.db.providerDao().setCatchUpOffset(providerId, minutes) } }
    fun setOffsetAll(providerId: Long, minutes: Int) { viewModelScope.launch { c.db.epgDao().setOffsetAll(providerId, minutes) } }
    fun addSource(providerId: Long, url: String) {
        viewModelScope.launch { c.providerRepository.addEpgSource(providerId, url.trim(), null); EpgRefreshWorker.runNow(getApplication()) }
    }
    fun removeSource(providerId: Long, id: Long) {
        viewModelScope.launch { c.providerRepository.removeEpgSource(id); c.epgMatcher.rematch(providerId) }
    }

    fun clearGuideData() { viewModelScope.launch { clearGuide(c.db) } }

    /** #126: Recently watched channels and Continue watching (resume points, watched ticks), every playlist. */
    fun clearWatchHistory() { viewModelScope.launch { c.db.recentDao().deleteAll(); c.db.progressDao().deleteAll() } }

    /** The playlist page Edit was opened from; Settings reopens it when it comes back. */
    var playlistToReopen: Long? = null

    /** Progress, then the result line, of "Update playlist now", per playlist. */
    val playlistUpdate = MutableStateFlow<Map<Long, String>>(emptyMap())
    private val updating = mutableSetOf<Long>()
    /** Asked for again while updating (e.g. Movies then Series switched on): the running update read the old switches. */
    private val again = mutableSetOf<Long>()

    /** Turns loading [kind] from [p] on (then updates the playlist so it's fetched now) or off (removed at once). */
    /** Moves a playlist one place up (-1) or down (+1) in your order. */
    fun movePlaylist(id: Long, direction: Int) { viewModelScope.launch { c.db.providerDao().move(id, direction) } }

    fun setLoads(p: dev.blune.tellie.data.db.ProviderEntity, kind: Kind, on: Boolean) {
        viewModelScope.launch {
            // The row passed in can be stale after a quick second toggle: start from what's saved.
            val saved = c.db.providerDao().get(p.id)?.contentOff ?: p.contentOff
            val off = saved.split(',').filter { it.isNotEmpty() && it != kind.name } + listOfNotNull(kind.name.takeIf { !on })
            if (on) { c.db.providerDao().setContentOff(p.id, off.joinToString(",")); updatePlaylist(p.id) }
            else try { c.providerRepository.stopLoading(p.id, kind, off.joinToString(",")) } catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                Log.w("SettingsViewModel", "Removing $kind failed", e) // the next update removes it; never crash the app
            }
        }
    }

    /** #74: what the provider says about [p]'s login; null when it doesn't answer. */
    suspend fun account(p: dev.blune.tellie.data.db.ProviderEntity): dev.blune.tellie.data.source.XUserInfo? =
        (c.sourceFor(p) as? dev.blune.tellie.data.source.XtreamSource)?.account()

    /** A media server's name, address or (SMB) login edited in place; a new address or login loads it again. */
    fun editServer(id: Long, resync: Boolean, change: (dev.blune.tellie.data.db.ProviderEntity) -> dev.blune.tellie.data.db.ProviderEntity) {
        viewModelScope.launch {
            val p = c.db.providerDao().get(id) ?: return@launch
            c.providerRepository.update(change(p))
            if (resync) updatePlaylist(id)
        }
    }

    fun setEnabled(id: Long, on: Boolean) { viewModelScope.launch { c.db.providerDao().setEnabled(id, on) } }
    fun setHideNewCategories(id: Long, on: Boolean) { viewModelScope.launch { c.db.providerDao().setHideNewCategories(id, on) } }

    fun updatePlaylist(id: Long) {
        if (!updating.add(id)) { again += id; return } // runs once more when this one ends, not two full syncs at once
        fun show(text: String) { playlistUpdate.value = playlistUpdate.value + (id to text) }
        show(str(R.string.set_b_updating))
        viewModelScope.launch {
            try {
                val r = c.providerRepository.syncNow(id) { show(it) }
                if (r.channelsChanged) c.epgMatcher.rematch(id) // no channel changed: nothing new to match
                if (settings.value.epgUpdateOnPlaylistChange) EpgRefreshWorker.runNow(getApplication())
                show(r.summary())
            } catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                show(str(R.string.set_b_update_failed, e.message ?: e::class.simpleName ?: ""))
            } finally {
                updating.remove(id)
                if (again.remove(id)) updatePlaylist(id)
            }
        }
    }

    /** What Update All Now is doing, for its row; null when idle. */
    val updateAllStatus = MutableStateFlow<String?>(null)

    /** Saves a backup (lists and settings, never logins) in the app's own folder, keeps the last five, then updates every playlist that is on. */
    fun updateAll() {
        if (updateAllStatus.value != null) return
        updateAllStatus.value = str(R.string.set_b_saving)
        viewModelScope.launch {
            val msg = try {
                val dir = (getApplication<Application>().getExternalFilesDir("backups") ?: java.io.File(getApplication<Application>().filesDir, "backups")).apply { mkdirs() }
                val file = java.io.File(dir, dev.blune.tellie.data.backup.safetyBackupName(java.time.LocalDateTime.now()))
                kotlinx.coroutines.withContext(Dispatchers.IO) { file.writeText(kotlinx.coroutines.withContext(Dispatchers.Default) { encodeBackup(c.backup.create()) }); dev.blune.tellie.data.backup.pruneSafetyBackups(dir) }
                str(R.string.set_a_update_all_done, file.path)
            } catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                str(R.string.set_a_update_all_nobackup, e.message ?: e::class.simpleName ?: "")
            }
            updateAllStatus.value = msg
            providers.value.filter { it.enabled }.forEach { updatePlaylist(it.id) }
            kotlinx.coroutines.delay(8_000); updateAllStatus.value = null
        }
    }

    // --- Channels & categories ---

    val providerId: StateFlow<Long?> = c.providerRepository.activeProviderId
        .stateIn(viewModelScope, SharingStarted.Eagerly, null)
    private fun <T> perProvider(empty: T, f: (Long) -> Flow<T>): StateFlow<T> =
        providerId.flatMapLatest { it?.let(f) ?: flowOf(empty) }.stateIn(viewModelScope, SharingStarted.Eagerly, empty)
    private fun launchFor(block: suspend (Long) -> Unit) {
        viewModelScope.launch { block(providerId.filterNotNull().first()) }
    }

    val categoryKind = MutableStateFlow(Kind.LIVE)

    val categoryRows: StateFlow<List<CategoryRow>> = perProvider(emptyList()) { p ->
        categoryKind.flatMapLatest { k ->
            val counts: Flow<List<CategoryCount>> = when (k) {
                Kind.LIVE -> c.db.channelDao().observeCounts(p)
                Kind.MOVIE -> c.db.movieDao().observeCounts(p)
                Kind.SERIES -> c.db.seriesDao().observeCounts(p)
            }
            val strip = c.db.providerDao().observe(p).map { parseStripList(it?.categoryStrip.orEmpty()) }
            combine(c.db.categoryDao().observeAll(p, k), counts, strip) { cats, n, s ->
                val byId = n.associate { it.categoryId to it.n }
                cats.map { CategoryRow(it.cleaned(s), byId[it.id] ?: 0) }
            }
        }
    }

    fun setHidden(cat: CategoryEntity, hidden: Boolean) { viewModelScope.launch { c.db.categoryDao().setHidden(cat.id, hidden) } }
    fun channelsIn(categoryId: Long) = c.db.channelDao().observeAllByCategory(categoryId)
    fun mergeCounts(categoryId: Long) = c.db.channelDao().observeMergeCounts(categoryId).map { l -> l.associate { it.id to it.n } }
    suspend fun mergedMembers(head: dev.blune.tellie.data.db.ChannelEntity) = dev.blune.tellie.data.repo.ChannelMerge.members(c.db.channelDao(), head)
    suspend fun setMerged(member: dev.blune.tellie.data.db.ChannelEntity, head: dev.blune.tellie.data.db.ChannelEntity, on: Boolean) =
        if (on) dev.blune.tellie.data.repo.ChannelMerge.merge(c.db, member, head) else dev.blune.tellie.data.repo.ChannelMerge.unmergeOne(c.db, member)
    fun setChannelsHidden(ids: List<Long>, hidden: Boolean) { viewModelScope.launch { c.db.channelDao().setHiddenForIds(ids, hidden) } }
    fun setAllHidden(hidden: Boolean) = launchFor { c.db.categoryDao().setHiddenForKind(it, categoryKind.value, hidden) }
    // One move at a time: quick presses each read the order the last one wrote.
    private val moveLock = kotlinx.coroutines.sync.Mutex()
    fun move(cat: CategoryEntity, delta: Int) = launchFor { p -> moveLock.withLock { categoryRepo.move(p, cat.kind, cat.id, delta) } }
    // --- Sort by (issue #9), as the guide's long-press menu ---
    private fun strip() = dev.blune.tellie.data.catalogue.channelStrip(nameStrip.value, settings.value.removeNameSymbols)
    fun sortOf(e: dev.blune.tellie.data.repo.RailEntry): Flow<dev.blune.tellie.data.db.SortBy> =
        providerId.filterNotNull().flatMapLatest { dev.blune.tellie.data.repo.ChannelSort.observe(c.db, c.settings, it, e) }
    /** [list] in [e]'s Sort by order, as the guide shows it. */
    fun sorted(list: List<dev.blune.tellie.data.db.ChannelEntity>, by: dev.blune.tellie.data.db.SortBy) = dev.blune.tellie.data.repo.ChannelSort.sorted(list, by, strip())
    fun setSort(e: dev.blune.tellie.data.repo.RailEntry, by: dev.blune.tellie.data.db.SortBy) =
        launchFor { p -> moveLock.withLock { dev.blune.tellie.data.repo.ChannelSort.set(c.db, c.settings, p, e, by, strip()) } }
    fun sortOnce(e: dev.blune.tellie.data.repo.RailEntry) =
        launchFor { p -> moveLock.withLock { dev.blune.tellie.data.repo.ChannelSort.sortOnce(c.db, c.settings, p, e, strip()) } }

    fun moveChannel(ch: dev.blune.tellie.data.db.ChannelEntity, delta: Int) {
        val cat = ch.categoryId ?: return
        viewModelScope.launch { moveLock.withLock { categoryRepo.moveChannel(cat, ch.id, delta) } }
    }

    /** Languages A–Z ("Other" last), each with its countries; a country is shown when any of its categories is. */
    val languages: StateFlow<List<LanguageRow>> = perProvider(emptyList()) { p ->
        c.db.categoryDao().observeAllKinds(p).map { cats ->
            cats.groupBy { it.country }
                .map { (code, list) -> CountryRow(code, countryLabel(code), list.any { !it.hidden }) }
                .groupBy { languageOf(it.country) }
                .map { (lang, list) -> LanguageRow(lang, list.sortedBy { it.label }) }
                .sortedWith(compareBy({ it.language == "Other" }, { it.language }))
        }
    }

    val tvLanguage: String = tvLanguage()

    /** On: show only the TV's language (and categories with none detected); new categories at sync follow it. Off: show all. */
    fun setMatchTvLanguage(on: Boolean) = launchFor { p ->
        c.settings.update { it.copy(matchTvLanguage = on) }
        categoryRepo.matchLanguage(p, if (on) tvLanguage else null)
    }

    fun setCountriesShown(countries: List<String?>, shown: Boolean) = launchFor { p ->
        val dao = c.db.categoryDao()
        countries.filterNotNull().takeIf { it.isNotEmpty() }?.let { dao.setHiddenForCountries(p, it, !shown) }
        if (null in countries) dao.setHiddenForNoCountry(p, !shown)
    }

    val nameStrip: StateFlow<String> = perProvider("") { p -> c.db.providerDao().observe(p).map { it?.nameStrip.orEmpty() } }

    private var logoMatch: kotlinx.coroutines.Job? = null
    /** True while open-source logos are being matched (spinner on the Channel logos rows). */
    val logoMatching = MutableStateFlow(false)
    fun setLogoOrder(order: List<LogoKind>) {
        val had = LogoKind.OPEN_SOURCE in settings.value.logoOrder
        update { it.copy(logoOrder = order) }
        // builtinLogo doesn't depend on the order: match only when open-source logos are newly in use.
        if (LogoKind.OPEN_SOURCE in order && !had && logoMatch?.isActive != true) matchLogos()
    }

    fun setOpenLogos(on: Boolean) = settings.value.logoOrder.let { o ->
        setLogoOrder(if (on) (o + LogoKind.OPEN_SOURCE).distinct() else (o - LogoKind.OPEN_SOURCE).ifEmpty { listOf(LogoKind.PLAYLIST) })
    }

    /** Null = Automatic; switching Automatic off starts from what it covered. */
    fun setLogoCountries(change: (Set<String>) -> Set<String>?) {
        viewModelScope.launch {
            val now = c.logos.folders()
            c.settings.update { it.copy(logoCountries = change(it.logoCountries ?: now)) }
            matchLogos(wait = 1_500) // several in a row are one download and one match
        }
    }

    private fun matchLogos(wait: Long = 0) {
        logoMatch?.cancel()
        logoMatch = viewModelScope.launch {
            logoMatching.value = true
            try {
                kotlinx.coroutines.delay(wait)
                val active = providerId.filterNotNull().first()
                c.db.providerDao().ids().sortedBy { it != active }.forEach { c.logos.refreshBuiltin(it) }
            } finally { if (logoMatch == kotlinx.coroutines.currentCoroutineContext()[kotlinx.coroutines.Job]) logoMatching.value = false }
        }
    }

    /** The folders in use and how many logos each list downloaded so far has. */
    data class OpenLogos(val folders: Set<String>, val counts: Map<String, Int>)
    val openLogos: StateFlow<OpenLogos?> by lazy {
        combine(c.settings.settings.map { it.logoCountries }.distinctUntilChanged(), logoMatching) { _, _ -> OpenLogos(c.logos.folders(), c.logos.counts()) }
            .stateIn(viewModelScope, SharingStarted.Lazily, null)
    }

    // Logo pack (Task 21)
    val packCount: StateFlow<Int> by lazy { perProvider(0) { c.logoPack.observeCount(it) } }
    val packStatus = MutableStateFlow<String?>(null)
    val zipFiles = MutableStateFlow<List<SharedFile>>(emptyList())
    fun refreshZips() { viewModelScope.launch { zipFiles.value = listSharedFiles(getApplication(), setOf("zip")) } }
    fun importPack(uri: Uri, name: String?) = launchFor { p ->
        if (packStatus.value == str(R.string.set_b_importing)) return@launchFor  // a second OK while one runs
        if (name?.endsWith(".zip", ignoreCase = true) != true) { packStatus.value = str(R.string.set_b_not_zip); return@launchFor }
        packStatus.value = str(R.string.set_b_importing)
        packStatus.value = try {
            val r = c.logoPack.import(p) { getApplication<Application>().contentResolver.openInputStream(uri) ?: throw PackException(str(R.string.set_b_zip_unreadable)) }
            str(R.string.set_b_logo_matched, r.matched, r.images)
        } catch (e: PackException) {
            if (e.res != 0) str(e.res) else e.message
        } catch (e: java.io.IOException) {
            str(R.string.set_b_zip_unreadable)
        }
    }
    fun removePack() = launchFor { c.logoPack.remove(it); packStatus.value = null }

    fun setNameStrip(s: String) = launchFor { c.db.providerDao().setNameStrip(it, s); remerge(listOf(it)) } // clean-up rules decide merges too

    /** Settings › Channels › Merge channels and its Merge options. Changing what decides a merge re-runs every playlist's. */
    val merging: StateFlow<Boolean> = dev.blune.tellie.data.repo.ChannelMerge.running.stateIn(viewModelScope, SharingStarted.Eagerly, false)
    fun setMergeChannels(on: Boolean) = remergeAfter { it.copy(mergeChannels = on) }
    fun setMergeAcross(on: Boolean) = remergeAfter { it.copy(mergeAcross = on) }
    fun setMergeBy(by: dev.blune.tellie.data.settings.MergeBy) = remergeAfter { it.copy(mergeBy = by) } // decides which row is kept
    /** Merge options › Playlists: one playlist's own switch. */
    fun setPlaylistMerge(id: Long, on: Boolean) = viewModelScope.launch {
        c.db.providerDao().setMergeOn(id, on)
        remerge(listOf(id))
    }
    private fun remergeAfter(f: (AppSettings) -> AppSettings) = viewModelScope.launch {
        c.settings.update(f)
        remerge(c.db.providerDao().ids())
    }
    private suspend fun remerge(ids: List<Long>) {
        val s = c.settings.settings.first()
        ids.forEach { dev.blune.tellie.data.repo.ChannelMerge.applyAuto(c.db, it, dev.blune.tellie.data.repo.MergeOptions(s.mergeChannels, s.mergeAcross, s.mergeBy == dev.blune.tellie.data.settings.MergeBy.RESOLUTION)) }
    }

    /** The clean-up text being typed (null when not editing), so the preview follows it before Save. */
    val stripDraft = MutableStateFlow<String?>(null)

    /** First 8 channels whose shown name the clean-up list changes, as before → after. */
    val stripPreview: StateFlow<List<Pair<String, String>>> = perProvider(emptyList()) { p ->
        val names = flow { emit(c.db.channelDao().byProvider(p).filter { it.customName == null }.map { it.name }) }
        combine(names, nameStrip, stripDraft) { all, saved, draft ->
            val s = draft ?: saved
            val strip = parseStripList(s)
            if (strip.isEmpty()) emptyList()
            else all.asSequence().map { it to displayName(it, null, strip) }.filter { it.first != it.second }.take(8).toList()
        }.flowOn(Dispatchers.Default)
    }

    // --- Category name clean-up (same rules and page as the channel one) ---

    val categoryStrip: StateFlow<String> = perProvider("") { p -> c.db.providerDao().observe(p).map { it?.categoryStrip.orEmpty() } }
    fun setCategoryStrip(s: String) = launchFor { c.db.providerDao().setCategoryStrip(it, s) }
    val categoryStripDraft = MutableStateFlow<String?>(null)

    /** First 8 category names (every kind) the clean-up list changes, as before → after. */
    val categoryStripPreview: StateFlow<List<Pair<String, String>>> = perProvider(emptyList()) { p ->
        val names = flow { emit(c.db.categoryDao().allKinds(p).map { it.name }.distinct()) }
        combine(names, categoryStrip, categoryStripDraft) { all, saved, draft ->
            val strip = parseStripList(draft ?: saved)
            if (strip.isEmpty()) emptyList()
            else all.asSequence().map { it to displayName(it, null, strip) }.filter { it.first != it.second }.take(8).toList()
        }.flowOn(Dispatchers.Default)
    }

    // With "in every playlist" on, all of them: each can be renamed, moved or deleted whichever playlist is in use.
    val groups: StateFlow<List<CustomGroupEntity>> = perProvider(emptyList()) { p ->
        c.settings.settings.map { it.globalGroups }.distinctUntilChanged().flatMapLatest { c.db.customGroupDao().listed(p, it) }
    }

    fun createGroup(name: String) = launchFor { c.db.customGroupDao().create(it, name.trim()) }
    fun renameGroup(g: CustomGroupEntity, name: String) { viewModelScope.launch { c.db.customGroupDao().rename(g.id, name.trim()) } }
    fun deleteGroup(g: CustomGroupEntity) { viewModelScope.launch { c.db.customGroupDao().delete(g.id) } }
    /** Saves your categories' order as shown (their sortOrder becomes the position). */
    fun saveGroupOrder(order: List<CustomGroupEntity>) {
        viewModelScope.launch { c.db.withTransaction { order.forEachIndexed { n, it -> c.db.customGroupDao().setSortOrder(it.id, n) } } }
    }

    /** Favourites (null) or one of your categories: its channels as shown, hidden ones left out. */
    private val favouriteChannels = perProvider(emptyList()) { c.db.channelDao().observeFavourites(it) }
    fun orderedChannels(groupId: Long?): kotlinx.coroutines.flow.Flow<List<dev.blune.tellie.data.db.ChannelEntity>> =
        if (groupId == null) favouriteChannels else c.db.customGroupDao().observeChannels(groupId)

    /** Saves the channel order as shown (sortOrder becomes the position). */
    fun saveChannelOrder(groupId: Long?, order: List<dev.blune.tellie.data.db.ChannelEntity>) {
        viewModelScope.launch { c.db.withTransaction { order.forEachIndexed { n, ch ->
            if (groupId == null) c.db.favouriteDao().setSortOrder(ch.providerId, Kind.LIVE, ch.id, n) else c.db.customGroupDao().setMemberOrder(groupId, ch.id, n)
        } } }
    }

    fun setGroupPlacement(g: CustomGroupEntity, p: dev.blune.tellie.data.db.GroupPlacement) {
        viewModelScope.launch { c.db.customGroupDao().setPlacement(g.id, p) }
    }

    // --- Backup & restore (spec §7–8) ---

    val backupStatus = MutableStateFlow<String?>(null)
    val backupFiles = MutableStateFlow<List<SharedFile>>(emptyList())
    /** The chosen backup, decoded, while logins are asked for; null otherwise. */
    val pendingRestore = MutableStateFlow<Backup?>(null)
    val restoreRunning = MutableStateFlow(false)

    fun backUpNow(includeLogins: Boolean = false) {
        if (restoreRunning.value) return
        backupStatus.value = str(R.string.set_b_saving)
        viewModelScope.launch {
            backupStatus.value = try { writeBackup(getApplication(), kotlinx.coroutines.withContext(Dispatchers.Default) { encodeBackup(c.backup.create(includeLogins)) }, settings.value.backupFolder, c.smbSettings(settings.value)) }
            catch (e: Exception) { str(R.string.set_b_backup_save_failed, e.message ?: e::class.simpleName ?: "") }
        }
    }

    fun refreshBackups() {
        viewModelScope.launch {
            backupFiles.value = try { listBackups(getApplication(), settings.value.backupFolder, c.smbSettings(settings.value)) }
            catch (e: Exception) { // the share could not be read: say why, and still list what is on the box
                backupStatus.value = e.message ?: e::class.simpleName
                listBackups(getApplication())
            }
        }
    }
    fun setBackupFolder(path: String?) = update { it.copy(backupFolder = path) }

    /** An unreadable or newer file only shows its message; nothing changes. */
    fun openBackup(f: SharedFile) {
        viewModelScope.launch {
            try {
                val text = readBackup(getApplication(), f.uri, c.smbSettings(settings.value))
                val backup = kotlinx.coroutines.withContext(Dispatchers.Default) { decodeBackup(text) }
                restoreLogins.clear()
                pendingRestore.value = backup
                backupStatus.value = null
            } catch (e: BackupException) {
                backupStatus.value = e.localized(getApplication())
            } catch (e: java.io.IOException) {
                backupStatus.value = str(R.string.set_b_backup_unreadable)
            }
        }
    }

    /** Already on this box with a login: restore keeps that login instead of asking again. */
    fun hasSavedLogin(p: BPlaylist) = providers.value.any {
        it.type.name == p.type && when (it.type) {
            dev.blune.tellie.data.db.ProviderType.XTREAM, dev.blune.tellie.data.db.ProviderType.STALKER -> it.url == p.url && !it.username.isNullOrBlank()
            dev.blune.tellie.data.db.ProviderType.M3U -> dev.blune.tellie.data.security.m3uBackupUrl(it.url) == p.url // same playlist, login in its address
            dev.blune.tellie.data.db.ProviderType.PLEX, dev.blune.tellie.data.db.ProviderType.JELLYFIN, dev.blune.tellie.data.db.ProviderType.STREMIO, dev.blune.tellie.data.db.ProviderType.EMBY, dev.blune.tellie.data.db.ProviderType.SMB, dev.blune.tellie.data.db.ProviderType.DISPATCHARR -> it.url == p.url && !it.password.isNullOrBlank()
        }
    }

    fun restoreMessage(e: Exception) = (e as? BackupException)?.localized(getApplication()) ?: e.message ?: e::class.simpleName.orEmpty()

    /** Typed so far, by playlist index: kept when a restore fails or is cancelled, so it isn't typed again. Memory only. */
    val restoreLogins = androidx.compose.runtime.mutableStateMapOf<Int, Pair<String, String>>()

    fun cancelRestore() { if (!restoreRunning.value) { pendingRestore.value = null; restoreLogins.clear() } }

    /** [logins] by playlist index; a playlist that needs a login and has none here was skipped by the user. */
    fun restore(b: Backup, logins: Map<Int, Pair<String, String>>) {
        if (restoreRunning.value) return
        restoreRunning.value = true
        viewModelScope.launch {
          try {
            // A backup can bring looser parental controls with it.
            if (c.settings.settings.first().let { it.parentalOn && it.parentalPin != null } && !c.parental.askPin()) return@launch
            val r = c.backup.restore(b, logins, ::hasSavedLogin, ::restoreMessage, onPlaylist = { backupStatus.value = str(R.string.set_b_restoring, it.name) },
                onProgress = { pl, step -> backupStatus.value = str(R.string.set_b_playlist_progress, pl.name, step) }, after = { c.epgMatcher.rematch(it) })
            EpgRefreshWorker.runNow(getApplication())
            backupStatus.value = if (r.failed.isEmpty()) str(R.string.set_b_restored, r.applied, r.skipped)
                else str(R.string.set_b_restored_failed, r.applied, r.skipped, r.failed.joinToString())
            pendingRestore.value = null
          } catch (e: Exception) {
            if (e is kotlinx.coroutines.CancellationException) throw e
            backupStatus.value = str(R.string.set_b_restore_failed, e.message ?: e::class.simpleName ?: "")
          } finally {
            restoreRunning.value = false // else Restore stays blocked until the app restarts
          }
        }
    }
}
