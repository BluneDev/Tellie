package dev.blune.tellie.data.epg

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ShortWordsTest {
    @Test fun aShortenedNameFits() {
        assertEquals(listOf("sky", "sp", "action"), matchWords("SkySp Action HD", playlist = false))
        assertTrue(wordsFit(matchWords("SkySp Action", playlist = false)!!, matchWords("UK: Sky Sports Action", playlist = true)!!))
    }

    @Test fun numbersMustBeTheSame() = assertFalse(wordsFit(listOf("sky", "sports", "1"), listOf("sky", "sports", "10")))
}
