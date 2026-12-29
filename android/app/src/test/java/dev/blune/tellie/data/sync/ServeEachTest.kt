package dev.blune.tellie.data.sync

import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import org.junit.Assert.assertEquals
import org.junit.Test

/** A slow request (a history merge waiting behind a guide import) must not stop another box pairing or pulling. */
class ServeEachTest {
    @Test fun aConnectionArrivingAsTheServerStopsDoesNotThrow() {
        val server = ServerSocket(0, 4, InetAddress.getLoopbackAddress())
        val stopped = Executors.newSingleThreadExecutor().apply { shutdown() }
        Socket(InetAddress.getLoopbackAddress(), server.localPort).use { client ->
            client.soTimeout = 5000
            var thrown: Throwable? = null
            val loop = thread { try { serveEach(server, stopped) { } } catch (e: Throwable) { thrown = e } }
            assertEquals(-1, client.getInputStream().read()) // turned away, closed
            server.close(); loop.join(5000)
            assertEquals(null, thrown)
        }
    }

    @Test fun aSlowRequestDoesNotHoldUpTheNext() {
        val server = ServerSocket(0, 4, InetAddress.getLoopbackAddress())
        val workers = Executors.newFixedThreadPool(4)
        val release = CountDownLatch(1)
        thread(isDaemon = true) {
            serveEach(server, workers) { c ->
                val which = c.getInputStream().read()
                if (which == 1) release.await(10, TimeUnit.SECONDS)
                c.getOutputStream().write(which + 10)
            }
        }
        fun ask(n: Int) = Socket(InetAddress.getLoopbackAddress(), server.localPort).also { it.soTimeout = 5000; it.getOutputStream().write(n) }
        try {
            ask(1).use { slow ->
                ask(2).use { assertEquals(12, it.getInputStream().read()) } // answered while the first still waits
                release.countDown()
                assertEquals(11, slow.getInputStream().read())
            }
        } finally { server.close(); workers.shutdownNow() }
    }
}
