package dev.blune.tellie.ui

import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.InputMode
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalInputModeManager
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.tv.material3.Icon
import androidx.tv.material3.Text
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.ink
import kotlinx.coroutines.delay

/** Alternative UI: opens the side menu, for what can't leave Left to [SideMenuHost] (a text field swallows it). Null in the classic look. */
val LocalOpenMenu = staticCompositionLocalOf<(() -> Unit)?> { null }

private val MENU_WIDTH = 190.dp

/**
 * Alternative UI, as TiviMate's: the menu is put away, and Left from a page's left edge (or a tap on the handle there)
 * slides it over the page. Right closes it; the page keeps its focus meanwhile, as the menu is a window of its own.
 * With [enabled] off the page is shown as it is.
 */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
fun SideMenuHost(enabled: Boolean, open: Boolean, onOpen: (Boolean) -> Unit, selected: Tab, tabs: List<Tab>, onSelect: (Tab) -> Unit,
                 /** Back while the menu is open: the app's usual Back on its menu. */ onBack: () -> Unit,
                 /** Under the entries (the clock). */ footer: @Composable () -> Unit = {},
                 /** Over the dimmed page (the exit hint). */ over: @Composable BoxScope.() -> Unit = {}, content: @Composable () -> Unit) {
    val focus = LocalFocusManager.current
    val page = remember { FocusRequester() }
    val handle = remember { FocusRequester() }
    var pageFocused by remember { mutableStateOf(false) }
    val mode = LocalInputModeManager.current.inputMode
    // A page that takes no focus (nothing on it) leaves it to the handle, so a remote can always reach the menu.
    // Only on a new page, not as the menu closes (the page kept its focus), and not by touch, where nothing is selected.
    if (enabled) LaunchedEffect(selected, mode) {
        if (mode != InputMode.Keyboard) return@LaunchedEffect
        delay(300) // pages claim their own focus first
        repeat(5) { if (pageFocused) return@LaunchedEffect; runCatching { page.requestFocus() }; delay(200) }
        if (!pageFocused) runCatching { handle.requestFocus() }
    }
    Box(Modifier.fillMaxSize()) {
        // Only Left that nothing on the page used gets here.
        Box(if (enabled) Modifier.focusRequester(page).onFocusChanged { pageFocused = it.hasFocus }.focusGroup().onKeyEvent { e ->
            if (e.key != Key.DirectionLeft || e.type != KeyEventType.KeyDown) return@onKeyEvent false
            if (!focus.moveFocus(FocusDirection.Left) && e.nativeKeyEvent.repeatCount == 0) onOpen(true)
            true
        } else Modifier, propagateMinConstraints = true) {
            CompositionLocalProvider(LocalOpenMenu provides if (enabled) ({ onOpen(true) }) else null, content = content)
        }
        if (!enabled) return@Box
        val colors = LocalTheme.current.colors
        FocusBox(onClick = { onOpen(true) }, modifier = Modifier.align(Alignment.CenterStart).testTag("menu-handle")
            .focusRequester(handle).focusProperties { canFocus = !pageFocused }
            .onPreviewKeyEvent { e -> if (e.key != Key.DirectionLeft) false else { if (e.type == KeyEventType.KeyDown) onOpen(true); true } }) { f ->
            Box(Modifier.size(20.dp, 96.dp).clip(RoundedCornerShape(topEnd = 10.dp, bottomEnd = 10.dp))
                .background(if (f) colors.focus else ink.copy(alpha = .10f)), contentAlignment = Alignment.Center) {
                Text("›", fontSize = 18.sp, color = if (f) colors.onFocus else colors.muted)
            }
        }
        if (open) SideMenu(selected, tabs, onSelect = { onOpen(false); onSelect(it) }, onClose = { onOpen(false) }, onBack = onBack, footer = footer, over = over)
    }
}

@Composable
private fun SideMenu(selected: Tab, tabs: List<Tab>, onSelect: (Tab) -> Unit, onClose: () -> Unit, onBack: () -> Unit, footer: @Composable () -> Unit, over: @Composable BoxScope.() -> Unit) {
    val density = LocalDensity.current // a dialog would fall back to the system's
    Dialog(onDismissRequest = onBack, properties = DialogProperties(usePlatformDefaultWidth = false, dismissOnClickOutside = false)) {
        CompositionLocalProvider(LocalDensity provides density) {
            Box(Modifier.fillMaxSize()) {
                Box(Modifier.fillMaxSize().testTag("menu-scrim").pointerInput(Unit) { detectTapGestures { onClose() } })
                var shown by remember { mutableStateOf(false) }
                val x by animateDpAsState(if (shown) 0.dp else -MENU_WIDTH, tween(180), label = "menu")
                val current = remember { FocusRequester() }
                LaunchedEffect(Unit) { shown = true; withFrameNanos { }; runCatching { current.requestFocus() } }
                val order = listOfNotNull(Tab.SEARCH.takeIf { it in tabs }) + tabs.filter { it != Tab.SEARCH }
                val at = selected.takeIf { it in order } ?: order.firstOrNull()
                val colors = LocalTheme.current.colors
                // Closed on Right's release: the page would otherwise get it, and act on it.
                val right = remember { booleanArrayOf(false) }
                Column(
                    Modifier.offset { IntOffset(x.roundToPx(), 0) }.fillMaxHeight().width(MENU_WIDTH).testTag("menu")
                        .background(colors.vodBg).background(colors.panel)
                        .pointerInput(Unit) { detectTapGestures { } } // a tap on the menu itself isn't a tap outside it
                        .onPreviewKeyEvent { e ->
                            when (e.key) {
                                Key.DirectionRight -> { if (e.type == KeyEventType.KeyDown) right[0] = true else if (right[0]) { right[0] = false; onClose() }; true }
                                Key.DirectionLeft -> true
                                else -> false
                            }
                        }
                        .focusGroup().verticalScroll(rememberScrollState()).padding(horizontal = 12.dp, vertical = 22.dp),
                    verticalArrangement = Arrangement.spacedBy(3.dp),
                ) {
                    AppLogo(Modifier.padding(start = 12.dp, bottom = 12.dp).size(30.dp).clip(RoundedCornerShape(8.dp)))
                    order.forEachIndexed { i, t ->
                        FocusBox(onClick = { onSelect(t) }, modifier = Modifier.testTag("menu-${t.name}")
                            .then(if (t == at) Modifier.focusRequester(current) else Modifier)
                            .focusProperties { if (i == 0) up = FocusRequester.Cancel; if (i == order.lastIndex) down = FocusRequester.Cancel }) { f ->
                            val fg = if (f) colors.onFocus else if (t == selected) ink else colors.muted
                            Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp))
                                .background(if (f) colors.focus else if (t == selected) ink.copy(alpha = .12f) else Color.Transparent)
                                .padding(horizontal = 14.dp, vertical = 9.dp), verticalAlignment = Alignment.CenterVertically) {
                                Icon(painterResource(t.icon), contentDescription = null, tint = fg, modifier = Modifier.size(16.dp))
                                Text(tabLabel(t), fontSize = 13.sp, fontWeight = FontWeight.Medium, color = fg, maxLines = 1, modifier = Modifier.padding(start = 12.dp))
                            }
                        }
                    }
                    footer()
                }
                over()
            }
        }
    }
}
