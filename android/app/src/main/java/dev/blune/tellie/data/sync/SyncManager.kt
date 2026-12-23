package dev.blune.tellie.data.sync

import dev.blune.tellie.R
import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.util.Log
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import java.io.IOException
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.URL
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import dev.blune.tellie.data.backup.BackupRepository
import dev.blune.tellie.data.security.Secrets
import dev.blune.tellie.data.support.lanAddress
import kotlin.coroutines.resume

enum class SyncRole { OFF, MASTER, FOLLOWER }

/** How often a follower trades what was watched with its master. */
private const val HISTORY_EVERY_MS = 5 * 60_000L

/** [key] is the hex key, encrypted with [Secrets]. */
@Serializable
data class FollowerBox(val id: String, val name: String, val key: String, val lastSynced: Long? = null)

@Serializable
data class MasterBox(val name: String, val host: String, val port: Int, val followerId: String, val key: String,
                     val lastSynced: Long? = null, val lastHash: String? = null,
                     /** Watch history: up to when this box has sent its own, by its own clock, and the master's clock at its last answer. */
                     val historySent: Long = 0, val historySince: Long = 0,
                     /** The playlists here that this master gave: only these go when it no longer has them. Null until first noted. */
                     val playlists: List<Long>? = null)

/** This box's sync role and pairings. Per box: never in a backup or a snapshot. */
@Serializable
data class SyncState(val role: SyncRole = SyncRole.OFF, val followers: List<FollowerBox> = emptyList(), val master: MasterBox? = null)

/** A master found on the network. */
data class FoundBox(val name: String, val host: String, val port: Int)

private const val TAG = "IptvSync"
/** The address a master shows, typed by hand: for networks where the boxes can't find each other (a VPN, some routers). */
fun typedMaster(text: String): FoundBox? {
    val at = text.trim().removePrefix("http://").removeSuffix("/")
    val (host, port) = Regex("""^([A-Za-z0-9.\-]+):(\d{1,5})$""").matchEntire(at)?.destructured ?: return null
    return port.toInt().takeIf { it in 1..65535 }?.let { FoundBox(at, host, it) }
}

/** What a main box's QR code holds: where it is and what it is called. The six-digit code is never in it. */
fun pairLink(host: String, port: Int, name: String) = "tellie://pair?at=$host:$port&name=" + java.net.URLEncoder.encode(name, "UTF-8").replace("+", "%20")

/** Home networks, and the range VPNs such as Tailscale use. */
private fun isHomeAddress(host: String): Boolean {
    val n = host.split('.').map { it.toIntOrNull()?.takeIf { v -> v in 0..255 } ?: return false }.takeIf { it.size == 4 } ?: return false
    return n[0] == 10 || n[0] == 192 && n[1] == 168 || n[0] == 172 && n[1] in 16..31 || n[0] == 100 && n[1] in 64..127
}

/** The main box a [pairLink] names, or null. Any web page can open such a link, so only an address on a home network is taken. */
fun linkedMaster(link: String): FoundBox? = runCatching {
    val uri = java.net.URI(link)
    if (uri.scheme != "tellie" || uri.host != "pair") return null
    val query = uri.rawQuery.orEmpty().split('&').mapNotNull { it.split('=', limit = 2).takeIf { p -> p.size == 2 }?.let { p -> p[0] to java.net.URLDecoder.decode(p[1], "UTF-8") } }.toMap()
    val at = query["at"] ?: return null
    val host = at.substringBeforeLast(':')
    val port = at.substringAfterLast(':', "").toIntOrNull()?.takeIf { it in 1..65535 } ?: return null
    if (isHomeAddress(host)) FoundBox(cleanName(query["name"], at), host, port) else null
}.getOrNull()

/** Android 14's advertiser wants names unique across service types, and a TV's own services already use its name. */
private const val SERVICE_SUFFIX = " (Tellie)"
private val stateJson = Json { ignoreUnknownKeys = true; encodeDefaults = true }

/**
 * LAN settings sync (plan 2026-11-17): a master serves its backup + logins, sealed per follower; followers pull it and
 * mirror it on start, on return to the app and every 6 h.
 */
