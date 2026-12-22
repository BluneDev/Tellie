package dev.blune.tellie.recording

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.SocketPolicy
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class VodDownloadsTest {
    @get:Rule val folder = TemporaryFolder()
    private val server = MockWebServer()
    private val http = OkHttpClient()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    @After fun close() { scope.cancel(); server.shutdown() }

    private fun url(path: String = "/film.mkv") = server.url(path).toString()
    private fun video(body: String) = MockResponse().setHeader("Content-Type", "video/mp4").setBody(body)

    @Test fun `a file is named for its title and keeps the address's video type`() {
        assertEquals("A Film 2024.mkv", downloadName("A: Film / 2024?", "http://h/movie/u/p/7.mkv"))
        assertEquals("A Film.mp4", downloadName("A Film", "http://h/play?id=7"))
        assertEquals("Video.mp4", downloadName("...", "http://h/x.php"))
        assertTrue(downloadName("x".repeat(400), "http://h/a.ts").length <= 123)
    }

    @Test fun `the whole file is saved and no part file is left`() = runBlocking {
        server.enqueue(video("abcdef"))
        val file = File(folder.root, "film.mkv")
        downloadFile(http, url(), emptyMap(), file)
        assertEquals("abcdef", file.readText())
        assertFalse(File(file.path + ".part").exists())
    }

    @Test fun `asking again carries on from where it stopped`() = runBlocking {
        val file = File(folder.root, "film.mkv")
        File(file.path + ".part").writeText("abc")
        server.enqueue(video("def").setResponseCode(206))
        downloadFile(http, url(), mapOf("User-Agent" to "Box/1"), file)
        assertEquals("abcdef", file.readText())
        val asked = server.takeRequest()
        assertEquals("bytes=3-", asked.getHeader("Range"))
        assertEquals("Box/1", asked.getHeader("User-Agent"))
    }

    @Test fun `a web page or a stream is refused`() = runBlocking {
        server.enqueue(MockResponse().setHeader("Content-Type", "text/html").setBody("<html>limit</html>"))
        server.enqueue(MockResponse().setHeader("Content-Type", "application/vnd.apple.mpegurl").setBody("#EXTM3U"))
        for (i in 0..1) {
            val file = File(folder.root, "film$i.mkv")
            try { downloadFile(http, url(), emptyMap(), file); fail("saved") } catch (e: DownloadException) { }
            assertFalse(file.exists())
        }
    }

    @Test fun `a dropped connection keeps the part file, not a half film`() = runBlocking {
        server.enqueue(video("abcdefghij").setSocketPolicy(SocketPolicy.DISCONNECT_DURING_RESPONSE_BODY))
        val file = File(folder.root, "film.mkv")
        try { downloadFile(http, url(), emptyMap(), file); fail("saved") } catch (e: java.io.IOException) { }
        assertFalse(file.exists())
    }

    @Test fun `it stops before filling the storage`() = runBlocking {
        server.enqueue(video("abcdefghij"))
        val file = File(folder.root, "film.mkv")
        try { downloadFile(http, url(), emptyMap(), file, freeBytes = { 4L }); fail("saved") } catch (e: DownloadException) { }
        assertFalse(file.exists())
    }

    private fun queue() = VodDownloads(http, scope, target = { folder.root }, folders = { listOf(folder.root) })

    @Test fun `a queued title is downloaded and then listed as saved`() = runBlocking {
        server.enqueue(video("abc"))
        val downloads = queue()
        downloads.add("A Film", url(), emptyMap())
        withTimeout(5_000) { downloads.files.first { it > 0 } }
        assertTrue(downloads.isSaved("A Film"))
        assertNull(downloads.pending.value.firstOrNull())
        assertEquals(listOf("A Film.mkv"), downloads.finished().map { it.name })
    }

    @Test fun `a refused download stays in the list as failed and can be removed`() = runBlocking {
        server.enqueue(MockResponse().setResponseCode(403))
        val downloads = queue()
        downloads.add("A Film", url(), emptyMap())
        val failed = withTimeout(5_000) { downloads.pending.first { l -> l.any { it.state == VodDownloads.State.FAILED } } }
        assertEquals("A Film", failed.single().title)
        downloads.cancel("A Film")
        assertTrue(downloads.pending.value.isEmpty())
    }
}
