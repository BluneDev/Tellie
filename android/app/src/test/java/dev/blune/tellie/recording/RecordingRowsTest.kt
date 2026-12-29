package dev.blune.tellie.recording

import org.junit.Assert.assertEquals
import org.junit.Test

class RecordingRowsTest {
    private fun row(id: Long, location: String) = RecordingEntity(id = id, providerId = 1, channelId = null, channelName = "One", channelLogo = null, title = "News",
        description = null, scheduledStart = id, scheduledEnd = id, programmeStart = null, status = RecStatus.DONE, storage = RecStorage.SMB, location = location)

    /** The share is read once: a file deleted here came straight back, listed as another box's. */
    @Test fun aDeletedRecordingStaysDeleted() {
        val share = listOf(row(-1, "smb://nas/a.ts"), row(-2, "smb://nas/theirs.ts"))
        val mine = mutableSetOf<String>()
        assertEquals(listOf(5L, -2L), recordingRows(listOf(row(5, "smb://nas/a.ts")), share, mine).map { it.id })
        assertEquals(listOf(-2L), recordingRows(emptyList(), share, mine).map { it.id })
    }
}
