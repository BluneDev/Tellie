package dev.blune.tellie.ui

import androidx.activity.ComponentActivity
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.input.InputMode
import androidx.compose.ui.input.InputModeManager
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.platform.LocalInputModeManager
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.assertIsNotFocused
import androidx.compose.ui.test.hasTestTag
import androidx.compose.ui.test.isFocused
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performKeyInput
import androidx.compose.ui.test.pressKey
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.unit.dp
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** Alternative UI: the menu is put away until Left from a page's edge (or a tap on its handle) slides it out. */
@RunWith(RobolectricTestRunner::class)
@Config(qualifiers = "w960dp-h540dp-mdpi")
@OptIn(ExperimentalComposeUiApi::class, ExperimentalTestApi::class)
class SideMenuTest {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()
    private lateinit var mode: InputModeManager
    private var open by mutableStateOf(false)
    private val chosen = mutableListOf<Tab>()
    private var backs = 0
    private val tabs = listOf(Tab.LIVE, Tab.MOVIES, Tab.SETTINGS, Tab.SEARCH)

    /** A page of two items side by side, or of nothing to focus. */
    private fun show(enabled: Boolean = true, items: Boolean = true) {
        rule.setContent {
            mode = LocalInputModeManager.current
            SideMenuHost(enabled, open, { open = it }, Tab.LIVE, tabs, onSelect = { chosen += it }, onBack = { backs++ }) {
                val first = remember { FocusRequester() }
                Box(Modifier.fillMaxSize()) {
                    if (items) Row {
                        for (name in listOf("left", "right")) FocusBox(onClick = {}, modifier = (if (name == "left") Modifier.focusRequester(first) else Modifier).testTag(name)) { Box(Modifier.size(100.dp)) }
                    }
                }
                if (items) LaunchedEffect(mode.inputMode) { first.requestFocus() }
            }
        }
        rule.runOnIdle { mode.requestInputMode(InputMode.Keyboard) }
        settle()
    }
    private fun settle() { rule.mainClock.advanceTimeBy(2_000); rule.waitForIdle() }
    private fun press(k: Key) { rule.onNode(if (open) hasTestTag("menu") else isFocused()).performKeyInput { pressKey(k) }; settle() }
    private fun focused(tag: String) = rule.onNodeWithTag(tag).assertIsFocused()
    private fun item(t: Tab) = "menu-${t.name}"

    @Test fun leftPastTheEdgeOpensTheMenuOnTheCurrentTab() {
        show()
        focused("left")
        press(Key.DirectionLeft)
        assertEquals(true, open)
        focused(item(Tab.LIVE))
    }

    @Test fun leftWithSomethingThereMovesToItAndTheMenuStaysAway() {
        show()
        press(Key.DirectionRight); press(Key.DirectionLeft)
        assertEquals(false, open)
        focused("left")
    }

    @Test fun rightClosesTheMenuAndFocusGoesBackWhereItWas() {
        show()
        press(Key.DirectionRight); focused("right")
        open = true; settle()
        press(Key.DirectionRight)
        assertEquals(false, open)
        focused("right")
    }

    @Test fun upAndDownStayInTheMenuAndOkChooses() {
        show()
        press(Key.DirectionLeft)
        press(Key.DirectionUp); press(Key.DirectionUp) // Search is on top
        focused(item(Tab.SEARCH))
        repeat(6) { press(Key.DirectionDown) }
        focused(item(Tab.SETTINGS))
        press(Key.DirectionCenter)
        assertEquals(listOf(Tab.SETTINGS), chosen)
        assertEquals(false, open)
    }

    @Test fun backInTheMenuIsTheCallersToDecide() {
        show()
        press(Key.DirectionLeft)
        rule.runOnUiThread { org.robolectric.shadows.ShadowDialog.getLatestDialog().onBackPressed() }
        settle()
        assertEquals(1, backs)
    }

    @Test fun theHandleOpensItByTouchAndATapOutsideClosesIt() {
        show()
        rule.onNodeWithTag("menu-handle").performClick(); settle()
        assertEquals(true, open)
        rule.onNodeWithTag("menu-scrim").performClick(); settle()
        assertEquals(false, open)
    }

    @Test fun byTouchNothingIsLeftSelectedOnceTheMenuCloses() {
        show()
        rule.runOnIdle { mode.requestInputMode(InputMode.Touch) }; settle()
        rule.onNodeWithTag("menu-handle").performClick(); settle()
        rule.onNodeWithTag("menu-scrim").performClick(); settle()
        rule.onNodeWithTag("menu-handle").assertIsNotFocused()
    }

    @Test fun offThereIsNoHandleAndLeftDoesNothing() {
        show(enabled = false)
        press(Key.DirectionLeft)
        assertEquals(false, open)
        rule.onNodeWithTag("menu-handle").assertDoesNotExist()
    }

    @Test fun onAPageWithNothingToFocusTheHandleStillOpensIt() {
        show(items = false)
        focused("menu-handle")
        press(Key.DirectionCenter)
        assertEquals(true, open)
    }
}

/** A search box keeps Left for its cursor while typed in, but an empty one has nowhere to put it. */
@RunWith(RobolectricTestRunner::class)
@Config(qualifiers = "w960dp-h540dp-mdpi")
@OptIn(ExperimentalComposeUiApi::class, ExperimentalTestApi::class)
class SideMenuSearchTest {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()

    @Test fun leftFromAnEmptyBoxThatWasOpenedForTypingStillOpensTheMenu() {
        lateinit var mode: InputModeManager
        var open = false
        rule.setContent {
            mode = LocalInputModeManager.current
            SideMenuHost(true, false, { open = it }, Tab.MOVIES, listOf(Tab.MOVIES), onSelect = {}, onBack = {}) {
                val field = remember { FocusRequester() }
                dev.blune.tellie.ui.search.SearchBar("", {}, "Search", Modifier.focusRequester(field))
                LaunchedEffect(mode.inputMode) { field.requestFocus() }
            }
        }
        rule.runOnIdle { mode.requestInputMode(InputMode.Keyboard) }
        fun press(k: Key) { rule.onNode(isFocused()).performKeyInput { pressKey(k) }; rule.mainClock.advanceTimeBy(500); rule.waitForIdle() }
        rule.waitForIdle()
        press(Key.DirectionCenter) // typing
        press(Key.DirectionLeft)
        assertEquals(true, open)
    }
}
