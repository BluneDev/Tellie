package dev.blune.tellie.data.db

import kotlinx.coroutines.runBlocking
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ManyChannelsTest {
    /** SQLite takes only so many ids in one statement (999 before Android 11): a whole big category must still hide. */
    @Test
    fun hidingTensOfThousandsAtOnceWorks() = runBlocking {
        val db = inMemoryDb()
        db.channelDao().setHiddenForIds((1L..40_000L).toList(), true)
        db.close()
    }
}
