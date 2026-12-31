package dev.blune.tellie.ui.settings

import dev.blune.tellie.ui.theme.onInk
import dev.blune.tellie.ui.theme.ink
import androidx.compose.foundation.relocation.bringIntoViewRequester
import dev.blune.tellie.data.settings.encodeDpadKeys
import androidx.compose.ui.draw.alpha
import dev.blune.tellie.R
import androidx.annotation.StringRes
import androidx.compose.ui.res.stringResource
import dev.blune.tellie.data.settings.AppSettings
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.theme.LocalGlassBackdrop
import dev.blune.tellie.ui.theme.glass
import dev.blune.tellie.ui.theme.themeBackground
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.key
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import kotlinx.coroutines.launch
import androidx.compose.ui.draw.clip
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.foundation.focusGroup
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import dev.blune.tellie.data.settings.AudioDecoder
import dev.blune.tellie.data.settings.VolumeBoost
import dev.blune.tellie.ui.AppLogo
import dev.blune.tellie.ui.FocusBox

// The groups with many rows, each in its own function: in one, the settings screen grew past what Android will verify.

/** What plays full screen when the app starts: the two settings behind it, as one choice. */
@Composable
private fun PlayOnStartRow(vm: SettingsViewModel, s: AppSettings) {
    val now = if (!s.lastChannelOnStart) 2 else if (s.startOnFavourite) 1 else 0
    val labels = listOf(stringResource(R.string.set_b_play_last), stringResource(R.string.set_b_play_favourite), stringResource(R.string.set_b_play_nothing))
    ChoiceRow(stringResource(R.string.set_b_play_start), stringResource(R.string.set_b_play_start_expl), listOf(0, 1, 2), now, { labels[it] }, default = 1) { pick ->
        vm.update { it.copy(lastChannelOnStart = pick != 2, startOnFavourite = pick == 1) }
    }
}

@Composable
internal fun LiveRows(vm: SettingsViewModel, s: AppSettings, first: Modifier) {
    SettingsHeading(R.string.set_h_playing, top = false)
    SwitchRow(stringResource(R.string.set_b_autoplay_title), stringResource(R.string.set_b_autoplay_expl),
        s.autoplayOnScroll, first) { on -> vm.update { it.copy(autoplayOnScroll = on) } }
    SwitchRow(stringResource(R.string.set_b_ok_full), stringResource(R.string.set_b_ok_full_expl),
        s.okFullScreen) { on -> vm.update { it.copy(okFullScreen = on) } }
    PlayOnStartRow(vm, s)
    SwitchRow(stringResource(R.string.set_b_back_last), stringResource(R.string.set_b_back_last_expl), s.backLastChannel) { on -> vm.update { it.copy(backLastChannel = on) } }
    SwitchRow(stringResource(R.string.set_b_live_badge), stringResource(R.string.set_b_live_badge_expl), s.showLiveBadge) { on -> vm.update { it.copy(showLiveBadge = on) } }
    SettingsHeading(R.string.set_h_playback)
    SwitchRow(stringResource(R.string.set_b_catch_up), stringResource(R.string.set_b_catch_up_expl), s.catchUpOn) { on -> vm.update { it.copy(catchUpOn = on) } }
    ChoiceRow(stringResource(R.string.v13_skip_catchup), stringResource(R.string.v13_skip_catchup_expl), listOf(5, 10, 15, 30, 60), if (s.skipSecondsCatchUp > 0) s.skipSecondsCatchUp else s.skipSeconds,
        { stringResource(R.string.v13_seconds, it) }, default = 10) { v -> vm.update { it.copy(skipSecondsCatchUp = v) } }
    ChoiceRow(stringResource(R.string.v13_skip_live), stringResource(R.string.v13_skip_live_expl), listOf(5, 10, 15, 30, 60), s.skipSecondsLive,
        { stringResource(R.string.v13_seconds, it) }, default = 30) { v -> vm.update { it.copy(skipSecondsLive = v) } }
    SwitchRow(stringResource(R.string.v13_ff_skips), stringResource(R.string.v13_ff_skips_expl), s.liveFfSkips) { on -> vm.update { it.copy(liveFfSkips = on) } }
    SettingsHeading(R.string.set_h_tv_guide)
    ChoiceRow(stringResource(R.string.set_b_guide_timeout), stringResource(R.string.set_b_guide_timeout_expl), listOf(0, 1, 2, 5, 10, 30), s.guideTimeoutMin,
        { if (it == 0) stringResource(R.string.set_b_off) else stringResource(R.string.set_b_minutes, it) }, default = 0) { v -> vm.update { it.copy(guideTimeoutMin = v) } }
}

