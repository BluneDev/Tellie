package dev.blune.tellie.data.sync

import org.junit.Assert.assertEquals
import org.junit.Test
import dev.blune.tellie.data.db.ProviderType

class SyncHistoryTest {
    @Test fun `reads what Tellie for Windows sends`() {
        val h = decodeHistory("""{"since":4,"now":0,"playlists":[{"type":"XTREAM","url":"http://h:8000","login":"55579b557896d0ce1764c47fed644f9b35f58bad620674af23f356d80ed0c503","name":"P",
            "progress":[{"kind":"SERIES","remoteId":"7","episode":"S1E2","positionMs":10,"durationMs":20,"updatedAt":30,"completed":false}],
            "recent":[{"channel":"c1","watchedAt":5}]}]}""")
        assertEquals(4, h.since)
        assertEquals("S1E2", h.playlists[0].progress[0].episode)
        assertEquals(HRecent("c1", 5), h.playlists[0].recent[0])
        assertEquals(loginHash("anna"), h.playlists[0].login)
    }

    @Test fun `an Xtream server is the same however its address was typed`() {
        val want = "http://h.example:8000"
        for (typed in listOf("h.example:8000", "http://H.example:8000/", "http://h.example:8000/player_api.php?x=1"))
            assertEquals(want, historyAddress(ProviderType.XTREAM, typed))
        assertEquals("http://h.example", historyAddress(ProviderType.XTREAM, "http://h.example:80/"))
        assertEquals("https://h.example", historyAddress(ProviderType.XTREAM, "https://h.example:443"))
    }

    @Test fun `no login is no hash`() {
        assertEquals("", loginHash(null))
        assertEquals("", loginHash(""))
    }
}
