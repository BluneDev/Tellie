package dev.blune.tellie.data.backup

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.time.LocalDateTime

class SafetyBackupTest {
    @get:Rule val tmp = TemporaryFolder()

    @Test fun nameSortsByTime() {
        val a = safetyBackupName(LocalDateTime.of(2026, 12, 19, 9, 5, 1))
        val b = safetyBackupName(LocalDateTime.of(2026, 12, 19, 10, 0, 0))
        assertEquals("tellie-before-update-2026-12-19-090501.json", a)
        assertTrue(a < b)
    }

    @Test fun keepsTheNewestFiveAndLeavesOtherFilesAlone() {
        (1..8).forEach { tmp.root.resolve(safetyBackupName(LocalDateTime.of(2026, 12, it, 12, 0))).writeText("{}") }
        tmp.root.resolve("my-own-backup.json").writeText("{}")
        pruneSafetyBackups(tmp.root)
        val left = tmp.root.list()!!.sorted()
        assertEquals(6, left.size)
        assertTrue("my-own-backup.json" in left)
        assertTrue(safetyBackupName(LocalDateTime.of(2026, 12, 4, 12, 0)) in left)
        assertTrue(safetyBackupName(LocalDateTime.of(2026, 12, 3, 12, 0)) !in left)
    }
}
