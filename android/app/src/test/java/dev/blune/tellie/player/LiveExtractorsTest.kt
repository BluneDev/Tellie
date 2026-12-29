package dev.blune.tellie.player

import androidx.media3.common.C
import androidx.media3.extractor.DefaultExtractorInput
import androidx.media3.extractor.DiscardingTrackOutput
import androidx.media3.extractor.Extractor
import androidx.media3.extractor.ExtractorOutput
import androidx.media3.extractor.PositionHolder
import androidx.media3.extractor.SeekMap
import androidx.media3.extractor.ts.TsExtractor
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/**
 * Some UK channels announce an audio description track that never sends anything, and Media3 does not start until every
 * track has sent something: the channel never played.
 */
@RunWith(RobolectricTestRunner::class)
class LiveExtractorsTest {
    @Test fun anAudioDescriptionTrackIsLeftOut() = assertEquals(1, audioTracks(stream(0x00, 0x03)))
    @Test fun twoOrdinaryAudioTracksAreBothKept() = assertEquals(2, audioTracks(stream(0x00, 0x00)))

    private fun audioTracks(ts: ByteArray): Int {
        val types = mutableListOf<Int>()
        val extractor = liveExtractors(emptyList()).createExtractors().first { it is TsExtractor }
        extractor.init(object : ExtractorOutput {
            override fun track(id: Int, type: Int) = DiscardingTrackOutput().also { types += type }
            override fun endTracks() = Unit
            override fun seekMap(seekMap: SeekMap) = Unit
        })
        var read = 0
        val input = DefaultExtractorInput({ buffer, offset, length ->
            if (read >= ts.size) C.RESULT_END_OF_INPUT
            else minOf(length, ts.size - read).also { ts.copyInto(buffer, offset, read, read + it); read += it }
        }, 0, C.LENGTH_UNSET.toLong())
        while (extractor.read(input, PositionHolder()) != Extractor.RESULT_END_OF_INPUT) Unit
        return types.count { it == C.TRACK_TYPE_AUDIO }
    }

    /** A programme table with two MP2 audio tracks of the given ISO 639 audio types (3 = audio description). */
    private fun stream(vararg audioTypes: Int): ByteArray {
        val pat = section(0x00, bytes(0x00, 0x01, 0xC1, 0x00, 0x00, 0x00, 0x01, 0xE1, 0x00))
        var tracks = bytes()
        audioTypes.forEachIndexed { i, type -> tracks += bytes(0x03, 0xE1, 0x01 + i, 0xF0, 0x06, 0x0A, 0x04, 'e'.code, 'n'.code, 'g'.code, type) }
        val pmt = section(0x02, bytes(0x00, 0x01, 0xC1, 0x00, 0x00, 0xE1, 0x01, 0xF0, 0x00) + tracks)
        val empty = bytes(0x47, 0x1F, 0xFF, 0x10) + ByteArray(184) { -1 }
        return packet(0x0000, pat) + packet(0x0100, pmt) + empty + empty + empty
    }

    private fun bytes(vararg v: Int) = ByteArray(v.size) { v[it].toByte() }

    private fun section(table: Int, body: ByteArray): ByteArray {
        val head = bytes(table, 0xB0, body.size + 4) + body
        val crc = androidx.media3.common.util.Util.crc32(head, 0, head.size, -1)
        return head + bytes(crc ushr 24, crc ushr 16, crc ushr 8, crc)
    }

    private fun packet(pid: Int, section: ByteArray): ByteArray {
        val p = bytes(0x47, 0x40 or (pid shr 8), pid and 0xFF, 0x10, 0x00) + section
        return p + ByteArray(188 - p.size) { -1 }
    }
}
