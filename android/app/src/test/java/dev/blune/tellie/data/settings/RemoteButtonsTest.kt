package dev.blune.tellie.data.settings

import android.view.KeyEvent
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Settings › Remote: a spare or colour button can be given an action; the buttons that move around the app cannot. */
class RemoteButtonsTest {
    @Test fun savedAndReadBack_unknownOnesDropped() {
        val buttons = mapOf(KeyEvent.KEYCODE_PROG_RED to RemoteAction.LAST_CHANNEL, KeyEvent.KEYCODE_PROG_GREEN to RemoteAction.RECORD)
        assertEquals(buttons, parseRemoteButtons(encodeRemoteButtons(buttons)))
        assertEquals(emptyMap<Int, RemoteAction>(), parseRemoteButtons(""))
        assertEquals(mapOf(5 to RemoteAction.HOME), parseRemoteButtons("5:HOME,6:GONE,nonsense,:,7:"))
    }

    @Test fun colourButtonsAreAssignable_theOnesThatMoveAroundOrPlayAreNot() {
        assertTrue(assignableKey(KeyEvent.KEYCODE_PROG_RED))
        assertTrue(assignableKey(KeyEvent.KEYCODE_GUIDE))
        listOf(KeyEvent.KEYCODE_DPAD_CENTER, KeyEvent.KEYCODE_BACK, KeyEvent.KEYCODE_VOLUME_UP, KeyEvent.KEYCODE_HOME,
            KeyEvent.KEYCODE_CHANNEL_UP, KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE).forEach { assertFalse("key $it", assignableKey(it)) }
    }

    @Test fun infoButtonCanOpenProgrammeInfo() {
        assertTrue(assignableKey(KeyEvent.KEYCODE_INFO))
        assertEquals(RemoteAction.PROGRAMME_INFO, suggestedAction(KeyEvent.KEYCODE_INFO))
        val buttons = mapOf(KeyEvent.KEYCODE_PROG_BLUE to RemoteAction.PROGRAMME_INFO)
        assertEquals(buttons, parseRemoteButtons(encodeRemoteButtons(buttons)))
    }

    @Test fun guideButtonCanOpenTheTvGuide() {
        assertTrue(assignableKey(KeyEvent.KEYCODE_GUIDE))
        assertEquals(RemoteAction.GUIDE, suggestedAction(KeyEvent.KEYCODE_GUIDE))
        val buttons = mapOf(KeyEvent.KEYCODE_PROG_RED to RemoteAction.GUIDE)
        assertEquals(buttons, parseRemoteButtons(encodeRemoteButtons(buttons)))
    }

    @Test fun numberButtonsAreAssignableOnlyWhenTheyDoNotChangeChannel() {
        val s = AppSettings(remoteButtons = "${KeyEvent.KEYCODE_1}:HOME")
        assertEquals(emptyMap<Int, RemoteAction>(), activeRemoteButtons(s.copy(numberButtonsForChannels = true)))
        assertEquals(mapOf(KeyEvent.KEYCODE_1 to RemoteAction.HOME), activeRemoteButtons(s.copy(numberButtonsForChannels = false)))
    }
}
