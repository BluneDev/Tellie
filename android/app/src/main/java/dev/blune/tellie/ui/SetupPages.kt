package dev.blune.tellie.ui

import dev.blune.tellie.ui.theme.onInk
import dev.blune.tellie.ui.theme.ink
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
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
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.tv.material3.Text
import kotlinx.coroutines.launch
import dev.blune.tellie.R
import dev.blune.tellie.data.backup.Backup
import dev.blune.tellie.data.catalogue.countryLabel
import dev.blune.tellie.data.catalogue.languageOf
import dev.blune.tellie.data.catalogue.matchesLanguage
import dev.blune.tellie.data.catalogue.tvLanguage
import dev.blune.tellie.data.db.CountryCount
import dev.blune.tellie.data.sync.FoundBox
import dev.blune.tellie.data.sync.SyncManager
import dev.blune.tellie.data.sync.SyncRole
import dev.blune.tellie.ui.settings.BrowseMode
import dev.blune.tellie.ui.settings.EditRow
import dev.blune.tellie.ui.settings.FolderBrowser
import dev.blune.tellie.ui.settings.PillButton
import dev.blune.tellie.ui.settings.RestoreForm
import dev.blune.tellie.ui.settings.SettingRow
import dev.blune.tellie.ui.settings.SettingsViewModel
import dev.blune.tellie.ui.theme.LocalTheme
import java.util.Locale

/** A language and its countries, for the chips. */
internal class LanguageOption(val language: String, val countries: List<CountryCount>) { val channels = countries.sumOf { it.channels } }

/** A to Z by the name shown, what has none ("Other") last. A collator, so accents don't send a name to the end. */
private fun <T> byName(list: List<T>, locale: Locale, other: (T) -> Boolean, name: (T) -> String): List<T> {
    val collator = java.text.Collator.getInstance(locale)
    return list.sortedWith(compareBy<T> { other(it) }.then(Comparator { a, b -> collator.compare(name(a), name(b)) }))
}

/** The languages among [countries], A to Z by [name] (the English name's translation). */
internal fun languageOptions(countries: List<CountryCount>, locale: Locale = Locale.ENGLISH, name: (String) -> String = { it }): List<LanguageOption> =
    byName(countries.groupBy { languageOf(it.country) }.map { LanguageOption(it.key, it.value) }, locale, { it.language == "Other" }) { name(it.language) }

internal fun countriesByName(countries: List<CountryCount>, locale: Locale, name: (CountryCount) -> String): List<CountryCount> =
    byName(countries, locale, { it.country == null }, name)

/** Select or clear a language: all its countries, unless they all are already. */
internal fun toggled(selected: Set<String?>, countries: List<CountryCount>): Set<String?> =
    countries.mapTo(HashSet()) { it.country }.let { if (selected.containsAll(it)) selected - it else selected + it }

/** languageOf's English name, in the app's language. */
private fun languageName(english: String, locale: Locale): String =
    Locale.getISOLanguages().firstOrNull { Locale(it).getDisplayLanguage(Locale.ENGLISH) == english }?.let { Locale(it).getDisplayLanguage(locale).replaceFirstChar { c -> c.titlecase(locale) } } ?: english

