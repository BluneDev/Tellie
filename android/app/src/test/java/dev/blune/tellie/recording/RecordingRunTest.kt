package dev.blune.tellie.recording

import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okio.Buffer
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.CategoryEntity
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.db.inMemoryDb
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.StreamFormat
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import java.io.File

@RunWith(RobolectricTestRunner::class)
class RecordingRunTest {
    @get:Rule val tmp = TemporaryFolder()
    private lateinit var db: AppDatabase
    private val server = MockWebServer()
    private var now = 1_000_000_000L
    private val MiB = 1 shl 20

    @Before fun setUp() { db = inMemoryDb(); server.start() }
    @After fun tearDown() { db.close(); server.shutdown() }

    private suspend fun recording(path: String = "/live/~iptvu~/~iptvp~/1.ts", drmType: String? = null): Long {
        val p = db.providerDao().insert(ProviderEntity(name = "p", type = ProviderType.XTREAM, url = server.url("/").toString(),
            username = "secretuser", password = "secretpass", userAgent = "UA", streamFormat = StreamFormat.TS, epgOverrideUrls = emptyList(), lastSync = null))
        db.categoryDao().upsert(listOf(CategoryEntity(providerId = p, kind = Kind.LIVE, remoteId = "c", name = "c")))
        val cat = db.categoryDao().byRemoteIds(p, Kind.LIVE).single().id
        db.channelDao().upsert(listOf(ChannelEntity(providerId = p, categoryId = cat, remoteId = "1", name = "BBC One", logo = null,
            number = 1, tvgId = null, streamUrl = server.url(path).toString(), drmType = drmType)))
        val ch = db.channelDao().byProvider(p).single()
        return db.recordingDao().insert(RecordingEntity(providerId = p, channelId = ch.id, channelName = "BBC One", channelLogo = null,
            title = "News", description = null, scheduledStart = now, scheduledEnd = now + 3_600_000, programmeStart = null))
    }

    private fun store() = FileStore(RecStorage.INTERNAL, File(tmp.root, "rec"))
    private fun capture() = StreamCapture(OkHttpClient(), clock = { now }, sleep = { now += it })
    private suspend fun run(id: Long, others: Boolean = false) = runRecording(id, db, store(), capture(), otherStreams = { others }, now = { now })

    @Test fun finishedRunIsDoneWithBytesAndLocation() = runTest {
        val id = recording()
        var served = 0
        server.dispatcher = object : okhttp3.mockwebserver.Dispatcher() {
            override fun dispatch(request: okhttp3.mockwebserver.RecordedRequest): MockResponse {
                if (served++ > 0) now += 3_600_000 // the programme has ended by the time the stream is reopened
                return MockResponse().setBody(Buffer().write(ByteArray(MiB) { 1 }))
            }
        }
        assertEquals(RecStatus.DONE, run(id))
        val r = db.recordingDao().get(id)!!
        assertEquals(RecStatus.DONE, r.status); assertEquals(RecStorage.INTERNAL, r.storage)
        assertTrue(File(r.location!!).length() > 0); assertEquals(File(r.location!!).length(), r.bytes)
        assertEquals(1_000_000_000L, r.actualStart)
        assertEquals("UA", server.takeRequest().getHeader("User-Agent"))
    }

    @Test fun drmChannelFailsWithoutFileOrRequest() = runTest {
        val id = recording(drmType = "clearkey")
        assertEquals(RecStatus.FAILED, run(id))
        val r = db.recordingDao().get(id)!!
        assertTrue(r.statusReason!!.contains("DRM")); assertEquals(null, r.location)
        assertEquals(0, server.requestCount)
        assertTrue(!File(tmp.root, "rec").exists() || File(tmp.root, "rec").list()!!.isEmpty())
    }

    @Test fun lostStreamIsStoppedAndKeepsFile() = runTest {
        val id = recording()
        var n = 0
        server.dispatcher = object : okhttp3.mockwebserver.Dispatcher() {
            override fun dispatch(request: okhttp3.mockwebserver.RecordedRequest) =
                if (n++ == 0) MockResponse().setBody(Buffer().write(ByteArray(MiB) { 1 })) else MockResponse().setResponseCode(503)
        }
        assertEquals(RecStatus.STOPPED, run(id))
        val r = db.recordingDao().get(id)!!
        assertEquals("Stopped — stream lost", r.statusReason); assertEquals(MiB.toLong(), r.bytes); assertTrue(File(r.location!!).exists())
    }

