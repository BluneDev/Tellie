package dev.blune.tellie.player

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Which decoders are rebuilt when the picture moves between the guide and full screen. A rebuild shows black until a key frame. */
class DecoderRestartTest {
    @Test fun mostDecodersAreHandedTheNewSurface() {
        assertFalse(needsNewDecoder("c2.android.avc.decoder", always = false))
        assertFalse(needsNewDecoder("c2.mtk.hevc.decoder", always = false))
        // Android 9 Fire TV: a rebuild there left the picture still for seconds.
        assertFalse(needsNewDecoder("OMX.amlogic.avc.decoder.awesome", always = false))
    }

    @Test fun amlogicCodec2IsRebuilt() = assertTrue(needsNewDecoder("c2.amlogic.avc.decoder", always = false))

    @Test fun theSwitchRebuildsEveryDecoder() = assertTrue(needsNewDecoder("c2.android.avc.decoder", always = true))
}
