package dev.blune.tellie.ui.vod

import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.StreamFormat
import org.junit.Assert.assertEquals
import org.junit.Test

/** Which playlist Movies and Series show, when the one Live TV uses has none. */
class VodPlaylistTest {
    private fun list(id: Long, contentOff: String = "", enabled: Boolean = true) = ProviderEntity(
        id = id, name = "p$id", type = ProviderType.M3U, url = "http://h/$id", username = null, password = null, userAgent = null,
        streamFormat = StreamFormat.TS, epgOverrideUrls = emptyList(), lastSync = null, contentOff = contentOff, enabled = enabled,
    )

    @Test fun theOneInUseWhenItHasSome() {
        val tv = list(1); val films = list(2)
        assertEquals(tv, vodPlaylist(tv, listOf(tv, films), Kind.MOVIE, listOf(1L, 2L)))
    }

    @Test fun theFirstWithSomeWhenTheOneInUseHasNone() {
        val tv = list(1); val off = list(2, enabled = false); val films = list(3)
        assertEquals(films, vodPlaylist(tv, listOf(tv, off, films), Kind.MOVIE, listOf(2L, 3L)))
    }

    @Test fun theOneInUseWhileNoneHasAny() {
        val tv = list(1); val other = list(2)
        assertEquals(tv, vodPlaylist(tv, listOf(tv, other), Kind.SERIES, emptyList()))
        assertEquals(other, vodPlaylist(list(1, contentOff = "SERIES"), listOf(other), Kind.SERIES, emptyList()))
    }
}
