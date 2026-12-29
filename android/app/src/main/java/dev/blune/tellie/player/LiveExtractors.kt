package dev.blune.tellie.player

import android.net.Uri
import androidx.annotation.OptIn
import androidx.media3.common.Format
import androidx.media3.common.util.TimestampAdjuster
import androidx.media3.common.util.UnstableApi
import androidx.media3.extractor.DefaultExtractorsFactory
import androidx.media3.extractor.Extractor
import androidx.media3.extractor.ExtractorsFactory
import androidx.media3.extractor.text.DefaultSubtitleParserFactory
import androidx.media3.extractor.text.SubtitleParser
import androidx.media3.extractor.ts.DefaultTsPayloadReaderFactory
import androidx.media3.extractor.ts.TsExtractor
import androidx.media3.extractor.ts.TsPayloadReader

/** Media3's extractors, with a TS stream's audio description track left out. [captions]: see [DefaultExtractorsFactory.setTsSubtitleFormats]. */
internal fun liveExtractors(captions: List<Format>): ExtractorsFactory = LiveExtractors(captions)

@OptIn(UnstableApi::class)
private class LiveExtractors(private val captions: List<Format>) : ExtractorsFactory {
    private val real = DefaultExtractorsFactory().setTsSubtitleFormats(captions)
    private var subtitles: SubtitleParser.Factory = DefaultSubtitleParserFactory()
    private var transcode = true

    override fun setSubtitleParserFactory(f: SubtitleParser.Factory): ExtractorsFactory { subtitles = f; real.setSubtitleParserFactory(f); return this }
    @Deprecated("Media3's own") @Suppress("DEPRECATION")
    override fun experimentalSetTextTrackTranscodingEnabled(on: Boolean): ExtractorsFactory { transcode = on; real.experimentalSetTextTrackTranscodingEnabled(on); return this }
    override fun createExtractors(): Array<Extractor> = swap(real.createExtractors())
    override fun createExtractors(uri: Uri, headers: Map<String, List<String>>): Array<Extractor> = swap(real.createExtractors(uri, headers))

    private fun swap(all: Array<Extractor>) = Array(all.size) { i -> all[i].let { if (it is TsExtractor) ts() else it } }

    /** Media3's TS extractor as [DefaultExtractorsFactory] builds it, asking [isAudioDescription] about each track. */
    private fun ts(): Extractor {
        val readers = DefaultTsPayloadReaderFactory(0, captions)
        val filtered = object : TsPayloadReader.Factory by readers {
            override fun createPayloadReader(streamType: Int, esInfo: TsPayloadReader.EsInfo) =
                if (isAudioDescription(esInfo.descriptorBytes)) null else readers.createPayloadReader(streamType, esInfo)
        }
        return TsExtractor(TsExtractor.MODE_SINGLE_PMT, if (transcode) 0 else TsExtractor.FLAG_EMIT_RAW_SUBTITLE_DATA, subtitles,
            TimestampAdjuster(0), filtered, TsExtractor.DEFAULT_TIMESTAMP_SEARCH_BYTES)
    }
}

/**
 * Some UK channels announce an audio description track that sends nothing, and Media3 doesn't start until every track has sent
 * something, so the channel never played. Such a track (DVB: ISO 639 audio type 3, or a supplementary audio descriptor saying
 * audio description) is left out. shortcut: it can't be picked as a track either; add a setting if anyone asks for it.
 */
internal fun isAudioDescription(d: ByteArray): Boolean {
    var i = 0
    while (i + 2 <= d.size) {
        val tag = d[i].toInt() and 0xFF; val len = d[i + 1].toInt() and 0xFF; val body = i + 2
        if (body + len > d.size) return false
        if (tag == 0x0A) { var k = body; while (k + 4 <= body + len) { if (d[k + 3].toInt() and 0xFF == 0x03) return true; k += 4 } }
        if (tag == 0x7F && len >= 2 && d[body].toInt() and 0xFF == 0x06 && (d[body + 1].toInt() shr 2 and 0x1F) == 0x01) return true
        i = body + len
    }
    return false
}
