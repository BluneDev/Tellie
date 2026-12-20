package dev.blune.tellie.player

/** Counts down to a time, then says so once. The clock is passed in so it tests without waiting. */
class SleepTimer(private val clock: () -> Long) {
    private var at: Long? = null

    fun start(afterMs: Long) { at = clock() + afterMs }
    fun cancel() { at = null }
    fun remainingMs(): Long? = at?.let { maxOf(0L, it - clock()) }

    /** True exactly once, when the time has been reached. */
    fun poll(): Boolean {
        val t = at ?: return false
        if (clock() < t) return false
        at = null
        return true
    }
}