@Composable
internal fun VodSettingsRows(vm: SettingsViewModel, s: AppSettings, first: Modifier) {
    SwitchRow(stringResource(R.string.set_b_vod_tabs), stringResource(R.string.set_b_vod_tabs_expl), s.vodTabs, first) { on -> vm.update { it.copy(vodTabs = on) } }
    ChoiceRow(stringResource(R.string.set_b_vod_sort), stringResource(R.string.set_b_vod_sort_expl), dev.blune.tellie.data.settings.VodSort.entries, s.vodSort,
        { stringResource(it.labelRes) }, default = AppSettings().vodSort) { v -> vm.update { it.copy(vodSort = v) } }
    SwitchRow(stringResource(R.string.set_b_vod_all_one), stringResource(R.string.set_b_vod_all_one_expl), s.vodAllOneList) { on -> vm.update { it.copy(vodAllOneList = on) } }
    SwitchRow(stringResource(R.string.v13_recent_added), stringResource(R.string.v13_recent_added_expl), s.showRecentlyAdded) { on -> vm.update { it.copy(showRecentlyAdded = on) } }
    SwitchRow(stringResource(R.string.set_b_vod_tidy), stringResource(R.string.set_b_vod_tidy_expl), s.removeTitlePrefixes) { on -> vm.update { it.copy(removeTitlePrefixes = on) } }
    SettingsHeading(R.string.set_h_playback)
    SwitchRow(stringResource(R.string.set_b_autoplay_next), stringResource(R.string.set_b_autoplay_next_expl), s.autoplayNext) { on -> vm.update { it.copy(autoplayNext = on) } }
    SwitchRow(stringResource(R.string.set_b_keep_playing), stringResource(R.string.set_b_keep_playing_expl), s.keepPlayingVod) { on -> vm.update { it.copy(keepPlayingVod = on) } }
    SwitchRow(stringResource(R.string.set_b_title_video), stringResource(R.string.set_b_title_video_expl), s.titlePageVideo) { on -> vm.update { it.copy(titlePageVideo = on) } }
    ChoiceRow(stringResource(R.string.v13_skip_step), stringResource(R.string.v13_skip_step_expl), listOf(5, 10, 15, 30, 60), s.skipSeconds,
        { stringResource(R.string.v13_seconds, it) }, default = 10) { v -> vm.update { it.copy(skipSeconds = v) } }
    SwitchRow(stringResource(R.string.set_b_mark_watched), stringResource(R.string.set_b_mark_watched_expl), s.markWatchedButtons) { on -> vm.update { it.copy(markWatchedButtons = on) } }
    SwitchRow(stringResource(R.string.set_b_external_player), stringResource(R.string.set_b_external_player_expl), s.externalPlayer) { on -> vm.update { it.copy(externalPlayer = on) } }
}

@Composable
internal fun PictureRows(vm: SettingsViewModel, s: AppSettings, first: Modifier, openers: Map<ChannelPage, FocusRequester>, open: (ChannelPage) -> Unit) {
    SettingsHeading(R.string.set_h_picture, top = false)
    SwitchRow(stringResource(R.string.set_b_match_fps), stringResource(R.string.set_b_match_fps_expl),
        s.matchFrameRate, first) { on -> vm.update { it.copy(matchFrameRate = on) } }
    SwitchRow(stringResource(R.string.set_b_restart_video), stringResource(R.string.set_b_restart_video_expl),
        s.restartVideoFullScreen) { on -> vm.update { it.copy(restartVideoFullScreen = on) } }
    SettingsHeading(R.string.set_h_sound)
    ChoiceRow(stringResource(R.string.set_b_audio_decoder), stringResource(R.string.set_b_audio_decoder_expl),
        listOf(AudioDecoder.SOFTWARE, AudioDecoder.HARDWARE), s.audioDecoder,
        { if (it == AudioDecoder.HARDWARE) stringResource(R.string.set_b_hardware) else stringResource(R.string.set_b_software) }, default = AppSettings().audioDecoder) { d -> vm.update { it.copy(audioDecoder = d) } }
    ChoiceRow(stringResource(R.string.set_b_volume_boost), stringResource(R.string.set_b_volume_boost_expl), VolumeBoost.entries.toList(), s.volumeBoost,
        { stringResource(when (it) { VolumeBoost.OFF -> R.string.set_b_boost_off; VolumeBoost.LOW -> R.string.set_b_boost_low; VolumeBoost.MEDIUM -> R.string.set_b_boost_medium; VolumeBoost.HIGH -> R.string.set_b_boost_high }) },
        default = AppSettings().volumeBoost) { v -> vm.update { it.copy(volumeBoost = v) } }
    ChoiceRow(stringResource(R.string.set_b_audio_sync), stringResource(R.string.set_b_audio_sync_expl), (-1000..1000 step 50).toList(), s.audioDelayMs,
        { if (it == 0) stringResource(R.string.set_b_audio_sync_off) else stringResource(R.string.set_b_audio_sync_ms, (if (it > 0) "+" else "") + it) },
        default = AppSettings().audioDelayMs) { v -> vm.update { it.copy(audioDelayMs = v) } }
    SettingsHeading(R.string.set_h_playback)
    ChoiceRow(stringResource(R.string.set_b_buffer), stringResource(R.string.set_b_buffer_expl), listOf(0, 5, 10, 15, 30), s.bufferSeconds,
        { if (it == 0) stringResource(R.string.set_b_buffer_default) else stringResource(R.string.set_b_buffer_s, it) },
        ) { v -> vm.update { it.copy(bufferSeconds = v) } } // no "(Default)" tag: the option is already called Default
    val subs = ChannelPage.SUBTITLES
    SettingRow(stringResource(subs.titleRes), stringResource(subs.explanationRes), "›", Modifier.focusRequester(openers.getValue(subs))) { open(subs) }
}

