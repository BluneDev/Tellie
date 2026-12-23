package dev.blune.tellie.ui.settings

import dev.blune.tellie.ui.theme.ink
import dev.blune.tellie.R
import androidx.compose.ui.res.stringResource
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.launch
import dev.blune.tellie.data.sync.FollowerBox
import dev.blune.tellie.data.sync.FoundBox
import dev.blune.tellie.data.sync.PAIR_MS
import dev.blune.tellie.data.sync.SyncManager
import dev.blune.tellie.data.sync.SyncRole
import dev.blune.tellie.data.update.ScrollText
import dev.blune.tellie.ui.MenuFrame
import dev.blune.tellie.ui.MenuItem
import dev.blune.tellie.ui.clockTime
import dev.blune.tellie.ui.dayDate
import dev.blune.tellie.ui.theme.LocalTheme

private fun whenText(t: Long) = "${dayDate(t)} ${clockTime(t)}"

@Composable
fun syncRoleLabel(r: SyncRole) = stringResource(when (r) { SyncRole.OFF -> R.string.set_b_role_off; SyncRole.MASTER -> R.string.set_b_role_master; SyncRole.FOLLOWER -> R.string.set_b_role_follower })

/** Master: the pairing code on screen, over every screen, until it is used, cancelled or expires. */
@Composable
fun PairingPrompt(sync: SyncManager) {
    val p by sync.pairing.collectAsState()
    val pairing = p ?: return
    LaunchedEffect(pairing) { delay(PAIR_MS); if (sync.pairing.value === pairing) sync.pairing.value = null }
    MenuFrame(stringResource(R.string.set_b_allow_follower, pairing.followerName), onDismiss = { sync.pairing.value = null }) { f ->
        Text(stringResource(R.string.set_b_pair_code_prompt, pairing.followerName), fontSize = 14.sp,
            color = ink, modifier = Modifier.padding(bottom = 10.dp))
        Text(pairing.code.toList().joinToString(" "), fontSize = 40.sp, color = ink, modifier = Modifier.padding(bottom = 14.dp))
        MenuItem(stringResource(R.string.set_b_cancel), Modifier.focusRequester(f)) { sync.pairing.value = null }
    }
}

/**
 * A main box's QR code was scanned. Nothing is sent until Pair is chosen here, and nothing changes until that box's
 * code is typed: a link can come from anywhere. [allowed] asks for the parental PIN where one is set.
 */
@Composable
fun PairLinkPrompt(sync: SyncManager, allowed: suspend () -> Boolean, firstRun: suspend () -> Boolean, onFirstRun: () -> Unit) {
    val linked by sync.linked.collectAsState()
    val box = linked ?: return
    val state by sync.state.collectAsState()
    val scope = rememberCoroutineScope()
    val ctx = androidx.compose.ui.platform.LocalContext.current
    val muted = LocalTheme.current.colors.muted
    var asking by remember(box) { mutableStateOf(false) } // the code, once the main box is showing one
    var message by remember(box) { mutableStateOf<String?>(null) }
    var busy by remember(box) { mutableStateOf(false) }
    val code = remember { FocusRequester() }
    LaunchedEffect(asking) { if (asking) { withFrameNanos { }; runCatching { code.requestFocus() } } }
    val dismiss = { sync.linked.value = null }
    MenuFrame(stringResource(R.string.set_b_follow_q, box.name), onDismiss = dismiss) { f ->
        Text(stringResource(R.string.set_b_pair_replaces), fontSize = 14.sp, color = ink, modifier = Modifier.padding(bottom = 8.dp))
        if (state.role == SyncRole.MASTER) Text(stringResource(R.string.set_b_pair_was_master), fontSize = 14.sp, color = ink, modifier = Modifier.padding(bottom = 8.dp))
        message?.let { Text(it, fontSize = 13.sp, color = muted, modifier = Modifier.padding(bottom = 8.dp)) }
        if (!asking) MenuItem(stringResource(R.string.set_b_pair), Modifier.focusRequester(f)) {
            if (!busy) scope.launch {
                busy = true; message = null
                if (allowed()) { if (sync.hello(box)) asking = true else message = ctx.getString(R.string.set_b_cant_reach, box.name) }
                busy = false
            }
        } else EditRow(stringResource(R.string.set_b_code_shown, box.name), stringResource(R.string.set_b_code_expl), stringResource(R.string.set_b_not_set), "",
            Modifier.focusRequester(code), keyboard = KeyboardType.Number, saveLabel = stringResource(R.string.set_b_pair)) { typed ->
            if (!busy) scope.launch {
                busy = true
                val first = firstRun()
                if (sync.pair(box, typed.trim(), pullNow = !first)) {
                    android.widget.Toast.makeText(ctx, ctx.getString(R.string.set_b_paired, box.name), android.widget.Toast.LENGTH_LONG).show()
                    if (first) onFirstRun()
                    dismiss()
                } else { asking = false; message = ctx.getString(R.string.set_b_wrong_code) }
                busy = false
            }
        }
        MenuItem(stringResource(R.string.set_b_cancel), Modifier) { dismiss() }
    }
}

