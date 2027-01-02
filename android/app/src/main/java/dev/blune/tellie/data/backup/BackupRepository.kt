package dev.blune.tellie.data.backup

import dev.blune.tellie.data.repo.SyncStage
import dev.blune.tellie.data.security.Login
import dev.blune.tellie.data.security.m3uBackupUrl
import dev.blune.tellie.data.security.m3uLogin
import dev.blune.tellie.data.security.withLogin

import androidx.room.withTransaction
import kotlinx.coroutines.flow.first
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.EpgLinkEntity
import dev.blune.tellie.data.db.EpgSourceEntity
import dev.blune.tellie.data.db.FavouriteEntity
import dev.blune.tellie.data.db.ORIGIN_PLAYLIST
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.StreamFormat
import dev.blune.tellie.data.repo.ProviderRepository
import dev.blune.tellie.data.settings.SettingsRepository

/** [applied]/[skipped] count categories, group members and favourites; skipped = remoteId no longer in the playlist. */
data class RestoreResult(val applied: Int, val skipped: Int)

/** [failed]: playlists not restored, each with why. */
class BackupResult(val applied: Int, val skipped: Int, val failed: List<String>)

/**
 * [added]: new playlists' ids (they need a guide import); [failed]: playlists that couldn't be downloaded, with why;
 * [guideChanged]: something the guide matcher reads changed, so channels need rematching.
 */
/** [held]: the playlists here that the master has given, to hand back to the next [BackupRepository.mirror]. */
data class MirrorResult(val added: List<Long>, val failed: List<String>, val guideChanged: Boolean, val held: Set<Long> = emptySet())