/** A new playlist's languages and countries: the ones switched off are hidden. [onDone] also gets whether the TV's language was matched (the setting of that name). Back goes to Continue, then on. */
@OptIn(ExperimentalComposeUiApi::class, ExperimentalLayoutApi::class)
@Composable
fun CountriesScreen(state: FormState, onDone: (shown: Set<String?>?, matchTv: Boolean) -> Unit) {
    val countries = state.countries ?: return
    val colors = LocalTheme.current.colors
    val locale = LocalConfiguration.current.locales[0]
    val other = stringResource(R.string.pl_other)
    var selected by remember { mutableStateOf(countries.filter { !it.hidden }.mapTo(HashSet()) { it.country } as Set<String?>) }
    val languages = remember(locale) { languageOptions(countries, locale) { if (it == "Other") other else languageName(it, locale) } }
    val names = remember(locale) { languages.associate { it.language to if (it.language == "Other") other else languageName(it.language, locale) } }
    // "lang:" has no country of its own: named by its language, as more than one can be listed.
    fun shown(o: CountryCount): String = o.country.let { code ->
        when { code == null -> other; code.startsWith("lang:") -> names.getValue(languageOf(code)); ':' in code -> countryLabel(code); else -> Locale("", code).getDisplayCountry(locale) }
    }
    val sorted = remember(locale) { countriesByName(countries, locale, ::shown) }
    val tv = remember { countries.map { it.country }.filterTo(HashSet()) { matchesLanguage(it, tvLanguage()) } as Set<String?> }
    var matched by remember { mutableStateOf(false) }
    val first = remember { FocusRequester() }
    val next = remember { FocusRequester() }
    var onNext by remember { mutableStateOf(false) }
    // Chips changed since: no longer the TV's language.
    fun done() = onDone(selected.ifEmpty { null }, matched && selected == tv)
    LaunchedEffect(Unit) { withFrameNanos { }; runCatching { (if (tv.isEmpty()) next else first).requestFocus() } }
    BackHandler { if (onNext) done() else runCatching { next.requestFocus() } }

    @Composable fun Title(res: Int) = Text(stringResource(res), fontSize = 15.sp, fontWeight = FontWeight.SemiBold, color = ink, modifier = Modifier.padding(top = 6.dp))

    Column(Modifier.fillMaxSize().padding(horizontal = 48.dp, vertical = 24.dp)) {
        Heading(stringResource(R.string.pl_countries_title), stringResource(R.string.pl_countries_expl))
        // Above the chips, so a long list never has to be crossed. Up from any chip lands on Continue.
        FlowRow(Modifier.focusProperties { enter = { if (it == FocusDirection.Up) next else FocusRequester.Default } }.focusGroup().padding(top = 14.dp), horizontalArrangement = Arrangement.spacedBy(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (tv.isNotEmpty()) PillButton(stringResource(R.string.set_a_match_tv_language) + " (" + languageName(tvLanguage(), locale) + ")", Modifier.focusRequester(first)) { selected = tv; matched = true; runCatching { next.requestFocus() } }
            PillButton(stringResource(R.string.pl_continue), Modifier.focusRequester(next).onFocusChanged { onNext = it.isFocused }) { if (selected.isNotEmpty()) done() }
            PillButton(stringResource(R.string.pl_select_all)) { selected = countries.mapTo(HashSet()) { it.country } }
            PillButton(stringResource(R.string.pl_select_none)) { selected = emptySet() }
            Text(if (selected.isEmpty()) stringResource(R.string.pl_choose_one) else stringResource(R.string.pl_selected, selected.size), fontSize = 14.sp, color = colors.muted, modifier = Modifier.align(Alignment.CenterVertically))
        }
        Column(Modifier.weight(1f).padding(top = 10.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Title(R.string.pl_languages)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                languages.forEach { l ->
                    val on = l.countries.count { it.country in selected }
                    SetupChip(names.getValue(l.language), l.channels, on == l.countries.size, on > 0, locale) { selected = toggled(selected, l.countries) }
                }
            }
            Title(R.string.pl_countries)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                sorted.forEach { o ->
                    SetupChip(shown(o), o.channels, o.country in selected, false, locale) { selected = toggled(selected, listOf(o)) }
                }
            }
        }
    }
}

