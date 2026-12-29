package dev.blune.tellie.data.net

import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.OkHttpClient
import java.net.Socket
import java.security.KeyStore
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLEngine
import javax.net.ssl.SSLSocket
import javax.net.ssl.TrustManagerFactory
import javax.net.ssl.X509ExtendedTrustManager
import javax.net.ssl.X509TrustManager

/**
 * IPTV panels often serve HTTPS with a certificate nobody signed. A playlist can be told to accept it; this holds those
 * playlists' hosts. The system's check runs first, and every other server is checked as usual.
 */
object CertificateTrust {
    @Volatile private var hosts = emptySet<String>()

    private fun hostsOf(addresses: List<String>) = addresses.mapNotNull { it.trim().toHttpUrlOrNull()?.host }.toSet()

    /** Replaces the allowed hosts with those of these addresses. */
    fun set(addresses: List<String>) { hosts = hostsOf(addresses) }

    /** A playlist about to be loaded: allowed at once, before the database has said so. */
    fun add(addresses: List<String>) { hosts = hosts + hostsOf(addresses) }

    fun allows(host: String?) = host != null && host.lowercase() in hosts

    private val system: X509TrustManager by lazy {
        TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm()).apply { init(null as KeyStore?) }
            .trustManagers.filterIsInstance<X509TrustManager>().first()
    }

    // Extended, so the platform hands over the connection, and with it the host being asked.
    private class Trust(private val accepts: (String?) -> Boolean) : X509ExtendedTrustManager() {
        private val extended = system as? X509ExtendedTrustManager
        private inline fun check(host: String?, strict: () -> Unit) {
            try { strict() } catch (e: CertificateException) { if (!accepts(host)) throw e }
        }
        override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) = check(null) { system.checkServerTrusted(chain, authType) }
        override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String, socket: Socket?) =
            check((socket as? SSLSocket)?.handshakeSession?.peerHost) { extended?.checkServerTrusted(chain, authType, socket) ?: system.checkServerTrusted(chain, authType) }
        override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String, engine: SSLEngine?) =
            check(engine?.peerHost) { extended?.checkServerTrusted(chain, authType, engine) ?: system.checkServerTrusted(chain, authType) }
        override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = system.checkClientTrusted(chain, authType)
        override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String, socket: Socket?) = system.checkClientTrusted(chain, authType)
        override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String, engine: SSLEngine?) = system.checkClientTrusted(chain, authType)
        override fun getAcceptedIssuers(): Array<X509Certificate> = system.acceptedIssuers
    }

    private fun factory(trust: X509TrustManager) = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }.socketFactory

    /** The app's client: a certificate the system refuses is accepted for an allowed host only. */
    fun apply(builder: OkHttpClient.Builder): OkHttpClient.Builder {
        val trust = Trust(::allows)
        val usual = OkHttpClient().hostnameVerifier
        // Such a certificate rarely names the host it is served on.
        return builder.sslSocketFactory(factory(trust), trust).hostnameVerifier { host, session -> allows(host) || usual.verify(host, session) }
    }

    /** For playing from a playlist that allows it: a stream often moves to another server by address, so any certificate goes. */
    fun anyCertificate(builder: OkHttpClient.Builder): OkHttpClient.Builder {
        val trust = Trust { true }
        return builder.sslSocketFactory(factory(trust), trust).hostnameVerifier { _, _ -> true }
    }
}