    @Test fun refusedFirstRequestFailsAndLeavesNoFile() = runTest {
        val id = recording()
        server.enqueue(MockResponse().setResponseCode(403))
        assertEquals(RecStatus.FAILED, run(id, others = true))
        val r = db.recordingDao().get(id)!!
        assertEquals("Failed — provider refused a second stream", r.statusReason); assertNull(r.location)
        assertEquals(0, File(tmp.root, "rec").listFiles().orEmpty().size)
    }

    @Test fun refusedAloneSaysChannelDidNotStart() = runTest {
        val id = recording()
        server.enqueue(MockResponse().setResponseCode(404))
        run(id)
        assertEquals("Failed — the channel didn't start (HTTP 404)", db.recordingDao().get(id)!!.statusReason)
    }

    /** A provider still counting the connection just closed refuses the first request for a moment. */
    @Test fun refusedForAMomentIsTriedAgain() = runTest {
        val id = recording()
        var n = 0
        server.dispatcher = object : okhttp3.mockwebserver.Dispatcher() {
            override fun dispatch(request: okhttp3.mockwebserver.RecordedRequest) =
                if (n++ == 1) MockResponse().setBody(Buffer().write(ByteArray(MiB) { 1 })) else MockResponse().setResponseCode(503)
        }
        run(id)
        assertEquals(MiB.toLong(), db.recordingDao().get(id)!!.bytes)
    }

    @Test fun aChannelThatStaysRefusedFails() = runTest {
        val id = recording()
        server.dispatcher = object : okhttp3.mockwebserver.Dispatcher() {
            override fun dispatch(request: okhttp3.mockwebserver.RecordedRequest) = MockResponse().setResponseCode(503)
        }
        assertEquals(RecStatus.FAILED, run(id))
        assertEquals("Failed — the channel didn't start (HTTP 503)", db.recordingDao().get(id)!!.statusReason)
        assertEquals(6, server.requestCount) // asked again five times, then given up
        assertEquals(0, File(tmp.root, "rec").listFiles().orEmpty().size)
    }

    /** A merged channel plays through another source when its own is dead, so it records through it too. */
    @Test fun mergedChannelRecordsFromItsNextSource() = runTest {
        val id = recording()
        val head = db.channelDao().get(db.recordingDao().get(id)!!.channelId!!)!!
        db.channelDao().upsert(listOf(head.copy(id = 0, remoteId = "2", name = "BBC One SD", streamUrl = server.url("/live/2.ts").toString())))
        val other = db.channelDao().byProvider(head.providerId).first { it.id != head.id }
        db.channelDao().setMergedInto(listOf(other.id), head.id, false); db.channelDao().refreshMergeHeads(head.providerId)
        var served = 0
        server.dispatcher = object : okhttp3.mockwebserver.Dispatcher() {
            override fun dispatch(request: okhttp3.mockwebserver.RecordedRequest): MockResponse {
                if (!request.path!!.endsWith("/2.ts")) return MockResponse().setResponseCode(404)
                if (served++ > 0) now += 3_600_000
                return MockResponse().setBody(Buffer().write(ByteArray(MiB) { 1 }))
            }
        }
        assertEquals(RecStatus.DONE, run(id))
        assertTrue(db.recordingDao().get(id)!!.bytes > 0)
    }

    @Test fun fileNameHasNoUrlOrLogin() = runTest {
        val id = recording()
        server.enqueue(MockResponse().setResponseCode(403))
        server.enqueue(MockResponse().setResponseCode(403))
        val stored = mutableListOf<String>()
        val spy = object : RecordingStore by store() { override fun create(fileName: String) = store().create(fileName).also { stored += it.first } }
        runRecording(id, db, spy, capture(), otherStreams = { false }, now = { now })
        assertTrue(server.takeRequest().path!!.contains("/secretuser/secretpass/")) // the login reaches the provider…
        val loc = stored.single()
        assertFalse(loc.contains("secret")); assertFalse(loc.contains("http")) // …but never the file name
    }
}