/** Settings › Backup & sync › Sync. */
@Composable
fun SyncPage(vm: SettingsViewModel, modifier: Modifier, first: FocusRequester, onClose: () -> Unit) {
    BackHandler(onBack = onClose)
    val sync = vm.sync
    val state by sync.state.collectAsState()
    val problem by sync.problem.collectAsState()
    val pulling by sync.pulling.collectAsState()
    val scope = rememberCoroutineScope()
    val ctx = androidx.compose.ui.platform.LocalContext.current
    val muted = LocalTheme.current.colors.muted
    var limits by remember { mutableStateOf<SyncRole?>(null) }
    var setup by remember { mutableStateOf<SyncRole?>(null) }
    var removing by remember { mutableStateOf<FollowerBox?>(null) }
    var listing by remember { mutableStateOf(false) }
    var chosen by remember { mutableStateOf<FoundBox?>(null) }
    var showQr by remember { mutableStateOf(false) }
    val myAddress = remember { dev.blune.tellie.data.support.lanAddress()?.hostAddress }
    val masterRow = remember { FocusRequester() }
    // Rows below come and go; focus parks on a row that is always there first, or it falls to the group list.
    fun parkFirst() = runCatching { first.requestFocus() }
    fun parkMaster() = runCatching { masterRow.requestFocus() }
    LaunchedEffect(Unit) { withFrameNanos { }; runCatching { first.requestFocus() } }
    val m = state.master

    Column(modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Text(stringResource(R.string.set_b_sync_title), fontSize = 20.sp, color = ink, modifier = Modifier.padding(top = 6.dp, bottom = 18.dp))
        ChoiceRow(stringResource(R.string.set_b_role), stringResource(when (state.role) {
                SyncRole.OFF -> R.string.set_b_role_off_expl
                SyncRole.MASTER -> R.string.set_b_role_master_expl
                SyncRole.FOLLOWER -> R.string.set_b_role_follower_expl
            }), SyncRole.entries, state.role, { syncRoleLabel(it) },
            Modifier.focusRequester(first)) { r ->
            if (r == SyncRole.OFF) { listing = false; chosen = null; scope.launch { sync.setRole(r) } } else limits = r
        }
        if (state.role == SyncRole.MASTER) {
            if (myAddress != null) SettingRow(stringResource(R.string.set_b_pair_qr), stringResource(R.string.set_b_pair_qr_expl), null) { showQr = true }
            Text(stringResource(R.string.set_b_followers), fontSize = 16.sp, color = ink, modifier = Modifier.padding(top = 8.dp))
            state.followers.forEach { f ->
                SettingRow(f.name, f.lastSynced?.let { stringResource(R.string.set_b_last_synced, whenText(it)) } ?: stringResource(R.string.set_b_not_synced), stringResource(R.string.set_b_remove)) { removing = f }
            }
            if (state.followers.isEmpty()) Text(stringResource(R.string.set_b_no_followers), fontSize = 14.sp, color = muted)
        }
        if (state.role == SyncRole.FOLLOWER) {
            SettingRow(stringResource(R.string.set_b_master), problem ?: m?.lastSynced?.let { stringResource(R.string.set_b_last_synced, whenText(it)) } ?: if (m != null) stringResource(R.string.set_b_not_synced) else stringResource(R.string.set_b_not_paired),
                (m?.name ?: stringResource(R.string.set_b_choose_box)) + (if (listing) " ▾" else " ›"), Modifier.focusRequester(masterRow)) {
                if (listing) { chosen = null }
                listing = !listing
            }
            if (m != null) Text(stringResource(R.string.set_b_lists_from, m.name), fontSize = 14.sp, color = muted)
            if (listing) {
                Text(stringResource(R.string.set_b_pair_replaces), fontSize = 14.sp, color = muted)
                val found by remember(listing) { if (listing) sync.browse() else flowOf(emptyList()) }.collectAsState(initial = emptyList())
                found.forEach { b ->
                    SettingRow(b.name, stringResource(R.string.set_b_master_on_network), null) {
                        scope.launch {
                            if (sync.hello(b)) chosen = b else { chosen = null; vm.notice(ctx.getString(R.string.set_b_cant_reach, b.name)) }
                        }
                    }
                }
                if (found.isEmpty()) Text(stringResource(R.string.set_b_looking), fontSize = 14.sp, color = muted)
                AddByAddress { b ->
                    if (b == null) vm.notice(ctx.getString(R.string.set_b_bad_address))
                    else scope.launch { if (sync.hello(b)) chosen = b else { chosen = null; vm.notice(ctx.getString(R.string.set_b_cant_reach, b.name)) } }
                }
                chosen?.let { b -> key(b) {
                    EditRow(stringResource(R.string.set_b_code_shown, b.name), stringResource(R.string.set_b_code_expl), stringResource(R.string.set_b_not_set), "", keyboard = KeyboardType.Number, saveLabel = stringResource(R.string.set_b_pair)) { code ->
                        scope.launch {
                            if (sync.pair(b, code.trim())) { parkMaster(); listing = false; chosen = null; vm.notice(ctx.getString(R.string.set_b_paired, b.name)) }
                            else vm.notice(ctx.getString(R.string.set_b_wrong_code))
                        }
                    }
                } }
            }
            if (m != null) {
                SettingRow(stringResource(R.string.set_b_sync_now), stringResource(R.string.set_b_sync_now_expl), null, busy = pulling) { if (!pulling) scope.launch { sync.pull(force = true) } }
                SettingRow(stringResource(R.string.set_b_forget_master), stringResource(R.string.set_b_forget_master_expl, m.name), null) { parkMaster(); scope.launch { sync.forgetMaster() } }
            }
        }
    }

    if (showQr && myAddress != null) MenuFrame(stringResource(R.string.set_b_pair_qr), onDismiss = { showQr = false }) { f ->
        val link = dev.blune.tellie.data.sync.pairLink(myAddress, sync.serverPort, sync.boxName)
        androidx.compose.foundation.layout.Box(Modifier.fillMaxWidth().padding(vertical = 8.dp), contentAlignment = androidx.compose.ui.Alignment.Center) {
            // Drawn at 1 px per module (scaled without smoothing) on white in every theme, or phones can't read it.
            androidx.compose.foundation.Image(remember(link) { qrImage(link) }, contentDescription = stringResource(R.string.set_b_pair_qr),
                filterQuality = androidx.compose.ui.graphics.FilterQuality.None, modifier = Modifier.background(Color.White).padding(16.dp).size(200.dp))
        }
        Text(stringResource(R.string.set_b_pair_qr_expl), fontSize = 14.sp, color = ink, modifier = Modifier.padding(bottom = 8.dp))
        MenuItem(stringResource(R.string.set_b_close), Modifier.focusRequester(f)) { showQr = false }
    }
    limits?.let { r ->
        MenuFrame(stringResource(R.string.set_b_before_sync), onDismiss = { limits = null }) { f ->
            ScrollText(stringResource(R.string.set_b_sync_limits), Modifier.focusRequester(f).padding(bottom = 10.dp))
            MenuItem(stringResource(R.string.set_b_turn_on), Modifier) { limits = null; setup = r; parkFirst(); listing = false; chosen = null; scope.launch { sync.setRole(r) } }
            MenuItem(stringResource(R.string.set_b_cancel), Modifier) { limits = null }
        }
    }
    setup?.let { r ->
        MenuFrame(if (r == SyncRole.MASTER) stringResource(R.string.set_b_setup_follower) else stringResource(R.string.set_b_pair_master), onDismiss = { setup = null }) { f ->
            ScrollText(stringResource(if (r == SyncRole.MASTER) R.string.set_b_master_steps else R.string.set_b_follower_steps), Modifier.focusRequester(f).padding(bottom = 10.dp))
            MenuItem(stringResource(R.string.set_b_ok), Modifier) { setup = null }
        }
    }
    removing?.let { f ->
        MenuFrame(stringResource(R.string.set_b_remove_q, f.name), onDismiss = { removing = null }) { fr ->
            MenuItem(stringResource(R.string.set_b_remove), Modifier.focusRequester(fr)) { removing = null; parkFirst(); scope.launch { sync.removeFollower(f.id) } }
            MenuItem(stringResource(R.string.set_b_cancel), Modifier) { removing = null }
        }
    }
}

/** Pairing with a box that isn't in the list, by the address it shows. */
@Composable
fun AddByAddress(onAddress: (FoundBox?) -> Unit) {
    EditRow(stringResource(R.string.set_b_add_by_address), stringResource(R.string.set_b_add_by_address_expl), null, "",
        keyboard = KeyboardType.Uri, saveLabel = stringResource(R.string.set_b_pair)) { onAddress(dev.blune.tellie.data.sync.typedMaster(it)) }
}
