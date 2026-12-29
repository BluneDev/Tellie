package dev.blune.tellie.data.net

import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.tls.HandshakeCertificates
import okhttp3.tls.HeldCertificate
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test
import java.io.IOException

/** A playlist can be told to accept its server's own certificate; every other server is still checked. */
class CertificateTrustTest {
    private val server = MockWebServer().apply {
        // Signed by nobody, and not naming the host it is served on, as panels' certificates usually are.
        useHttps(HandshakeCertificates.Builder().heldCertificate(HeldCertificate.Builder().commonName("panel").build()).build().sslSocketFactory(), false)
        repeat(3) { enqueue(MockResponse().setBody("ok")) }
    }

    @After fun close() { CertificateTrust.set(emptyList()); server.shutdown() }

    private fun OkHttpClient.get() = newCall(Request.Builder().url(server.url("/")).build()).execute().use { it.body!!.string() }

    @Test fun acceptedOnlyForAHostThatWasAllowed() {
        val client = CertificateTrust.apply(OkHttpClient.Builder()).build()
        CertificateTrust.set(listOf("https://elsewhere.example/list.m3u"))
        assertThrows(IOException::class.java) { client.get() }

        CertificateTrust.set(listOf(server.url("/list.m3u").toString()))
        assertEquals("ok", client.get())
    }

    @Test fun thePlayersClientForSuchAPlaylistGoesWhereverTheStreamLands() {
        assertEquals("ok", CertificateTrust.anyCertificate(OkHttpClient.Builder()).build().get())
    }
}
