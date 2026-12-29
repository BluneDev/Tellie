package dev.blune.tellie

import android.content.Context
import kotlinx.coroutines.launch
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.update
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.preferencesDataStoreFile
import kotlinx.serialization.json.Json
import okhttp3.OkHttpClient
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.epg.EpgImporter
import dev.blune.tellie.data.epg.EpgMatcher
import dev.blune.tellie.data.epg.EpgShareSources
import dev.blune.tellie.data.epg.XmltvParser
import dev.blune.tellie.data.repo.CatalogueSync
import dev.blune.tellie.data.catalogue.tvLanguage
import dev.blune.tellie.data.catalogue.countriesOfLanguage
import kotlinx.coroutines.flow.first
import dev.blune.tellie.data.repo.ProviderRepository
import dev.blune.tellie.data.logos.LogoRepository
import dev.blune.tellie.data.logos.LogoPackRepository
import dev.blune.tellie.data.settings.LogoKind
import dev.blune.tellie.data.settings.SettingsRepository
import dev.blune.tellie.data.source.M3uSource
import dev.blune.tellie.data.source.PlaylistSource
import dev.blune.tellie.data.source.XtreamSource
import dev.blune.tellie.data.source.xtreamJson
import dev.blune.tellie.player.PlayerManager
import java.util.concurrent.TimeUnit

/** Manual dependency wiring. */
class AppContainer(context: Context) {
    val appContext: Context = context.applicationContext
    val db: AppDatabase by lazy { AppDatabase.create(appContext) }
    val http: OkHttpClient by lazy {
        dev.blune.tellie.data.net.CertificateTrust.apply(OkHttpClient.Builder())
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(60, TimeUnit.SECONDS)
            .build()
    }
    val json: Json = xtreamJson()
    val onlineSubtitles by lazy { dev.blune.tellie.data.source.OnlineSubtitles(http, appContext.cacheDir) }
    val prefs: DataStore<Preferences> by lazy {
        PreferenceDataStoreFactory.create { appContext.preferencesDataStoreFile("settings") }
    }

    /** A fresh source per call: M3U caches its parse per instance, i.e. per sync. */
    fun sourceFor(p: ProviderEntity): PlaylistSource = allowCertificate(p).let { when (p.type) {
        ProviderType.XTREAM -> XtreamSource(
            p.url, p.username.orEmpty(), p.password.orEmpty(), p.streamFormat, http, json, p.userAgent,
        )
        ProviderType.M3U -> M3uSource(p.url, p.epgOverrideUrls, http, p.userAgent)
        ProviderType.DISPATCHARR -> dev.blune.tellie.data.source.DispatcharrSource(p.url, http, p.userAgent)
        ProviderType.STALKER -> dev.blune.tellie.data.source.StalkerSource(p.id, stalkerLinks.client(p))
        ProviderType.PLEX -> dev.blune.tellie.data.source.PlexSource(p.url, p.password.orEmpty(), plexClientId,
            p.skipLibraries.split(',').filter { it.isNotEmpty() }.toSet(), http, json)
        ProviderType.JELLYFIN, ProviderType.EMBY -> dev.blune.tellie.data.source.JellyfinSource(p.url, p.password.orEmpty(), p.username.orEmpty(), jellyfinHeader,
            p.skipLibraries.split(',').filter { it.isNotEmpty() }.toSet(), http, json, emby = p.type == ProviderType.EMBY)
        ProviderType.SMB -> dev.blune.tellie.data.source.parseShareAddress(p.url).let { a ->
            dev.blune.tellie.data.source.SmbSource(dev.blune.tellie.recording.SmbSettings(a?.first.orEmpty(), a?.second.orEmpty(), a?.third.orEmpty(), p.username.orEmpty(), p.password.orEmpty()),
                p.name, p.skipLibraries.split(',').filter { it.isNotEmpty() }.toSet())
        }
        ProviderType.STREMIO -> dev.blune.tellie.data.source.StremioSource(p.password.orEmpty(), p.skipLibraries.split(',').filter { it.isNotEmpty() }.toSet(), stremioAuth, http, json)
    } }

