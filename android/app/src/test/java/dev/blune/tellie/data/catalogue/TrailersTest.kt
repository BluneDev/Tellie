package dev.blune.tellie.data.catalogue

import dev.blune.tellie.data.tmdb.parseVideos
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TrailersTest {
    private val watch = "https://www.youtube.com/watch?v=dQw4w9WgXcQ"

    @Test fun aYouTubeIdOrAddressBecomesOneWatchAddress() {
        listOf("dQw4w9WgXcQ", " dQw4w9WgXcQ ", watch, "http://youtube.com/watch?feature=x&v=dQw4w9WgXcQ&t=5", "https://m.youtube.com/watch?v=dQw4w9WgXcQ",
            "youtu.be/dQw4w9WgXcQ", "https://www.youtube.com/embed/dQw4w9WgXcQ?rel=0", "https://www.youtube.com/shorts/dQw4w9WgXcQ")
            .forEach { assertEquals(it, watch, youTubeTrailer(it)) }
    }

    @Test fun anythingElseIsNotAYouTubeTrailer() {
        listOf(null, "", "null", "N/A", "https://vimeo.com/123", "https://notyoutube.com/watch?v=dQw4w9WgXcQ", "intent://x", "dQw4w9WgXcQ&calc")
            .forEach { assertNull("$it", youTubeTrailer(it)) }
    }

    @Test fun onlyWebAddressesAreEverOpened() {
        assertEquals("https://vimeo.com/123", webTrailer("https://vimeo.com/123"))
        assertEquals(watch, webTrailer("https://youtu.be/dQw4w9WgXcQ"))
        assertNull(webTrailer("file:///sdcard/x.apk"))
        assertNull(webTrailer("intent://scan/#Intent;end"))
        assertNull(webTrailer("vimeo.com/123"))
    }

    @Test fun aYouTubeTrailerIsOfferedToTheYouTubeAppBeforeTheWeb() {
        // A TV's stand-in browser takes an unaddressed web link without failing, and shows nothing. The TV app is named
        // and given the web address: its build on the TV emulator crashes on the short "vnd.youtube:id" form.
        assertEquals(listOf(TrailerTarget(watch, "com.google.android.youtube.tv"), TrailerTarget(watch, "com.amazon.firetv.youtube"), TrailerTarget(watch, null)), trailerTargets(watch))
        assertEquals(listOf(TrailerTarget("https://vimeo.com/123", null)), trailerTargets("https://vimeo.com/123"))
    }

    @Test fun tmdbsNewestOfficialTrailerIsChosenOverTeasersAndClips() {
        val json = """{"results":[
          {"site":"YouTube","type":"Clip","key":"aaaaaaaaaaa","official":true,"published_at":"2024-05-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Teaser","key":"bbbbbbbbbbb","official":true,"published_at":"2024-04-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Trailer","key":"ccccccccccc","official":false,"published_at":"2024-06-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Trailer","key":"ddddddddddd","official":true,"published_at":"2024-01-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Trailer","key":"eeeeeeeeeee","official":true,"published_at":"2024-02-01T00:00:00.000Z"},
          {"site":"Vimeo","type":"Trailer","key":"999","official":true,"published_at":"2025-01-01T00:00:00.000Z"}]}"""
        assertEquals("https://www.youtube.com/watch?v=eeeeeeeeeee", parseVideos(json))
    }

    @Test fun aTeaserWillDoButAClipWillNot() {
        assertEquals("https://www.youtube.com/watch?v=bbbbbbbbbbb", parseVideos("""{"results":[{"site":"YouTube","type":"Teaser","key":"bbbbbbbbbbb"}]}"""))
        assertNull(parseVideos("""{"results":[{"site":"YouTube","type":"Clip","key":"aaaaaaaaaaa"}]}"""))
        assertNull(parseVideos("""{"results":[]}"""))
    }
}