@Composable
internal fun RemoteRows(vm: SettingsViewModel, s: AppSettings, first: Modifier, openers: Map<ChannelPage, FocusRequester>, open: (ChannelPage) -> Unit) {
    SettingsHeading(R.string.set_h_full_screen, top = false)
    val watching = ChannelPage.WATCHING
    SettingRow(stringResource(watching.titleRes), stringResource(watching.explanationRes), "›", first.focusRequester(openers.getValue(watching))) { open(watching) }
    SettingsHeading(R.string.set_h_tv_guide)
    ChoiceRow(stringResource(R.string.set_b_back_guide), stringResource(R.string.set_b_back_guide_expl),
        listOf(0, 1, 2), if (s.backToFullScreen) 2 else if (s.backToCategories) 1 else 0,
        { stringResource(when (it) { 2 -> R.string.set_b_go_fullscreen; 1 -> R.string.set_b_go_categories; else -> R.string.set_b_go_menu }) }, default = 0) { v ->
        vm.update { it.copy(backToFullScreen = v == 2, backToCategories = v == 1) } }
    SwitchRow(stringResource(R.string.set_b_hold_back), stringResource(R.string.set_b_hold_back_expl), s.holdBackOther) { on -> vm.update { it.copy(holdBackOther = on) } }
    SwitchRow(stringResource(R.string.v13_wrap), stringResource(R.string.v13_wrap_expl), s.wrapChannelList) { on -> vm.update { it.copy(wrapChannelList = on) } }
    SwitchRow(stringResource(R.string.v13_nav_hints), stringResource(R.string.v13_nav_hints_expl), s.showNavHints) { on -> vm.update { it.copy(showNavHints = on) } }
    SwitchRow(stringResource(R.string.set_a_rail_open_on_focus), stringResource(R.string.set_a_rail_open_on_focus_expl), s.railOpenOnFocus) { on -> vm.update { it.copy(railOpenOnFocus = on) } }
    // #129: Off / Up and down / Left and right, kept as the two switches it was built from.
    ChoiceRow(stringResource(R.string.set_a_rail_hold_jump), stringResource(R.string.set_a_rail_hold_jump_expl), listOf(0, 1, 2),
        if (!s.railHoldJump) 0 else if (s.railHoldSides) 2 else 1,
        { stringResource(when (it) { 2 -> R.string.set_a_rail_hold_sides; 1 -> R.string.set_a_rail_hold_updown; else -> R.string.set_b_off }) }, default = 1,
    ) { v -> vm.update { it.copy(railHoldJump = v != 0, railHoldSides = v == 2) } }
    RemoteButtonRows(vm, s)
}

@Composable
internal fun SystemRows(vm: SettingsViewModel, s: AppSettings, first: Modifier) {
    SettingsHeading(R.string.set_h_android_tv, top = false)
    StartOnBootRow(s.startOnBoot, first) { on -> vm.update { it.copy(startOnBoot = on) } }
    SwitchRow(stringResource(R.string.set_b_home_live), stringResource(R.string.set_b_home_live_expl), s.homeLive) { on -> vm.update { it.copy(homeLive = on) } }
    SwitchRow(stringResource(R.string.set_b_home_vod), stringResource(R.string.set_b_home_vod_expl), s.homeVod) { on -> vm.update { it.copy(homeVod = on) } }
    SettingsHeading(R.string.set_h_general)
    LanguageChoiceRow()
    var confirmHistory by androidx.compose.runtime.remember { androidx.compose.runtime.mutableStateOf(false) }
    val historyCleared = stringResource(R.string.set_b_clear_history)
    val cleared = stringResource(R.string.set_b_history_cleared)
    SettingRow(historyCleared,
        stringResource(if (confirmHistory) R.string.set_b_clear_history_confirm else R.string.set_b_clear_history_expl), null,
    ) { if (confirmHistory) { vm.clearWatchHistory(); confirmHistory = false; vm.notice.value = cleared } else confirmHistory = true }
    SwitchRow(stringResource(R.string.set_b_confirm_exit), stringResource(R.string.set_b_confirm_exit_expl), s.confirmExit) { on ->
        vm.update { it.copy(confirmExit = on) }
    }
}
