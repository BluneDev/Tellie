package dev.blune.tellie.player

/** Counts down to a time, then says so once. The clock is passed in so it tests without waiting. */
class SleepTimer(private val clock: () -> Long) {
    private var at: Long? = null
    private var warned = false

    fun start(afterMs: Long) { at = clock() + afterMs; warned = false }
    fun cancel() { at = null }
    fun remainingMs(): Long? = at?.let { maxOf(0L, it - clock()) }

    /** True exactly once, in the last minute before the time. */
    fun warn(): Boolean {
        val left = remainingMs() ?: return false
        if (warned || left <= 0 || left > 60_000) return false
        warned = true
        return true
    }

    /** True exactly once, when the time has been reached. */
    fun poll(): Boolean {
        val t = at ?: return false
        if (clock() < t) return false
        at = null
        return true
    }
}