    /** Ahead of loading [p]: its hosts are accepted at once, the database not having said so yet. */
    private fun allowCertificate(p: ProviderEntity) {
        if (p.allowSelfSigned) dev.blune.tellie.data.net.CertificateTrust.add(p.epgOverrideUrls + p.url)
    }

    /** Plex's X-Plex-Client-Identifier: this install's Android id (stable, needs no storage). */
    val plexClientId: String by lazy {
        android.provider.Settings.Secure.getString(appContext.contentResolver, android.provider.Settings.Secure.ANDROID_ID) ?: "tellie-tv"
    }
    val plexAuth by lazy { dev.blune.tellie.data.source.PlexAuth(http, json, plexClientId, "Tellie") }
    /** Jellyfin's Authorization header without the token; the same device id as Plex. */
    val jellyfinHeader by lazy { dev.blune.tellie.data.source.jellyfinAuthHeader(android.os.Build.MODEL ?: "Android TV", plexClientId, dev.blune.tellie.BuildConfig.VERSION_NAME) }
    val stremioAuth by lazy { dev.blune.tellie.data.source.StremioAuth(http, json) }
    val jellyfinAuth by lazy { dev.blune.tellie.data.source.JellyfinAuth(http, json, jellyfinHeader) }
    val embyAuth by lazy { dev.blune.tellie.data.source.JellyfinAuth(http, json, jellyfinHeader, emby = true) }

    /** Portal sessions per playlist, shared by sync, playback and recording. */
    val stalkerLinks by lazy { dev.blune.tellie.data.source.StalkerLinks(http) { db.providerDao().get(it) } }

