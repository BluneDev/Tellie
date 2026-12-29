package dev.blune.tellie.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ExternalPlayerTest {
    @Test fun webLinksAndShareFilesOpenInAnotherApp() {
        assertTrue(canOpenExternally("http://host/movie.mkv"))
        assertTrue(canOpenExternally("smb://nas/Media/Films/A.mkv"))
        assertFalse(canOpenExternally("ffmpeg http://portal/ch"))
    }

    @Test fun aShareAddressIsEncodedForTheOtherApp() {
        assertEquals("smb://nas:4450/Media/My%20Films/Caf%C3%A9%20%231.mkv", externalAddress("smb://nas:4450/Media/My Films/Café #1.mkv"))
        assertEquals("http://host/a b", externalAddress("http://host/a b")) // only shares are rewritten
    }
}
