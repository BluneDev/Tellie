package dev.blune.tellie.data.source

import dev.blune.tellie.data.catalogue.Trailer
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.StreamFormat
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

@org.junit.runner.RunWith(org.robolectric.RobolectricTestRunner::class) // android.util.Log
class TrailerSourceTest {
    private val server = MockWebServer()
    private val asked = mutableListOf<String>()
    private var reply: (okhttp3.HttpUrl) -> String? = { null }
    private val watch = "https://www.youtube.com/watch?v=dQw4w9WgXcQ"

    init {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val u = request.requestUrl!!
                asked += u.encodedPath + (u.queryParameter("action")?.let { " $it" } ?: "")
                // An Xtream panel is asked who we are before anything else.
                if (u.encodedPath == "/player_api.php" && u.queryParameter("action") == null) return MockResponse().setBody(javaClass.getResource("/xtream/auth_ok.json")!!.readText())
                return reply(u)?.let { MockResponse().setBody(it) } ?: MockResponse().setResponseCode(404)
            }
        }
    }

    @After fun tearDown() = server.shutdown()

    private val base get() = server.url("/").toString().trimEnd('/')
    private fun xtream() = XtreamSource(base, "u", "p", StreamFormat.TS, OkHttpClient(), xtreamJson(), userAgent = null)
    private fun jellyfin() = JellyfinSource(base, "tok", "uid", "h", emptySet(), OkHttpClient(), xtreamJson())

    @Test fun xtreamReadsTheTrailerFromFilmAndSeriesInfo() = runTest {
        reply = { u ->
            if (u.queryParameter("action") == "get_vod_info") """{"info":{"youtube_trailer":"dQw4w9WgXcQ"}}"""
            else """{"info":{"youtube_trailer":"https://youtu.be/dQw4w9WgXcQ"},"episodes":[]}"""
        }
        assertEquals(watch, xtream().movieDetail("1").trailer)
        assertEquals(watch, xtream().seriesDetail("2").trailer)
        assertEquals(Trailer(watch, false), xtream().trailer(Kind.MOVIE, "1"))
        assertEquals(Trailer(watch, false), xtream().trailer(Kind.SERIES, "2"))
    }

    @Test fun xtreamWithNoTrailerSaysThereIsNone() = runTest {
        reply = { """{"info":{"youtube_trailer":""},"episodes":[]}""" }
        assertEquals("", xtream().movieDetail("1").trailer)
        assertNull(xtream().trailer(Kind.MOVIE, "1"))
    }

    @Test fun aJellyfinServersOwnTrailerFileComesFirst() = runTest {
        reply = { u ->
            if (u.encodedPath.endsWith("/LocalTrailers")) """[{"Id":"t9","Name":"Trailer"}]"""
            else """{"Id":"m1","LocalTrailerCount":1,"RemoteTrailers":[{"Url":"https://youtu.be/dQw4w9WgXcQ"}]}"""
        }
        assertEquals(Trailer(jellyfin().stream("t9"), true), jellyfin().trailer(Kind.MOVIE, "m1"))
        assertEquals("/Users/uid/Items/m1/LocalTrailers", asked.last())
    }

    @Test fun otherwiseTheJellyfinServersTrailerLinkIsUsed() = runTest {
        reply = { """{"Id":"m1","RemoteTrailers":[{"Url":"file:///x"},{"Url":"https://youtu.be/dQw4w9WgXcQ"}]}""" }
        assertEquals(Trailer(watch, false), jellyfin().trailer(Kind.SERIES, "m1"))
        assertEquals(1, asked.size)
    }

    @Test fun aJellyfinItemWithoutTrailersHasNone() = runTest {
        reply = { """{"Id":"m1"}""" }
        assertNull(jellyfin().trailer(Kind.MOVIE, "m1"))
    }
}