class BackupRepository(
    private val db: AppDatabase,
    private val settings: SettingsRepository,
    private val providers: ProviderRepository,
) {
    suspend fun create(includeLogins: Boolean = false): Backup {
        // shortcut: media servers (Plex, Jellyfin) aren't in file backups (they have no form to ask for a login); add them again after a restore.
        val providers = db.providerDao().all().filter { !it.type.mediaServer }
        val playlists = providers.map { p ->
            val login = if (includeLogins) loginFor(p) else null
            export(p).copy(username = login?.username?.takeIf { it.isNotEmpty() }, password = login?.password?.takeIf { it.isNotEmpty() })
        }
        return Backup(playlists = withOthers(providers, playlists), settings = BSettings.of(settings.settings.first()))
    }

    /** Other playlists' channels in a category, filled in once every playlist is there: each is named as this backup has that playlist. */
    private suspend fun withOthers(providers: List<ProviderEntity>, playlists: List<BPlaylist>): List<BPlaylist> {
        val index = providers.indices.associateBy { providers[it].id }
        return providers.mapIndexed { i, p ->
            val ids = db.customGroupDao().observe(p.id).first().map { it.id }
            playlists[i].copy(groups = playlists[i].groups.zip(ids) { g, gid ->
                val members = db.customGroupDao().members(gid).filter { it.providerId in index }
                g.copy(others = members.withIndex().filter { it.value.providerId != p.id }.map { (at, m) ->
                    val j = index.getValue(m.providerId)
                    val login = providers[j].takeIf { it.type == ProviderType.M3U }?.let { m3uLogin(it.url) }
                    BOtherChannel(at, playlists[j].type, playlists[j].url, playlists[j].name, dev.blune.tellie.data.security.hideLogin(m.remoteId, login))
                })
            })
        }
    }

    /**
     * Once every playlist is in: the categories that hold other playlists' channels get them, in their places.
     * [done] pairs each playlist restored with its id here.
     */
    private suspend fun applyOthers(done: List<Pair<BPlaylist, Long>>): RestoreResult {
        var applied = 0
        var skipped = 0
        val known = mutableMapOf<Long, Pair<Map<String, Long>, Login?>>()
        suspend fun channel(id: Long, remote: String): Long? {
            val (ids, login) = known.getOrPut(id) {
                db.channelDao().remoteIds(id).associate { it.remoteId to it.id } to
                    db.providerDao().get(id)?.takeIf { it.type == ProviderType.M3U }?.let { m3uLogin(it.url) }
            }
            return ids[dev.blune.tellie.data.security.showLogin(remote, login)]
        }
        done.forEach { (b, id) ->
            b.groups.filter { it.others.isNotEmpty() }.forEach { g ->
                val members = g.channels.map { channel(id, it) }.toMutableList()
                g.others.sortedBy { it.at }.forEach { o ->
                    val from = done.find { (p, _) -> p.type == o.type && p.url == o.url && p.name == o.playlist }?.second
                    val found = from?.let { channel(it, o.channel) }
                    if (found == null) skipped++ else applied++
                    members.add(o.at.coerceIn(0, members.size), found)
                }
                val wanted = members.filterNotNull().distinct()
                if (wanted.isNotEmpty()) db.withTransaction {
                    val dao = db.customGroupDao()
                    val gid = dao.observe(id).first().find { it.name == g.name }?.id ?: groupFor(id, g, null)
                    wanted.forEach { dao.addChannel(gid, it) }
                    val extra = dao.members(gid).map { it.channelId }.filter { it !in wanted }
                    (wanted + extra).forEachIndexed { n, channelId -> dao.setMemberOrder(gid, channelId, n) }
                }
            }
        }
        return RestoreResult(applied, skipped)
    }

    /** [here], or a new category of [id], set up as [g] says. */
    private suspend fun groupFor(id: Long, g: BGroup, here: Long?): Long {
        // A new one takes its saved place, which keeps the order across playlists; one already here stays put.
        val gid = here ?: db.customGroupDao().create(id, g.name).also { db.customGroupDao().setSortOrder(it, g.sortOrder) }
        dev.blune.tellie.data.db.GroupPlacement.entries.find { it.name == g.placement }?.let { db.customGroupDao().setPlacement(gid, it) }
        // From before Sort by: your categories were always in their own order.
        db.customGroupDao().setSortBy(gid, dev.blune.tellie.data.db.SortBy.entries.find { it.name == g.sortBy } ?: dev.blune.tellie.data.db.SortBy.MANUAL)
        return gid
    }

    private suspend fun export(p: ProviderEntity): BPlaylist {
        val own = providers.ownEpgUrls(p)
        val m3u = m3uLogin(p.url)
        val login = listOfNotNull(p.username, p.password, m3u?.username, m3u?.password).filter { it.isNotBlank() }
        val sources = db.epgDao().sources(p.id).filter { it.origin == ORIGIN_PLAYLIST }
            .filter { s -> s.url in own || !dev.blune.tellie.data.security.urlHoldsAny(s.url, login) } // a hand-added URL with the login in it is left out
            .map { BEpgSource(it.url.takeUnless { u -> u in own }, it.name, it.priority, it.offsetMinutes) }
        val favourites = Kind.entries.flatMap { kind ->
            val ids = db.favouriteDao().list(p.id, kind).map { it.itemId } // in the order shown
            val remote: Map<Long, String> = when (kind) {
                Kind.LIVE -> ids.mapNotNull { db.channelDao().get(it) }.associate { it.id to it.remoteId }
                Kind.MOVIE -> db.movieDao().byIds(ids).associate { it.id to it.remoteId }
                Kind.SERIES -> db.seriesDao().byIds(ids).associate { it.id to it.remoteId }
            }
            ids.mapNotNull { remote[it] }.map { BFavourite(kind.name, it) }
        }
        val liveCats = db.categoryDao().allKinds(p.id).filter { it.kind == Kind.LIVE }.associate { it.id to it.remoteId }
        val chans = db.channelDao().byProvider(p.id)
        val remoteOf = chans.associate { it.id to it.remoteId }
        val channelNumbers = chans.mapNotNull { c -> c.customNumber?.let { BChannelNumber(c.remoteId, it) } }
        val channelOrder = chans.filter { it.sortOrder != null && it.categoryId != null }.groupBy { it.categoryId!! }
            .mapNotNull { (cid, chs) -> liveCats[cid]?.let { BChannelOrder(it, chs.sortedBy { c -> c.sortOrder }.map { c -> c.remoteId }) } }
        val playlist = BPlaylist(
            // Never a login in a backup: an M3U address carrying one keeps placeholders, filled in on restore.
            name = p.name, type = p.type.name, url = if (p.type == ProviderType.M3U) m3uBackupUrl(p.url) else p.url, userAgent = p.userAgent, streamFormat = p.streamFormat.name,
            nameStrip = p.nameStrip, epgSources = sources,
            categories = db.categoryDao().allKinds(p.id).map { BCategory(it.kind.name, it.remoteId, it.hidden, it.sortOrder, it.pinned, it.sortBy.name, it.parentalLock) },
            groups = db.customGroupDao().observe(p.id).first().map { BGroup(it.name, it.sortOrder, db.customGroupDao().memberRemoteIds(it.id), it.placement.name, it.sortBy.name) },
            favourites = favourites, categoryStrip = p.categoryStrip, channelOrder = channelOrder, contentOff = p.contentOff, enabled = p.enabled, channelNumbers = channelNumbers, lockedChannels = chans.filter { it.parentalLock }.map { it.remoteId },
            hiddenChannels = chans.filter { it.hidden }.map { it.remoteId },
            hiddenTitles = db.movieDao().hiddenRemoteIds(p.id).map { BFavourite(Kind.MOVIE.name, it) } + db.seriesDao().hiddenRemoteIds(p.id).map { BFavourite(Kind.SERIES.name, it) },
            channelEdits = chans.filter { it.customName != null || it.epgOffsetMinutes != null || webLogo(it.customLogo) != null }
                .map { BChannelEdit(it.remoteId, it.customName, it.epgOffsetMinutes, webLogo(it.customLogo)) },
            guideLinks = guideLinks(p, own, login, remoteOf),
            merges = chans.filter { !it.mergedAuto }.mapNotNull { c -> c.mergedInto?.let(remoteOf::get)?.let { BMerge(c.remoteId, it) } }, mergeOn = p.mergeOn, catchUpOffsetMinutes = p.catchUpOffsetMinutes, hideNewCategories = p.hideNewCategories, allowSelfSigned = p.allowSelfSigned,
            progress = db.progressDao().all(p.id).let { rows ->
                val movies = rows.filter { it.kind == Kind.MOVIE }.map { it.itemId }.distinct().chunked(900).flatMap { db.movieDao().byIds(it) }.associate { it.id to it.remoteId }
                val series = rows.filter { it.kind == Kind.SERIES }.map { it.itemId }.distinct().chunked(900).flatMap { db.seriesDao().byIds(it) }.associate { it.id to it.remoteId }
                rows.mapNotNull { r -> (if (r.kind == Kind.MOVIE) movies else series)[r.itemId]?.let {
                    BProgress(r.kind.name, it, r.episode, r.positionMs, r.durationMs, r.updatedAt, r.completed) } }
            },
        )
        return if (p.type == ProviderType.M3U) playlist.mapIds { dev.blune.tellie.data.security.hideLogin(it, m3u) } else playlist
    }

    private fun webLogo(logo: String?) = logo?.takeIf { it.startsWith("http://") || it.startsWith("https://") }

    /** Hand-picked guides by source address ("own:N" for the playlist's own); a source whose address holds a login is left out. */
    private suspend fun guideLinks(p: ProviderEntity, own: List<String>, login: List<String>, remoteOf: Map<Long, String>): List<BGuideLink> {
        val urls = db.epgDao().sources(p.id).associate { it.id to it.url }
        return db.epgDao().links(p.id).filter { it.manual }.mapNotNull { l ->
            val ch = remoteOf[l.channelId] ?: return@mapNotNull null
            if (l.isNoGuide) return@mapNotNull BGuideLink(ch, "", "")
            val url = urls[l.sourceId] ?: return@mapNotNull null
            val i = own.indexOf(url)
            BGuideLink(ch, if (i >= 0) "own:$i" else url.takeUnless { dev.blune.tellie.data.security.urlHoldsAny(it, login) } ?: return@mapNotNull null, l.xmltvId)
        }
    }

    /**
     * Finds the playlist by (type, url) or adds it, sets the login and name strip, replaces its own EPG sources,
     * syncs, then applies categories, groups and favourites by remoteId. Throws what the sync throws.
     */
    suspend fun restorePlaylist(b: BPlaylist, username: String?, password: String?, onStage: (SyncStage) -> Unit = {}, onProgress: (String) -> Unit): RestoreResult =
        put(b, username, password, mirror = false, onStage, onProgress = onProgress).second

    /** Every playlist of [b] (one that needs a login and has none, here or in [logins] by index, is left out), then its settings. One that fails is named by [message]. */
    suspend fun restore(
        b: Backup, logins: Map<Int, Pair<String, String>>, hasLogin: (BPlaylist) -> Boolean, message: (Exception) -> String,
        onPlaylist: (BPlaylist) -> Unit = {}, onStage: (SyncStage) -> Unit = {}, onProgress: (BPlaylist, String) -> Unit = { _, _ -> }, after: suspend (Long) -> Unit = {},
    ): BackupResult {
        var applied = 0
        var skipped = 0
        val failed = mutableListOf<String>()
        val done = mutableListOf<Pair<BPlaylist, Long>>()
        b.playlists.forEachIndexed { i, pl ->
            val login = logins[i] ?: savedLogin(pl) // typed now, else the one the backup carries
            if (needsLogin(pl) && login == null && !hasLogin(pl)) return@forEachIndexed
            onPlaylist(pl)
            try {
                val (id, r) = put(pl, login?.first, login?.second, mirror = false, onStage) { onProgress(pl, it) }
                done += pl to id
                after(id)
                applied += r.applied; skipped += r.skipped
            } catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                failed += "${pl.name} (${message(e)})"
            }
        }
        applyOthers(done).let { applied += it.applied; skipped += it.skipped }
        if (!b.keepSettings) restoreSettings(b.settings)
        // The first one added is in use, and may be one the backup has switched off.
        val all = db.providerDao().all()
        if (all.find { it.id == providers.activeProviderId.first() }?.enabled == false) all.filter { it.enabled }.minByOrNull { it.type.mediaServer }?.let { providers.setActive(it.id) }
        return BackupResult(applied, skipped, failed)
    }

    /** The backup plus each playlist's login (M3U: the one in its address), for a sync follower. */
    suspend fun syncSnapshot(): dev.blune.tellie.data.sync.SyncSnapshot {
        val all = db.providerDao().all()
        val active = providers.activeProviderId.first()
        return dev.blune.tellie.data.sync.SyncSnapshot(
            Backup(playlists = withOthers(all, all.map { export(it) }), settings = BSettings.of(settings.settings.first())),
            all.map { loginFor(it) },
            all.indexOfFirst { it.id == active }.takeIf { it >= 0 },
        )
    }

    /** A playlist's login wherever it is kept: its own fields, inside an M3U's address, or Dispatcharr's key alone. */
    private fun loginFor(p: ProviderEntity): dev.blune.tellie.data.sync.SLogin? =
        if (p.type == ProviderType.M3U) m3uLogin(p.url)?.let { dev.blune.tellie.data.sync.SLogin(it.username, it.password) }
        else if (p.type == ProviderType.DISPATCHARR) p.password?.takeIf { it.isNotEmpty() }?.let { dev.blune.tellie.data.sync.SLogin("", it) }
        else p.username?.let { dev.blune.tellie.data.sync.SLogin(it, p.password.orEmpty()) }

    /**
     * Sync follower: makes this box match [s]. Playlists already here keep their catalogue (no re-download); their
     * favourites, groups and channel order are replaced, not merged. A playlist that can't be downloaded here (e.g. a
     * localhost address) is left out and named in [MirrorResult.failed]; the rest go on. Only a playlist the master gave
     * ([came], null on the first copy) and [s] now lacks is removed: one added on this box stays. Nothing is removed
     * while one fails, or for a master with no playlists.
     */
    suspend fun mirror(s: dev.blune.tellie.data.sync.SyncSnapshot, onPlaylist: (BPlaylist) -> Unit = {}, onStage: (SyncStage) -> Unit = {}, came: Set<Long>? = null, onProgress: (String) -> Unit): MirrorResult {
        val before = db.providerDao().ids().toSet()
        val failed = mutableListOf<String>()
        val guideBefore = guideInputs()
        val wasActive = providers.activeProviderId.first()
        val ids = s.backup.playlists.mapIndexedNotNull { i, b ->
            onPlaylist(b)
            try { s.logins.getOrNull(i).let { i to put(b, it?.username, it?.password, mirror = true, onStage, s.keepSettings, onProgress).first } }
            catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                failed += "${b.name} (${e.message ?: e::class.simpleName})"; null
            }
        }.toMap()
        applyOthers(ids.map { (i, id) -> s.backup.playlists[i] to id }) // a category may hold channels of a playlist taken after its own
        val keep = ids.values.toSet()
        val gone = if (failed.isEmpty() && s.backup.playlists.isNotEmpty()) came.orEmpty().filter { it !in keep && it in before } else emptyList()
        // A first copy shows the master's choice; so does losing the playlist in use (else remove() would pick the first by name).
        if (wasActive !in keep && (came == null || wasActive in gone)) s.active?.let(ids::get)?.let { providers.setActive(it) }
        gone.forEach { providers.remove(it) }
        if (!s.keepSettings) restoreSettings(s.backup.settings)
        val there = db.providerDao().ids().toSet()
        return MirrorResult(keep.filter { it !in before }, failed, guideInputs() != guideBefore, came.orEmpty().filter { it in there }.toSet() + keep)
    }

    /** What EpgMatcher.rematch reads besides the catalogue: each playlist's guide sources and the guide settings. */
    private suspend fun guideInputs(): List<Any> = settings.settings.first().let { listOf(it.guideOrder, it.borrowSiblingGuide, it.guidesOff) } +
        db.providerDao().ids().map { id -> id to db.epgDao().sources(id).map { it.url to it.priority }.sortedBy { it.first } }

    private suspend fun put(b: BPlaylist, username: String?, password: String?, mirror: Boolean, onStage: (SyncStage) -> Unit, desktop: Boolean = false, onProgress: (String) -> Unit): Pair<Long, RestoreResult> {
        val type = ProviderType.entries.find { it.name == b.type } ?: throw BackupException("Unknown playlist type ${b.type}")
        val format = StreamFormat.entries.find { it.name == b.streamFormat } ?: StreamFormat.TS
        val same = db.providerDao().all().filter { it.type == type && (it.url == b.url || m3uBackupUrl(it.url) == b.url) }
        // #159: one server can hold several logins. Given one, only that login's playlist is the same; else the same name, else the first.
        val loginOf = { p: ProviderEntity -> if (type == ProviderType.M3U) m3uLogin(p.url)?.username else p.username }
        // A Dispatcharr login is the key alone: it says nothing about which playlist this is.
        val existing = if (username != null && type != ProviderType.DISPATCHARR) same.find { loginOf(it) == username } else same.find { it.name == b.name } ?: same.firstOrNull()
        // M3U: the login goes back into the address (it never had separate fields); Xtream keeps it in its fields.
        val m3uLogin = if (type == ProviderType.M3U && username != null && password != null) Login(username, password) else null
        val url = m3uLogin?.let { withLogin(b.url, it) } ?: existing?.url ?: b.url
        val id = if (existing != null) {
            providers.update(existing.copy(name = b.name, url = url,
                username = if (m3uLogin != null || type == ProviderType.DISPATCHARR) existing.username else username ?: existing.username,
                password = if (m3uLogin != null) existing.password else password ?: existing.password, userAgent = b.userAgent, streamFormat = format))
            existing.id
        } else {
            providers.add(ProviderEntity(name = b.name, type = type, url = url,
                username = username.takeIf { m3uLogin == null && type != ProviderType.DISPATCHARR }, password = password.takeIf { m3uLogin == null },
                userAgent = b.userAgent, streamFormat = format, epgOverrideUrls = emptyList(), lastSync = null))
        }
        db.providerDao().setNameStrip(id, b.nameStrip)
        db.providerDao().setCategoryStrip(id, b.categoryStrip)
        db.providerDao().setContentOff(id, b.contentOff) // before the sync below, which follows it
        db.providerDao().setEnabled(id, b.enabled)
        db.providerDao().setHideNewCategories(id, b.hideNewCategories) // before the sync below, which follows it
        restoreEpgSources(id, b.epgSources, keepOwn = desktop)
        if (!mirror || existing?.lastSync == null || existing.contentOff != b.contentOff) providers.syncNow(id, onStage, onProgress)
        return id to db.withTransaction {
            if (mirror) {
                db.favouriteDao().deleteForProvider(id)
                db.customGroupDao().deleteForProvider(id)
                db.channelDao().clearSortOrders(id)
                db.channelDao().clearUserEdits(id) // hidden, renamed, numbers, offsets, locks, hand merges: the master's replace them
                db.epgDao().deleteManualLinks(id)
                if (b.hiddenTitles != null) { db.movieDao().showAll(id); db.seriesDao().showAll(id) }
                // shortcut: a logo the master drops stays on followers (theirs may be a file on that box), clear it by hand there.
            }
            applyUserData(id, b)
        }
    }

    /** Sources kept by URL keep their id (and imported guide); the rest are added or removed. epgshare01 ones are untouched. */
    private suspend fun restoreEpgSources(id: Long, wanted: List<BEpgSource>, keepOwn: Boolean = false) {
        val mine = providers.ownEpgUrls(db.providerDao().get(id)!!)
        val own = mine.iterator()
        val resolved = wanted.sortedBy { it.priority }.mapNotNull { s -> (s.url ?: own.takeIf { it.hasNext() }?.next())?.let { it to s } }
        val current = db.epgDao().sources(id).filter { it.origin == ORIGIN_PLAYLIST }
        // [keepOwn]: a desktop box lists only the guides you added, so the playlist's own were never there to remove.
        current.filter { c -> resolved.none { it.first == c.url } && !(keepOwn && c.url in mine) }.forEach { providers.removeEpgSource(it.id) }
        resolved.forEach { (url, s) ->
            val c = current.find { it.url == url }
            if (c != null) db.epgDao().updateSource(c.copy(name = s.name, priority = s.priority, offsetMinutes = s.offsetMinutes))
            else db.epgDao().insertSource(EpgSourceEntity(providerId = id, url = url, priority = s.priority, offsetMinutes = s.offsetMinutes, name = s.name))
        }
    }

    private suspend fun applyUserData(id: Long, playlist: BPlaylist): RestoreResult {
        val own = db.providerDao().get(id)
        val b = if (own?.type == ProviderType.M3U) m3uLogin(own.url).let { login -> playlist.mapIds { dev.blune.tellie.data.security.showLogin(it, login) } } else playlist
        var applied = 0
        var skipped = 0
        val cats = db.categoryDao().allKinds(id).associateBy { it.kind.name to it.remoteId }
        db.categoryDao().update(b.categories.mapNotNull { bc ->
            cats[bc.kind to bc.remoteId]?.copy(hidden = bc.hidden, sortOrder = bc.sortOrder, pinned = bc.pinned, parentalLock = bc.parentalLock,
                // A backup from before Sort by: a category with a saved channel order was manual.
                sortBy = dev.blune.tellie.data.db.SortBy.entries.find { it.name == bc.sortBy }
                    ?: if (b.channelOrder.any { it.category == bc.remoteId } && bc.kind == Kind.LIVE.name) dev.blune.tellie.data.db.SortBy.MANUAL else dev.blune.tellie.data.db.SortBy.PLAYLIST)
        })
        b.categories.forEach { if (cats.containsKey(it.kind to it.remoteId)) applied++ else skipped++ }

        val channels = db.channelDao().remoteIds(id).associate { it.remoteId to it.id }
        // Movies and series loaded at most once, and only when a favourite or progress row needs them.
        var movieIds: Map<String, Long>? = null
        var seriesIds: Map<String, Long>? = null
        suspend fun movies() = movieIds ?: db.movieDao().remoteIds(id).associate { it.remoteId to it.id }.also { movieIds = it }
        suspend fun series() = seriesIds ?: db.seriesDao().remoteIds(id).associate { it.remoteId to it.id }.also { seriesIds = it }
        b.channelOrder.forEach { o ->
            if (cats[Kind.LIVE.name to o.category] == null) { skipped += o.channels.size; return@forEach }
            o.channels.forEachIndexed { i, r -> channels[r]?.let { db.channelDao().setSortOrder(it, i); applied++ } ?: skipped++ }
        }
        b.channelNumbers.forEach { n -> channels[n.channel]?.let { db.channelDao().setCustomNumber(it, n.number); applied++ } ?: skipped++ }
        b.lockedChannels.forEach { r -> channels[r]?.let { db.channelDao().setParentalLock(it, true); applied++ } ?: skipped++ }
        channels.let { m -> b.hiddenChannels.mapNotNull(m::get) }.chunked(900).forEach { db.channelDao().setHiddenForIds(it, true) }
        b.hiddenChannels.forEach { if (it in channels) applied++ else skipped++ }
        b.hiddenTitles.orEmpty().forEach { t ->
            val movie = t.kind == Kind.MOVIE.name
            val item = if (movie) movies()[t.remoteId] else series()[t.remoteId]
            if (item == null) skipped++ else { if (movie) db.movieDao().setHidden(item, true) else db.seriesDao().setHidden(item, true); applied++ }
        }
        b.channelEdits.forEach { e -> channels[e.channel]?.let { cid ->
            e.name?.let { db.channelDao().setCustomName(cid, it) }; e.offsetMinutes?.let { db.channelDao().setEpgOffset(cid, it) }
            e.logo?.let { db.channelDao().setCustomLogo(cid, it) }; applied++ } ?: skipped++ }
        if (b.guideLinks.isNotEmpty()) {
            val own = providers.ownEpgUrls(db.providerDao().get(id)!!)
            val sourceIds = db.epgDao().sources(id).associate { it.url to it.id }
            val links = b.guideLinks.mapNotNull { g ->
                val cid = channels[g.channel] ?: return@mapNotNull null
                if (g.xmltvId.isEmpty()) return@mapNotNull EpgLinkEntity.noGuide(cid)
                val url = if (g.source.startsWith("own:")) own.getOrNull(g.source.removePrefix("own:").toIntOrNull() ?: -1) else g.source
                // An open-source guide the follower hasn't listed yet: picked up by a later sync.
                sourceIds[url]?.let { EpgLinkEntity(cid, it, g.xmltvId, manual = true) }
            }
            db.epgDao().upsertLinks(links); applied += links.size; skipped += b.guideLinks.size - links.size
        }
        b.merges.groupBy { it.head }.forEach { (head, ms) ->
            val into = channels[head]
            val members = ms.mapNotNull { channels[it.member] }
            if (into == null) skipped += ms.size else { db.channelDao().setMergedInto(members, into, false); applied += members.size; skipped += ms.size - members.size }
        }
        db.channelDao().refreshMergeHeads(id) // merges above, or hand merges a mirror cleared
        db.providerDao().setMergeOn(id, b.mergeOn)
        db.providerDao().setCatchUpOffset(id, b.catchUpOffsetMinutes)
        if (b.allowSelfSigned) db.providerDao().setAllowSelfSigned(id) // only ever on: a box that does not send it must not take it away

        val groups = db.customGroupDao().observe(id).first().associateBy { it.name }
        b.groups.sortedBy { it.sortOrder }.forEach { g ->
            // Every member gone from the playlist: don't make an empty group (one saved empty is restored).
            if (g.channels.isNotEmpty() && g.channels.none { it in channels } && g.name !in groups) { skipped += g.channels.size; return@forEach }
            val gid = groupFor(id, g, groups[g.name]?.id)
            g.channels.forEach { r -> channels[r]?.let { db.customGroupDao().addChannel(gid, it); applied++ } ?: skipped++ }
        }

        val byKind = b.favourites.groupBy { it.kind }
        val now = System.currentTimeMillis()
        var n = 0
        byKind.forEach { (kindName, favs) ->
            val kind = Kind.entries.find { it.name == kindName }
            val ids: Map<String, Long> = when (kind) {
                Kind.LIVE -> channels
                Kind.MOVIE -> movies()
                Kind.SERIES -> series()
                null -> emptyMap()
            }
            favs.forEach { f ->
                val item = ids[f.remoteId]
                if (kind != null && item != null) { db.favouriteDao().add(FavouriteEntity(id, kind, item, if (kind == Kind.LIVE) now + n++ else now - n++)); applied++ } else skipped++
            }
        }

        if (b.progress.isNotEmpty()) {
            val have = positionTimes(id)
            b.progress.forEach { bp ->
                val kind = Kind.entries.find { it.name == bp.kind }
                val item = when (kind) { Kind.MOVIE -> movies()[bp.remoteId]; Kind.SERIES -> series()[bp.remoteId]; else -> null }
                if (kind != null && item != null) {
                    keepNewer(have, dev.blune.tellie.data.db.ProgressEntity(id, kind, item, bp.positionMs, bp.durationMs, bp.updatedAt, bp.completed, bp.episode))
                    applied++
                } else skipped++
            }
        }
        return RestoreResult(applied, skipped)
    }

    /** When each position here was last changed. */
    private suspend fun positionTimes(id: Long) = db.progressDao().all(id).associate { Triple(it.kind, it.itemId, it.episode) to it.updatedAt }

    /** The newer position is the one kept. */
    private suspend fun keepNewer(have: Map<Triple<Kind, Long, String>, Long>, p: dev.blune.tellie.data.db.ProgressEntity) {
        if (p.updatedAt > (have[Triple(p.kind, p.itemId, p.episode)] ?: Long.MIN_VALUE)) db.progressDao().upsert(p)
    }

    // --- Watch history, shared both ways between a master and its followers ---

    /** What was watched here after [since], playlist by playlist. */
    suspend fun history(since: Long): List<dev.blune.tellie.data.sync.HPlaylist> = db.providerDao().all().mapNotNull { p ->
        val rows = db.progressDao().all(p.id).filter { it.updatedAt > since }
        val recents = db.recentDao().rows(p.id).filter { it.watchedAt > since }
        if (rows.isEmpty() && recents.isEmpty()) return@mapNotNull null
        val movies = rows.filter { it.kind == Kind.MOVIE }.map { it.itemId }.distinct().chunked(900).flatMap { db.movieDao().byIds(it) }.associate { it.id to it.remoteId }
        val series = rows.filter { it.kind == Kind.SERIES }.map { it.itemId }.distinct().chunked(900).flatMap { db.seriesDao().byIds(it) }.associate { it.id to it.remoteId }
        val channels = if (recents.isEmpty()) emptyMap() else db.channelDao().remoteIds(p.id).associate { it.id to it.remoteId }
        dev.blune.tellie.data.sync.HPlaylist(
            p.type.name, if (p.type == ProviderType.M3U) m3uBackupUrl(p.url) else p.url,
            dev.blune.tellie.data.sync.loginHash(loginName(p)), p.name,
            rows.mapNotNull { r -> (if (r.kind == Kind.MOVIE) movies else series)[r.itemId]?.let { BProgress(r.kind.name, it, r.episode, r.positionMs, r.durationMs, r.updatedAt, r.completed) } },
            recents.mapNotNull { r -> channels[r.channelId]?.let { dev.blune.tellie.data.sync.HRecent(it, r.watchedAt) } },
        )
    }

    /** Takes another box's history into the playlists here that are the same as its own. Where both have an entry, the newer one stays. */
    suspend fun mergeHistory(theirs: List<dev.blune.tellie.data.sync.HPlaylist>) {
        val all = db.providerDao().all()
        theirs.forEach { w ->
            val type = ProviderType.entries.find { it.name == w.type } ?: return@forEach
            val address = dev.blune.tellie.data.sync.historyAddress(type, w.url)
            val same = all.filter { it.type == type && dev.blune.tellie.data.sync.historyAddress(type, it.url) == address &&
                (w.login.isEmpty() || dev.blune.tellie.data.sync.loginHash(loginName(it)) == w.login) }
            val id = (same.find { it.name.equals(w.name, ignoreCase = true) } ?: same.firstOrNull())?.id ?: return@forEach
            db.withTransaction {
                if (w.progress.isNotEmpty()) {
                    val have = positionTimes(id)
                    val movies = if (w.progress.any { it.kind == Kind.MOVIE.name }) db.movieDao().remoteIds(id).associate { it.remoteId to it.id } else emptyMap()
                    val series = if (w.progress.any { it.kind == Kind.SERIES.name }) db.seriesDao().remoteIds(id).associate { it.remoteId to it.id } else emptyMap()
                    w.progress.forEach { bp ->
                        val kind = Kind.entries.find { it.name == bp.kind } ?: return@forEach
                        val item = when (kind) { Kind.MOVIE -> movies[bp.remoteId]; Kind.SERIES -> series[bp.remoteId]; else -> null } ?: return@forEach
                        keepNewer(have, dev.blune.tellie.data.db.ProgressEntity(id, kind, item, bp.positionMs, bp.durationMs, bp.updatedAt, bp.completed, bp.episode))
                    }
                }
                if (w.recent.isNotEmpty()) {
                    val channels = db.channelDao().remoteIds(id).associate { it.remoteId to it.id }
                    val have = db.recentDao().rows(id).associate { it.channelId to it.watchedAt }
                    // Oldest first: the list is capped as each one goes in.
                    w.recent.sortedBy { it.watchedAt }.forEach { r ->
                        val channel = channels[r.channel] ?: return@forEach
                        if (r.watchedAt > (have[channel] ?: Long.MIN_VALUE)) db.recentDao().record(id, channel, r.watchedAt)
                    }
                }
            }
        }
    }

    private fun loginName(p: ProviderEntity) = if (p.type == ProviderType.M3U) m3uLogin(p.url)?.username else p.username

    suspend fun restoreSettings(s: BSettings) {
        settings.update { s.toAppSettings(it.lastLiveChannelId).copy(backupFolder = it.backupFolder, recordUsbPath = it.recordUsbPath, smbPassword = it.smbPassword,
            // and nothing else a backup leaves out is put back to its default
            onlineSubsKey = it.onlineSubsKey, audioDelayMs = it.audioDelayMs, restartVideoFullScreen = it.restartVideoFullScreen, channelAudioDelays = it.channelAudioDelays, seenThemes = it.seenThemes,
            lastLiveEntryKey = it.lastLiveEntryKey, nameGuideChannels = it.nameGuideChannels, recordingRules = it.recordingRules, recordingSkips = it.recordingSkips,
            // a backup holds neither the key nor what was chosen with it
            tmdbKey = it.tmdbKey, tmdbRatings = it.tmdbRatings, tmdbGenres = it.tmdbGenres, tmdbTrending = it.tmdbTrending, tmdbAllPlaylists = it.tmdbAllPlaylists, tmdbCast = it.tmdbCast) }
        // Merging follows the restored settings; a mirror skips the playlist sync that would have run it (#22).
        val m = settings.settings.first()
        val opts = dev.blune.tellie.data.repo.MergeOptions(m.mergeChannels, m.mergeAcross, m.mergeBy == dev.blune.tellie.data.settings.MergeBy.RESOLUTION)
        db.providerDao().ids().forEach { dev.blune.tellie.data.repo.ChannelMerge.applyAuto(db, it, opts) }
    }
}

/** Every channel and title this playlist's data refers to, renamed (categories are named by their group, not an address). */
private fun BPlaylist.mapIds(f: (String) -> String) = copy(
    favourites = favourites.map { it.copy(remoteId = f(it.remoteId)) },
    progress = progress.map { it.copy(remoteId = f(it.remoteId), episode = f(it.episode)) },
    groups = groups.map { it.copy(channels = it.channels.map(f)) },
    channelOrder = channelOrder.map { it.copy(channels = it.channels.map(f)) },
    hiddenChannels = hiddenChannels.map(f), lockedChannels = lockedChannels.map(f),
    hiddenTitles = hiddenTitles?.map { it.copy(remoteId = f(it.remoteId)) },
    channelEdits = channelEdits.map { it.copy(channel = f(it.channel)) },
    channelNumbers = channelNumbers.map { it.copy(channel = f(it.channel)) },
    merges = merges.map { it.copy(member = f(it.member), head = f(it.head)) },
    guideLinks = guideLinks.map { it.copy(channel = f(it.channel)) },
)
