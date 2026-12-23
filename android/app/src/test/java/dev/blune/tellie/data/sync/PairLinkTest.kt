package dev.blune.tellie.data.sync

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** The main box's QR code. A link can come from any web page, so only an address on a home network is taken. */
class PairLinkTest {
    @Test fun aWindowsMainBoxsCodeGivesItsAddressAndName() =
        assertEquals(FoundBox("Living PC & Den", "192.168.1.10", 47810), linkedMaster("tellie://pair?at=192.168.1.10:47810&name=Living%20PC%20%26%20Den"))

    @Test fun whatThisAppPutsInItsOwnCodeReadsBack() {
        listOf("10.0.0.7", "172.20.1.2", "100.101.5.6").forEach { host ->
            assertEquals(FoundBox("TV + soundbar", host, 47810), linkedMaster(pairLink(host, 47810, "TV + soundbar")))
        }
    }

    @Test fun withNoNameTheAddressStandsIn() =
        assertEquals(FoundBox("192.168.1.10:47810", "192.168.1.10", 47810), linkedMaster("tellie://pair?at=192.168.1.10:47810"))

    @Test fun anythingElseIsRefused() {
        listOf("tellie://pair?at=8.8.8.8:47810", "tellie://pair?at=evil.example:47810", "tellie://pair?at=192.168.1.10.evil.example:80",
            "tellie://pair?at=172.32.0.1:47810", "tellie://pair?at=192.168.1.300:47810", "tellie://pair?at=192.168.1.10", "tellie://pair?at=192.168.1.10:70000",
            "tellie://pair", "tellie://other?at=192.168.1.10:47810", "http://pair?at=192.168.1.10:47810", "not a link")
            .forEach { assertNull(it, linkedMaster(it)) }
    }
}