/** One language or country. On its own, so that a selection redraws the chips it changes and not all of them. */
@Composable
private fun SetupChip(text: String, n: Int, on: Boolean, part: Boolean, locale: Locale, onClick: () -> Unit) = FocusBox(onClick) { f ->
    val colors = LocalTheme.current.colors
    val fg = if (f) onInk else if (on) ink else colors.muted
    // The tick has its own place: a chip changing width would move the ones after it.
    Row(Modifier.clip(RoundedCornerShape(16.dp)).background(if (f) ink else if (on) colors.vodCard else ink.copy(alpha = 0.08f))
        .border(1.5.dp, if (on || part) colors.accent else Color.Transparent, RoundedCornerShape(16.dp)).padding(start = 10.dp, end = 14.dp, top = 6.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(if (on) "✓" else if (part) "–" else "", fontSize = 13.sp, fontWeight = FontWeight.Bold, color = fg, modifier = Modifier.width(17.dp))
        Text(text + if (n > 0) "  " + String.format(locale, "%,d", n) else "", fontSize = 14.sp, maxLines = 1, fontWeight = FontWeight.Medium, color = fg)
    }
}

/** First run's pages with rows that come and go: focus parks on Cancel, which stays. */
@Composable
private fun SetupPage(title: String, text: String, message: String?, cancel: FocusRequester, onBack: () -> Unit, rows: @Composable ColumnScope.() -> Unit) {
    Column(Modifier.fillMaxSize().padding(horizontal = 48.dp, vertical = 28.dp)) {
        Heading(title, text)
        message?.let { Text(it, fontSize = 14.sp, color = Color(0xFFFF8A80), modifier = Modifier.padding(top = 8.dp)) }
        Column(Modifier.weight(1f).width(720.dp).padding(top = 14.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(6.dp), content = rows)
        PillButton(stringResource(R.string.set_b_cancel), Modifier.padding(top = 10.dp).focusRequester(cancel), onBack)
    }
}

/** First run: a backup to start from. Its logins are asked for, as in Settings. */
@Composable
fun RestorePage(vm: SettingsViewModel, error: String?, onRestore: (Backup, Map<Int, Pair<String, String>>) -> Unit, onBack: () -> Unit) {
    val files by vm.backupFiles.collectAsState()
    val pending by vm.pendingRestore.collectAsState()
    val status by vm.backupStatus.collectAsState()
    var browsing by remember { mutableStateOf(false) }
    val cancel = remember { FocusRequester() }
    val first = remember { FocusRequester() }
    fun park() { runCatching { cancel.requestFocus() } }
    BackHandler(onBack = onBack)
    // Back from the all files access screen: backups of an earlier install can be listed now.
    LifecycleResumeEffect(Unit) { vm.refreshBackups(); onPauseOrDispose { } }
    LaunchedEffect(files, pending == null, browsing) { if (pending == null && !browsing) { withFrameNanos { }; runCatching { first.requestFocus() } } }
    SetupPage(stringResource(R.string.pl_restore_backup), stringResource(R.string.pl_restore_expl), error ?: status, cancel, onBack) {
        val b = pending
        when {
            b != null -> RestoreForm(b, vm, park = ::park, onRestore = { onRestore(b, it) }) { park(); vm.cancelRestore() }
            browsing -> FolderBrowser(BrowseMode.RESTORE, park = ::park, onClose = { park(); browsing = false }, onFolder = {}, onFile = { vm.openBackup(it) })
            else -> {
                files.forEachIndexed { i, f -> SettingRow(f.name, f.volume, null, if (i == 0) Modifier.focusRequester(first) else Modifier) { park(); vm.openBackup(f) } }
                if (files.isEmpty()) Text(stringResource(R.string.set_b_no_backups), fontSize = 14.sp, color = LocalTheme.current.colors.muted)
                SettingRow(stringResource(R.string.set_b_browse_backup), stringResource(R.string.set_b_browse_backup_expl), "›", if (files.isEmpty()) Modifier.focusRequester(first) else Modifier) { park(); browsing = true }
            }
        }
    }
}

/** First run: this box copies another one (Settings › Backup & sync › Sync on both). */
@Composable
fun FollowerPage(sync: SyncManager, error: String?, onPaired: () -> Unit, onBack: () -> Unit) {
    val scope = rememberCoroutineScope()
    val found by remember { sync.browse() }.collectAsState(initial = emptyList())
    var chosen by remember { mutableStateOf<FoundBox?>(null) }
    var message by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    val cancel = remember { FocusRequester() }
    val code = remember { FocusRequester() }
    val leave = { if (!busy) onBack() } // not in the middle of pairing
    BackHandler(onBack = leave)
    LaunchedEffect(Unit) { withFrameNanos { }; runCatching { cancel.requestFocus() } }
    LaunchedEffect(chosen) { if (chosen != null) { withFrameNanos { }; runCatching { code.requestFocus() } } }
    val wrong = stringResource(R.string.set_b_wrong_code)
    val ctx = androidx.compose.ui.platform.LocalContext.current
    SetupPage(stringResource(R.string.pl_sync_follower), stringResource(R.string.pl_follow_expl), message ?: error, cancel, leave) {
        found.forEach { b -> key(b.name) {
            SettingRow(b.name, stringResource(R.string.set_b_master_on_network), null) {
                if (!busy) scope.launch { busy = true; message = null; if (sync.hello(b)) chosen = b else { chosen = null; message = ctx.getString(R.string.set_b_cant_reach, b.name) }; busy = false }
            }
        } }
        if (found.isEmpty()) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            Spinner(size = 16.dp)
            Text(stringResource(R.string.set_b_looking), fontSize = 14.sp, color = LocalTheme.current.colors.muted)
        }
        dev.blune.tellie.ui.settings.AddByAddress { b ->
            if (b == null) message = ctx.getString(R.string.set_b_bad_address)
            else if (!busy) scope.launch { busy = true; message = null; if (sync.hello(b)) chosen = b else { chosen = null; message = ctx.getString(R.string.set_b_cant_reach, b.name) }; busy = false }
        }
        chosen?.let { b -> key(b) {
            EditRow(stringResource(R.string.set_b_code_shown, b.name), stringResource(R.string.set_b_code_expl), stringResource(R.string.set_b_not_set), "", Modifier.focusRequester(code), keyboard = KeyboardType.Number,
                saveLabel = stringResource(R.string.set_b_pair)) { typed ->
                if (!busy) scope.launch {
                    busy = true
                    sync.setRole(SyncRole.FOLLOWER)
                    if (sync.pair(b, typed.trim(), pullNow = false)) onPaired()
                    else { sync.setRole(SyncRole.OFF); runCatching { cancel.requestFocus() }; chosen = null; message = wrong }
                    busy = false
                }
            }
        } }
    }
}
