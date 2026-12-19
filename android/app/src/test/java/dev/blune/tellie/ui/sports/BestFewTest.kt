package dev.blune.tellie.ui.sports

import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.repo.GuideProgramme
import org.junit.Assert.assertEquals
import org.junit.Test

class BestFewTest {
    private var next = 1L
    private fun tv(name: String) = OnTv(
        ChannelEntity(id = next++, providerId = 1, categoryId = null, remoteId = name, name = name, logo = null, number = null, tvgId = null, streamUrl = "http://x/$name"),
        GuideProgramme("Game", null, null, 0, 1))

    @Test fun theSameChannelListedAgainCountsOnceWithItsSharpestCopy() {
        val r = bestFew(listOf(tv("UK: TNT Sports 1"), tv("UK: TNT Sports 1 HD"), tv("UK: TNT Sports 1 4K"), tv("UK: Sky Sports Main Event")))
        assertEquals(listOf("UK: TNT Sports 1 4K", "UK: Sky Sports Main Event"), r.map { it.ch.name })
    }

    @Test fun anotherCountrysCopyStaysSeparate() {
        assertEquals(2, bestFew(listOf(tv("UK: Sky Sport Mix"), tv("DE: Sky Sport Mix"))).size)
    }

    @Test fun noMoreThanFiveAndTheOrderOfRelevanceHolds() {
        val r = bestFew((1..8).map { tv("Channel $it") })
        assertEquals((1..5).map { "Channel $it" }, r.map { it.ch.name })
    }
}
