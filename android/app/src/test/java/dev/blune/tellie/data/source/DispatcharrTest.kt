package dev.blune.tellie.data.source

import dev.blune.tellie.recording.RecStatus
import dev.blune.tellie.recording.RecordingRule
import dev.blune.tellie.recording.isRecordingLocation
import dev.blune.tellie.recording.serverStatus
import kotlinx.coroutines.runBlocking
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DispatcharrTest {
    private fun api(server: MockWebServer) = DispatcharrApi(server.url("/").toString(), "secret", OkHttpClient(), xtreamJson())

    @Test fun addressIsCutBackToTheServer() {
        assertEquals("http://box.local:9191", dispatcharrBase("box.local:9191"))
        assertEquals("https://tv.example", dispatcharrBase(" https://tv.example/output/m3u?x=1 "))
    }

    @Test fun keyGoesInAHeaderAndRecordingsAreRead() = runBlocking {
        MockWebServer().use { server ->
            server.enqueue(MockResponse().setBody("""{"results":[{"id":7,"uuid":"abc","tvg_id":"bbc1"}],"next":"http://elsewhere.example/api/channels/channels/?page=2"}"""))
            server.enqueue(MockResponse().setBody("""[{"id":3,"channel":7,"start_time":"2026-12-22T10:00:00Z","end_time":"2026-12-22T11:00:00+00:00",
                "custom_properties":{"status":"completed","program":{"title":"News"}}}]"""))
            val api = api(server)
            assertEquals(DispatcharrChannel(7, "bbc1"), api.channels()["abc"])
            val r = api.recordings().single()
            assertEquals("News", r.title)
            assertEquals(3_600_000L, r.end - r.start)
            val first = server.takeRequest()
            assertEquals("secret", first.getHeader("X-API-Key"))
            assertTrue("secret" !in first.path.orEmpty())
            assertEquals(2, server.requestCount) // the next page on another host was not asked for
        }
    }

    @Test fun refusedKeyAndRedirects() = runBlocking {
        MockWebServer().use { server ->
            server.enqueue(MockResponse().setResponseCode(401))
            assertEquals(DispatcharrAccess.KEY_REFUSED, api(server).check())
            server.enqueue(MockResponse().setResponseCode(302).addHeader("Location", server.url("/elsewhere")))
            assertEquals(DispatcharrAccess.UNREACHABLE, api(server).check())
            assertEquals(2, server.requestCount) // the redirect was not followed with the key
        }
    }

    @Test fun statusesAndRules() {
        assertEquals(RecStatus.SCHEDULED, serverStatus(null, 10, 5)?.first)
        assertEquals(RecStatus.DONE, serverStatus("completed", 10, 20)?.first)
        assertNull(serverStatus("cancelled", 10, 20))
        val rule = RecordingRule(false, "News", 4, server = true)
        assertEquals(rule, RecordingRule.decode(rule.encode()))
        assertTrue(isRecordingLocation("http://box.local:9191/api/channels/recordings/3/file/"))
    }
}