    val catalogueSync: CatalogueSync by lazy {
        CatalogueSync(db, keepLanguage = { if (settings.settings.first().matchTvLanguage) tvLanguage() else null },
            mergeOptions = { with(settings.settings.first()) { dev.blune.tellie.data.repo.MergeOptions(mergeChannels, mergeAcross, mergeBy == dev.blune.tellie.data.settings.MergeBy.RESOLUTION) } })
    }
    val providerRepository: ProviderRepository by lazy {
        // Logo matching runs after the sync result is shown, and one step failing doesn't skip the others.
        ProviderRepository(db, catalogueSync, ::sourceFor, prefs, afterSync = { id ->
            background.launch {
                fun failed(what: String, e: Exception) = android.util.Log.w("AppContainer", "$what after sync failed: $e")
                try { logoPack.rematch(id) } catch (e: Exception) { if (e is kotlinx.coroutines.CancellationException) throw e; failed("pack rematch", e) }
                try { if (LogoKind.OPEN_SOURCE in settings.settings.first().logoOrder) logos.refreshBuiltin(id) } catch (e: Exception) {
                    if (e is kotlinx.coroutines.CancellationException) throw e; failed("tv-logos match", e)
                }
                try { logos.pruneCustom() } catch (e: Exception) { if (e is kotlinx.coroutines.CancellationException) throw e; failed("logo clean-up", e) }
            }
        })
    }
    /** App-lifetime work that must not hold up the caller (logo matching after a sync). */
    val background = kotlinx.coroutines.CoroutineScope(kotlinx.coroutines.SupervisorJob() + kotlinx.coroutines.Dispatchers.Default)
    /** tv-logos list, packs in `<providerId>/` and hand-picked logos in `custom/` share this folder. */
    private val logoDir by lazy { java.io.File(appContext.filesDir, "logos") }
    val logos: LogoRepository by lazy { LogoRepository(db, http, logoDir, tvCountry = { dev.blune.tellie.data.catalogue.tvCountry() }, chosen = { settings.settings.first().logoCountries }) }
    val logoPack: LogoPackRepository by lazy { LogoPackRepository(db, logoDir) }
    val settings: SettingsRepository by lazy { SettingsRepository(prefs) }
    val parental by lazy { dev.blune.tellie.data.parental.ParentalGate(settings) }
    val tmdb by lazy { dev.blune.tellie.data.tmdb.TmdbRepository(db, settings, http, background) }
    val epgImporter: EpgImporter by lazy { EpgImporter(db, http, XmltvParser()) }
    val epgMatcher: EpgMatcher by lazy { EpgMatcher(db, settings = { settings.settings.first() }, ownUrls = { providerRepository.playlistGuideUrls(it) }) }
    val epgShare: EpgShareSources by lazy {
        // The TV language's countries (user, 2026-11-11): English → UK, US, CA, AU, IE, NZ (~22 MB), not every shown country (~32 MB).
        EpgShareSources(db, countries = { countriesOfLanguage(tvLanguage()) }) { url ->
            kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
                dev.blune.tellie.data.epg.retryNetwork(url) {
                    http.newCall(okhttp3.Request.Builder().url(url).build()).execute().use { r ->
                        if (!r.isSuccessful) throw java.io.IOException("epgshare01: HTTP ${r.code}")
                        r.body!!.string()
                    }
                }
            }
        }
    }

    val backup: dev.blune.tellie.data.backup.BackupRepository by lazy {
        dev.blune.tellie.data.backup.BackupRepository(db, settings, providerRepository)
    }

    val sync: dev.blune.tellie.data.sync.SyncManager by lazy {
        dev.blune.tellie.data.sync.SyncManager(appContext, prefs, backup, afterMirror = { r ->
            // New playlists get matched by the guide import; the rest only when the matcher's inputs changed.
            if (r.added.isNotEmpty()) dev.blune.tellie.work.EpgRefreshWorker.runNow(appContext)
            else if (r.guideChanged) db.providerDao().ids().forEach { epgMatcher.rematch(it) }
        }, background)
    }

    val updater: dev.blune.tellie.data.update.Updater by lazy { dev.blune.tellie.data.update.Updater(appContext, http, json, prefs) {
        // #195: a backup before each in-app update; null with no playlists (nothing to save).
        if (db.providerDao().all().isEmpty()) null
        else dev.blune.tellie.data.backup.writeBackup(appContext, kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.Default) {
            dev.blune.tellie.data.backup.encodeBackup(backup.create()) }, settings.settings.first().backupFolder)
    } }

    val search: dev.blune.tellie.data.search.SearchRepository by lazy { dev.blune.tellie.data.search.SearchRepository(db) }
    // After `settings` and `search` above: a property declared below an init block is still null when its coroutines start (a crash at first launch).
    init {
        // The hosts whose own certificates are accepted: those of the playlists that say so.
        background.launch {
            db.providerDao().observeAll().map { all -> all.filter { it.allowSelfSigned }.flatMap { it.epgOverrideUrls + it.url } }.distinctUntilChanged()
                .collect { dev.blune.tellie.data.net.CertificateTrust.set(it) }
        }
        // Hide Adult Content: the lists and search read it from here; search runs its query again when it changes.
        background.launch { settings.settings.map { it.hideAdult }.distinctUntilChanged().collect { dev.blune.tellie.data.parental.AdultFilter.hide.value = it; search.version.update { v -> v + 1 } } }
        background.launch {
            settings.settings.collect {
                dev.blune.tellie.player.SkipStep.ms = it.skipSeconds * 1000L
                dev.blune.tellie.player.SkipStep.catchUpMs = (if (it.skipSecondsCatchUp > 0) it.skipSecondsCatchUp else it.skipSeconds) * 1000L
                dev.blune.tellie.player.SkipStep.liveMs = it.skipSecondsLive * 1000L
                dev.blune.tellie.player.SkipStep.ffSkips = it.liveFfSkips
            }
        }
    }

    private val player = lazy {
        PlayerManager(appContext).also { p ->
            // Live pause files a killed app left behind.
            java.io.File(appContext.cacheDir, "timeshift").listFiles()?.let { old -> Thread { old.forEach { it.deleteRecursively() } }.start() }
            p.guard = { retry -> recordings.blocksWatching { main.post(retry) } }
            p.resolveLink = stalkerLinks::resolve
            p.smbSettings = { smbSettings(kotlinx.coroutines.runBlocking { settings.settings.first() }) } // on the player's loader thread
        }
    }
    /** First access must be on the main thread. */
    val playerManager: PlayerManager by player
    /** The player, if anything has asked for it yet. */
    val playerIfMade: PlayerManager? get() = if (player.isInitialized()) player.value else null
    /** First access on the main thread, like the player (first played movie or episode). */
    val watchProgress by lazy { dev.blune.tellie.player.WatchProgress(playerManager, db.progressDao(), background,
        report = { providerRepository.reportProgress(it) }, left = { sync.shareHistoryNow() }) }

    /** Catch-up links for [start]–[stop] on [ch], best first (empty = none). M3U uses the channel's catchup-source; Xtream (or an M3U
     *  marked xc) asks in the server's time zone (the TV's when it doesn't say), on the panel's own clock. Its archive is indexed by its
     *  own guide, so when that guide needs an offset (-60: an hour ahead, a UK provider 7 Dec), the programme is asked for at its time
     *  on that guide; otherwise catch-up played the hour before. */
    suspend fun catchUpLinks(prov: ProviderEntity, channel: dev.blune.tellie.data.db.ChannelEntity, start: Long, stop: Long): List<String> {
        val ch = db.channelDao().catchUpSource(channel) // a merged channel's catch-up may be a copy's
        if (prov.type == dev.blune.tellie.data.db.ProviderType.M3U) {
            val own = prov.catchUpOffsetMinutes * 60_000L
            dev.blune.tellie.data.source.m3uCatchUpUrl(ch.streamUrl, ch.catchupSource, start + own, stop + own, System.currentTimeMillis())?.let { return listOf(it) }
            if (ch.catchupSource?.substringBefore('|') != "xc") return emptyList()
        }
        val zone = (sourceFor(prov) as? XtreamSource)?.serverTimeZone() ?: java.util.TimeZone.getDefault()
        val shift = (prov.catchUpOffsetMinutes - (db.epgDao().sources(prov.id).firstOrNull { it.origin == dev.blune.tellie.data.db.ORIGIN_PLAYLIST }?.offsetMinutes ?: 0)) * 60_000L
        if (shift != 0L) android.util.Log.i("CatchUp", "on the panel's clock: ${shift / 60_000} min")
        return dev.blune.tellie.data.source.catchUpUrls(ch.streamUrl, start + shift, stop + shift, zone)
    }

    /** #67: keeps the TV home screen's Play Next row up to date; started on first use. */
    val watchNext by lazy { dev.blune.tellie.home.WatchNext(appContext, db, settings.settings, providerRepository.activeProviderId).also { it.start(background) } }

    /** The player is showing a provider stream (read from any thread; false before the player exists). */
    fun isWatching(): Boolean = player.isInitialized() && playerManager.playingUrl.value?.let { !dev.blune.tellie.recording.isRecordingLocation(it) } == true

    private val main = android.os.Handler(android.os.Looper.getMainLooper())
    /** Last known stream limit per playlist (Xtream max_connections), for the player guard. */
    private val limits = java.util.concurrent.ConcurrentHashMap<Long, Int>()
    @Volatile private var activeId: Long? = null

    val recordingScheduler: dev.blune.tellie.recording.RecordingScheduler by lazy {
        dev.blune.tellie.recording.RecordingScheduler(appContext, db.recordingDao(), startNow = { recordings.onStart(it) }) // through the gate, as the alarm would
    }

    fun dispatcharrApi(p: ProviderEntity) = dev.blune.tellie.data.source.DispatcharrApi(p.url, p.password.orEmpty(), http, json)
    /** Recordings of Dispatcharr playlists that have an API key. */
    val serverRecorder by lazy { dev.blune.tellie.recording.ServerRecorder(db, ::dispatcharrApi) }

    val recordings: dev.blune.tellie.recording.RecordingRepository by lazy {
        background.launch {
            db.providerDao().all().forEach { p -> p.maxConnections?.let { limits[p.id] = it } }
            providerRepository.activeProviderId.collect { activeId = it }
        }
        dev.blune.tellie.recording.RecordingRepository(
            db, settings = { settings.settings.first() }, arm = recordingScheduler::arm, disarm = recordingScheduler::cancel,
            limitOf = ::refreshLimit, storedLimit = { limits[it] }, activeProviderId = { activeId },
            startService = { dev.blune.tellie.recording.RecordingService.start(appContext, it) },
            stopService = { dev.blune.tellie.recording.RecordingService.stop(appContext, it) },
            stopPlayer = { main.post { if (player.isInitialized()) playerManager.stop() } },
            watching = ::isWatching, scope = background, server = serverRecorder,
        ).also { repo ->
            repo.onCancelled = { r ->
                val id = r.channelId
                val start = r.programmeStart
                if (id != null && start != null) settings.update { s ->
                    if (s.recordingRules.isEmpty()) s else s.copy(recordingSkips = s.recordingSkips.filterTo(HashSet()) { (it.substringAfter('@').toLongOrNull() ?: 0L) > System.currentTimeMillis() } +
                        dev.blune.tellie.recording.programmeKey(id, start))
                }
            }
        }
    }

    /** Xtream: asks the provider for the login's stream limit and keeps it; falls back to the last known one. */
    private suspend fun refreshLimit(providerId: Long): Int? {
        val p = db.providerDao().get(providerId) ?: return null
        val source = sourceFor(p) as? XtreamSource ?: return null
        val fresh = source.maxConnections()
        if (fresh != null && fresh != p.maxConnections) db.providerDao().setMaxConnections(providerId, fresh)
        return (fresh ?: p.maxConnections)?.also { limits[providerId] = it }
    }

    /** Where Save to points now; null = USB chosen but no drive is plugged in. */
    fun recordingStore(s: dev.blune.tellie.data.settings.AppSettings): dev.blune.tellie.recording.RecordingStore? = when (s.recordTo) {
        dev.blune.tellie.recording.RecStorage.INTERNAL -> dev.blune.tellie.recording.FileStore(s.recordTo, dev.blune.tellie.recording.internalDir(appContext))
        dev.blune.tellie.recording.RecStorage.USB -> dev.blune.tellie.recording.usbDirs(appContext)
            .let { dirs -> dirs.firstOrNull { it.path == s.recordUsbPath } ?: dirs.firstOrNull() }
            ?.let { dev.blune.tellie.recording.FileStore(s.recordTo, it) }
        dev.blune.tellie.recording.RecStorage.SMB -> dev.blune.tellie.recording.SmbStore(smbSettings(s))
    }

    /** Removes a recording's file wherever it is (box, USB drive or network share). */
    suspend fun deleteRecordingFile(r: dev.blune.tellie.recording.RecordingEntity) = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
        val loc = r.location ?: return@withContext
        if (loc.startsWith("smb://")) dev.blune.tellie.recording.SmbStore(smbSettings(settings.settings.first())).delete(loc) else java.io.File(loc).delete()
    }

    fun smbSettings(s: dev.blune.tellie.data.settings.AppSettings) =
        dev.blune.tellie.recording.SmbSettings(s.smbServer.trim(), s.smbShare.trim(), s.smbFolder.trim(), s.smbUser.trim(), s.smbPassword)
}
