package dev.blune.tellie.ui.settings

import org.junit.Assert.assertEquals
import org.junit.Test

class SettingsBoxesTest {
    @Test
    fun the_panels_are_listed_box_by_box() {
        assertEquals(
            listOf(
                SettingsBox.CONTENT to listOf("PLAYLISTS", "CHANNELS", "TMDB", "BACKUP"),
                SettingsBox.WATCHING to listOf("LIVE", "EPG", "VOD", "SPORTS", "PICTURE", "RECORDING"),
                SettingsBox.GENERAL to listOf("APPEARANCE", "REMOTE", "PARENTAL", "SYSTEM", "ABOUT"),
            ),
            SettingsGroup.entries.groupBy { it.box }.map { (box, groups) -> box to groups.map { it.name } },
        )
    }
}