class SyncManager(
    private val context: Context,
    private val prefs: DataStore<Preferences>,
    private val backup: BackupRepository,
    private val afterMirror: suspend (dev.blune.tellie.data.backup.MirrorResult) -> Unit,
    private val scope: CoroutineScope,
) {
    private val stateKey = stringPreferencesKey("sync_state")
    val state: StateFlow<SyncState> = prefs.data.map { stored(it) }.distinctUntilChanged().stateIn(scope, SharingStarted.Eagerly, SyncState())

    /** A main box whose QR code was just scanned, waiting for the person to say yes. */
    val linked = MutableStateFlow<FoundBox?>(null)
    /** Master: the pairing whose code is on screen. */
    val pairing = MutableStateFlow<Pairing?>(null)
    /** Follower: the last pull's problem, null when it went fine. */
    val problem = MutableStateFlow<String?>(null)
    val pulling = MutableStateFlow(false)

    private var server: Server? = null
    /** Master: the port it listens on (another than [SYNC_PORT] when that one was taken). */
    val serverPort: Int get() = server?.port ?: SYNC_PORT
    private val pullLock = Mutex()
    private val nsd get() = context.getSystemService(NsdManager::class.java)
    val boxName: String get() = android.provider.Settings.Global.getString(context.contentResolver, "device_name")
        ?.takeIf { it.isNotBlank() } ?: android.os.Build.MODEL

    private fun stored(p: Preferences) = p[stateKey]?.let { runCatching { stateJson.decodeFromString(SyncState.serializer(), it) }.getOrNull() } ?: SyncState()
    private suspend fun current() = stored(prefs.data.first())
    private suspend fun edit(f: (SyncState) -> SyncState) = prefs.edit { p -> p[stateKey] = stateJson.encodeToString(SyncState.serializer(), f(stored(p))) }

    /** Once per process: the master's server follows the role, as does the follower's 6 h worker. */
    fun start() {
        scope.launch {
            // The stored role, not [state]'s placeholder Off first (that would cancel the follower's worker).
            prefs.data.map { stored(it).role }.distinctUntilChanged().collect { role ->
                if (role == SyncRole.MASTER) startServer() else stopServer()
                // runCatching: JVM tests boot the app without WorkManager.
                runCatching { if (role == SyncRole.FOLLOWER) dev.blune.tellie.work.SyncWorker.schedule(context) else dev.blune.tellie.work.SyncWorker.cancel(context) }
                    .onFailure { Log.w(TAG, "Sync worker not (un)scheduled", it) }
            }
        }
        // While the app runs, what is watched on a follower reaches its master within a few minutes.
        scope.launch {
            while (true) {
                kotlinx.coroutines.delay(HISTORY_EVERY_MS)
                pullLock.withLock { current().master?.takeIf { current().role == SyncRole.FOLLOWER }?.let { shareHistory(it) } }
            }
        }
    }

    @Volatile private var sharedAt = 0L

    /**
     * Trades watch history with the master now: as a film or episode is left, so another box can carry on from it, and as
     * a title page opens. [minGapMs] drops the request when one was made more recently than that.
     */
    suspend fun shareHistoryNow(minGapMs: Long = 0) {
        val m = current().master?.takeIf { current().role == SyncRole.FOLLOWER } ?: return
        if (System.currentTimeMillis() - sharedAt < minGapMs) return
        sharedAt = System.currentTimeMillis()
        pullLock.withLock { shareHistory(m) }
    }

    /** A follower's side: sends what is new here and takes in what the master answers. Quiet when it fails (or the master is older); tried again. */
    private suspend fun shareHistory(m: MasterBox) {
        val key = Secrets.decrypt(m.key)?.unhex() ?: return
        runCatching {
            val sentAt = System.currentTimeMillis()
            val mine = History(since = m.historySince, playlists = backup.history(m.historySent))
            val sealed = seal(key, encodeHistory(mine).toByteArray())
            val (status, body) = request(m.host, m.port, SyncPath.HISTORY, mapOf("X-Follower" to m.followerId), sealed)
            if (status != 200) return
            val theirs = decodeHistory(String(open(key, body.first)))
            backup.mergeHistory(theirs.playlists)
            edit { s -> s.master?.takeIf { it.followerId == m.followerId }?.let { s.copy(master = it.copy(historySent = sentAt, historySince = theirs.now)) } ?: s }
        }.onFailure { if (it is CancellationException) throw it; Log.w(TAG, "Watch history not shared", it) }
    }

    /** The app came to the front: a master re-advertises if its address changed; a follower pulls. */
    fun onForeground() {
        scope.launch {
            when (current().role) {
                SyncRole.MASTER -> if (server?.addr != lanAddress()) { stopServer(); startServer() }
                SyncRole.FOLLOWER -> pull()
                SyncRole.OFF -> Unit
            }
        }
    }

    /** A new role forgets the old pairings. */
    suspend fun setRole(r: SyncRole) = edit { if (it.role == r) it else SyncState(role = r) }
    suspend fun removeFollower(id: String) = edit { s -> s.copy(followers = s.followers.filter { it.id != id }) }
    suspend fun forgetMaster() = edit { it.copy(master = null) }

    // --- Master ---

    private fun startServer() {
        if (server != null) return
        val addr = lanAddress() ?: return Log.w(TAG, "No LAN address; not serving").let { }
        server = runCatching { Server(addr) }.onFailure { Log.w(TAG, "Sync server failed", it) }.getOrNull()
    }

    private fun stopServer() { server?.stop(); server = null; pairing.value = null }

    private inner class Server(val addr: InetAddress) {
        // The same port every time where possible: a box paired by typing the address has nothing else to find us by.
        private val socket = runCatching { ServerSocket(SYNC_PORT, 4, addr) }.getOrElse { ServerSocket(0, 4, addr) }
        val port get() = socket.localPort
        private val reg = object : NsdManager.RegistrationListener {
            override fun onServiceRegistered(info: NsdServiceInfo) = Log.i(TAG, "Advertised as ${info.serviceName}").let { }
            override fun onRegistrationFailed(info: NsdServiceInfo, code: Int) = Log.w(TAG, "NSD register failed $code").let { }
            override fun onServiceUnregistered(info: NsdServiceInfo) = Unit
            override fun onUnregistrationFailed(info: NsdServiceInfo, code: Int) = Unit
        }

        init {
            Thread({ loop() }, "sync-server").apply { isDaemon = true }.start()
            nsd.registerService(NsdServiceInfo().apply { serviceName = boxName + SERVICE_SUFFIX; serviceType = SYNC_SERVICE; port = socket.localPort },
                NsdManager.PROTOCOL_DNS_SD, reg)
        }

        fun stop() { runCatching { nsd.unregisterService(reg) }; runCatching { socket.close() } }

        private fun loop() {
            while (!socket.isClosed) {
                try { socket.accept().use { handle(it) } } catch (e: IOException) { /* closed, or a client went away */ }
                catch (e: Exception) { Log.w(TAG, "Sync request failed", e) }
            }
        }

        private fun handle(c: Socket) {
            c.soTimeout = 5000
            val inp = c.getInputStream()
            val head = StringBuilder()
            while (head.length < 8192 && !head.endsWith("\r\n\r\n")) { val b = inp.read(); if (b < 0) break; head.append(b.toChar()) }
            val out = c.getOutputStream()
            fun reply(code: String, body: ByteArray = ByteArray(0), extra: String = "") {
                out.write("HTTP/1.1 $code\r\nContent-Length: ${body.size}\r\nCache-Control: no-store\r\nConnection: close\r\n$extra\r\n".toByteArray())
                out.write(body); out.flush()
            }
            val r = parseSyncRequest(head.toString()) ?: return reply("404 Not Found")
            when (r.path) {
                SyncPath.HELLO -> {
                    pairing.value = Pairing(cleanName(runCatching { java.net.URLDecoder.decode(r.headers["x-name"].orEmpty(), "UTF-8") }.getOrNull(), context.getString(R.string.set_b_a_box)))
                    reply("200 OK")
                }
                SyncPath.PAIR -> {
                    val p = pairing.value
                    if (p == null || !p.tryCode(r.headers["x-code"].orEmpty())) {
                        if (p != null && !p.open) pairing.value = null
                        return reply("403 Forbidden")
                    }
                    pairing.value = null
                    val id = newFollowerId()
                    val key = newSyncKey().hex()
                    runBlocking { edit { s -> s.copy(followers = s.followers + FollowerBox(id, p.followerName, Secrets.encrypt(key)!!)) } }
                    reply("200 OK", "$id $key".toByteArray())
                }
                SyncPath.SNAPSHOT -> {
                    val f = runBlocking { current() }.followers.find { it.id == r.headers["x-follower"] } ?: return reply("403 Forbidden")
                    val key = Secrets.decrypt(f.key)?.unhex() ?: return reply("403 Forbidden")
                    val json = runBlocking { encodeSnapshot(backup.syncSnapshot()) }.toByteArray()
                    val hash = sha256(json)
                    runBlocking { edit { s -> s.copy(followers = s.followers.map { if (it.id == f.id) it.copy(lastSynced = System.currentTimeMillis()) else it }) } }
                    if (hash == r.headers["x-hash"]) reply("304 Not Modified")
                    else reply("200 OK", seal(key, json), "Content-Type: application/octet-stream\r\nX-Hash: $hash\r\n")
                }
                SyncPath.HISTORY -> {
                    val f = runBlocking { current() }.followers.find { it.id == r.headers["x-follower"] } ?: return reply("403 Forbidden")
                    val key = Secrets.decrypt(f.key)?.unhex() ?: return reply("403 Forbidden")
                    val length = r.headers["content-length"]?.toIntOrNull()?.takeIf { it in 1..HISTORY_MAX_BYTES } ?: return reply("404 Not Found")
                    val body = ByteArray(length)
                    java.io.DataInputStream(inp).readFully(body)
                    // Only the follower that holds the key can have sealed it.
                    val theirs = runCatching { decodeHistory(String(open(key, body))) }.getOrNull() ?: return reply("403 Forbidden")
                    val mine = runBlocking {
                        val now = System.currentTimeMillis()
                        backup.mergeHistory(theirs.playlists)
                        History(now = now, playlists = backup.history(if (theirs.since <= 0) 0 else theirs.since - HISTORY_OVERLAP))
                    }
                    reply("200 OK", seal(key, encodeHistory(mine).toByteArray()), "Content-Type: application/octet-stream\r\n")
                }
            }
        }
    }

    // --- Follower ---

    /** Masters advertising on the network, resolved one at a time (older Android allows one resolve at once). */
    fun browse(): Flow<List<FoundBox>> = callbackFlow {
        val found = linkedMapOf<String, FoundBox>()
        val queue = kotlinx.coroutines.channels.Channel<NsdServiceInfo>(kotlinx.coroutines.channels.Channel.UNLIMITED)
        val resolver = launch {
            for (info in queue) resolve(info)?.let { if (it.name != boxName) synchronized(found) { found[it.name] = it; trySend(found.values.toList()) } }
        }
        val listener = object : NsdManager.DiscoveryListener {
            override fun onServiceFound(info: NsdServiceInfo) { queue.trySend(info) }
            override fun onServiceLost(info: NsdServiceInfo) = synchronized(found) { if (found.remove(info.serviceName.removeSuffix(SERVICE_SUFFIX)) != null) trySend(found.values.toList()) }.let { }
            override fun onDiscoveryStarted(type: String) = Unit
            override fun onDiscoveryStopped(type: String) = Unit
            override fun onStartDiscoveryFailed(type: String, code: Int) { Log.w(TAG, "NSD discovery failed $code"); close() }
            override fun onStopDiscoveryFailed(type: String, code: Int) = Unit
        }
        trySend(emptyList())
        nsd.discoverServices(SYNC_SERVICE, NsdManager.PROTOCOL_DNS_SD, listener)
        awaitClose { resolver.cancel(); runCatching { nsd.stopServiceDiscovery(listener) } }
    }

    @Suppress("DEPRECATION") // resolveService: the replacement needs API 34
    private suspend fun resolve(info: NsdServiceInfo): FoundBox? = withTimeoutOrNull(5000) {
        suspendCancellableCoroutine { k ->
            nsd.resolveService(info, object : NsdManager.ResolveListener {
                override fun onResolveFailed(i: NsdServiceInfo, code: Int) { if (k.isActive) k.resume(null) }
                override fun onServiceResolved(i: NsdServiceInfo) {
                    val host = i.host?.hostAddress
                    if (k.isActive) k.resume(host?.let { FoundBox(i.serviceName.removeSuffix(SERVICE_SUFFIX), it, i.port) })
                }
            })
        }
    }

    private suspend fun request(host: String, port: Int, path: SyncPath, headers: Map<String, String>, send: ByteArray = ByteArray(0)): Pair<Int, Pair<ByteArray, String?>> =
        withContext(Dispatchers.IO) {
            val c = URL("http", host, port, path.path).openConnection() as HttpURLConnection
            try {
                c.requestMethod = path.method; c.connectTimeout = 5000; c.readTimeout = 30_000; c.useCaches = false
                headers.forEach { (k, v) -> c.setRequestProperty(k, v) }
                if (path.method == "POST") { c.doOutput = true; c.setFixedLengthStreamingMode(send.size); c.outputStream.use { it.write(send) } }
                val code = c.responseCode
                code to ((if (code == 200) c.inputStream.use { it.readBytes() } else ByteArray(0)) to c.getHeaderField("X-Hash"))
            } finally { c.disconnect() }
        }

    /** Asks [m] to show a pairing code. */
    suspend fun hello(m: FoundBox): Boolean = runCatching { request(m.host, m.port, SyncPath.HELLO, mapOf("X-Name" to java.net.URLEncoder.encode(boxName, "UTF-8"))).first == 200 }.getOrDefault(false)

    /** Sends the code typed in; on success [m] becomes this box's master and a first pull runs ([pullNow] false: the caller does it). */
    suspend fun pair(m: FoundBox, code: String, pullNow: Boolean = true): Boolean {
        val (status, body) = runCatching { request(m.host, m.port, SyncPath.PAIR, mapOf("X-Name" to boxName, "X-Code" to code)) }.getOrNull() ?: return false
        if (status != 200) return false
        val (id, key) = String(body.first).split(' ').takeIf { it.size == 2 } ?: return false
        // A box that was off or a main box becomes a follower here, only once the code was right.
        edit {
            // Pairing again with the same master must not forget what it gave; another master starts afresh.
            val gave = it.master?.takeIf { before -> before.name == m.name }?.playlists
            (if (it.role == SyncRole.FOLLOWER) it else SyncState(role = SyncRole.FOLLOWER)).copy(master = MasterBox(m.name, m.host, m.port, id, Secrets.encrypt(key)!!, playlists = gave))
        }
        problem.value = null
        if (pullNow) scope.launch { pull() }
        return true
    }

    /** Pulls and mirrors the master's snapshot; quiet when the master can't be reached (the problem shows on its row). [force]: even if unchanged. */
    suspend fun pull(force: Boolean = false, onPlaylist: (dev.blune.tellie.data.backup.BPlaylist) -> Unit = {}, onStage: (dev.blune.tellie.data.repo.SyncStage) -> Unit = {}) = pullLock.withLock {
        val m = current().master?.takeIf { current().role == SyncRole.FOLLOWER } ?: return@withLock
        val key = Secrets.decrypt(m.key)?.unhex() ?: return@withLock run { problem.value = context.getString(R.string.set_b_pair_again) }
        pulling.value = true
        try {
            val t0 = System.currentTimeMillis()
            // With nothing noted yet, take the lists even if unchanged, so that what this master gave gets noted.
            val headers = mapOf("X-Follower" to m.followerId, "X-Hash" to (m.lastHash?.takeIf { !force && m.playlists != null } ?: ""))
            var at = m
            var notCopied: String? = null
            val res = runCatching { request(m.host, m.port, SyncPath.SNAPSHOT, headers) }.getOrNull()
                ?: run {
                    // The master's address or port changed (DHCP, app restart): find it again by name.
                    val f = withTimeoutOrNull(8000) { browse().first { l -> l.any { it.name == m.name } }.first { it.name == m.name } }
                        ?: return@withLock run { problem.value = context.getString(R.string.set_b_unreachable, m.name) }
                    at = m.copy(host = f.host, port = f.port)
                    runCatching { request(f.host, f.port, SyncPath.SNAPSHOT, headers) }.getOrNull()
                        ?: return@withLock run { problem.value = context.getString(R.string.set_b_unreachable, m.name) }
                }
            val (status, body) = res
            when (status) {
                304 -> Unit
                200 -> {
                    val t1 = System.currentTimeMillis()
                    val snap = decodeSnapshot(String(open(key, body.first)))
                    val r = backup.mirror(snap, onPlaylist, onStage, came = m.playlists?.toSet()) {}
                    val t2 = System.currentTimeMillis()
                    afterMirror(r)
                    Log.i(TAG, "Pull ${body.first.size} B: fetch ${t1 - t0} ms, apply ${t2 - t1} ms, after ${System.currentTimeMillis() - t2} ms (guide changed: ${r.guideChanged})")
                    // A playlist left out is tried again when the master changes or on Sync now (a forced pull).
                    at = at.copy(lastHash = body.second, playlists = r.held.toList())
                    if (r.failed.isNotEmpty()) notCopied = context.getString(R.string.set_b_not_copied, r.failed.joinToString())
                }
                403 -> return@withLock run { problem.value = context.getString(R.string.set_b_no_longer_allows, m.name) }
                else -> return@withLock run { problem.value = context.getString(R.string.set_b_sync_failed_status, m.name, status) }
            }
            val done = at.copy(lastSynced = System.currentTimeMillis())
            edit { s -> if (s.master?.followerId == m.followerId) s.copy(master = done) else s }
            shareHistory(done)
            problem.value = notCopied
        } catch (e: Exception) {
            if (e is CancellationException) throw e
            Log.w(TAG, "Sync pull failed", e)
            problem.value = context.getString(R.string.set_b_sync_failed, e.message ?: e::class.simpleName ?: "")
        } finally {
            pulling.value = false
        }
    }
}

/** Shown on the master's screen: printable, one line, short. */
internal fun cleanName(s: String?, fallback: String = "A box") = s.orEmpty().filter { !it.isISOControl() }.trim().take(40).ifEmpty { fallback }
