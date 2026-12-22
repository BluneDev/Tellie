package dev.blune.tellie.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import dev.blune.tellie.IptvApp
import dev.blune.tellie.R
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.logos.shownLogo
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.repo.GuideRepository
import dev.blune.tellie.data.sports.Game
import dev.blune.tellie.data.sports.GameState
import dev.blune.tellie.ui.live.LiveViewModel
import dev.blune.tellie.ui.sports.SportsViewModel
import dev.blune.tellie.ui.theme.themeBackground
import dev.blune.tellie.ui.theme.LocalTheme
import dev.blune.tellie.ui.vod.Poster
import dev.blune.tellie.ui.theme.ink
import dev.blune.tellie.ui.vod.VodItem
import dev.blune.tellie.ui.vod.VodViewModel
import dev.blune.tellie.ui.vod.progressFraction
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.first
import java.time.LocalDate

/** The card last opened, so that coming back lands on it. */
private var lastCard: String? = null

/** The Home tab: what is part watched, your favourite and recent channels, and today's sport. */
@Composable
fun HomeScreen(vod: VodViewModel, live: LiveViewModel, sports: SportsViewModel, nav: @Composable () -> Unit,
               onOpen: (VodItem) -> Unit, onChannel: (ChannelEntity) -> Unit, onGame: (Game) -> Unit) {
    val c = (LocalContext.current.applicationContext as IptvApp).container
    val settings by sports.settings.collectAsState()
    val rows by vod.progress.collectAsState()
    val watching by remember(vod) { combine(vod.continueWatchingOf(Kind.MOVIE), vod.continueWatchingOf(Kind.SERIES)) { m, s -> m + s } }.collectAsState(emptyList())
    // Films and series together, the one watched last first.
    val carryOn = remember(watching, rows) { watching.sortedBy { item -> rows.indexOfFirst { it.kind == item.kind && it.itemId == item.id } } }
    val favourites by produceState(emptyList<ChannelEntity>()) {
        val active = c.providerRepository.activeProviderId.first() ?: return@produceState
        c.db.channelDao().observeFavourites(active).collect { value = it.take(20) }
    }
    val recents by live.recents.collectAsState()
    val strip by live.strip.collectAsState()
    val today by produceState(emptyList<Game>(), settings.sportsTab, settings.spoilerFree) {
        value = if (!settings.sportsTab) emptyList() else runCatching { sports.week(sports.gameSports()) }.getOrDefault(emptyList())
            .filter { it.state == GameState.IN || it.state == GameState.PRE && java.time.Instant.ofEpochMilli(it.start).atZone(java.time.ZoneId.systemDefault()).toLocalDate() == LocalDate.now() }
            .take(20)
    }
    val empty = carryOn.isEmpty() && favourites.isEmpty() && recents.isEmpty() && today.isEmpty()
    // The highlight starts on the card last opened, else on the first one.
    val first = carryOn.firstOrNull()?.let { "v${it.kind}${it.id}" } ?: today.firstOrNull()?.let { "g${it.id}" }
        ?: favourites.firstOrNull()?.let { "f${it.id}" } ?: recents.firstOrNull()?.let { "r${it.id}" }
    val all = carryOn.map { "v${it.kind}${it.id}" } + today.map { "g${it.id}" } + favourites.map { "f${it.id}" } + recents.map { "r${it.id}" }
    val target = lastCard?.takeIf { it in all } ?: first
    val focus = remember { FocusRequester() }
    fun on(key: String): Modifier = if (key == target) Modifier.focusRequester(focus) else Modifier
    LaunchedEffect(first != null) { if (first != null) { withFrameNanos { }; runCatching { focus.requestFocus() } } }

    Box(Modifier.fillMaxSize().themeBackground(LocalTheme.current.colors.vodBg)) {
        LazyColumn(Modifier.fillMaxSize().padding(top = 70.dp), contentPadding = PaddingValues(bottom = 30.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            if (empty) item { Text(stringResource(R.string.v13_home_empty), fontSize = 15.sp, color = LocalTheme.current.colors.muted, modifier = Modifier.padding(start = 50.dp, top = 20.dp)) }
            if (carryOn.isNotEmpty()) item("continue") {
                HomeRow(stringResource(R.string.v13_home_continue)) {
                    items(carryOn.take(20), key = { "${it.kind}${it.id}" }) { item ->
                        val key = "v${item.kind}${item.id}"
                        Poster(item, on(key), caption = true, progress = progressFraction(item, rows), height = 150.dp, onFocused = {}) { lastCard = key; onOpen(item) }
                    }
                }
            }
            if (today.isNotEmpty()) item("sport") {
                HomeRow(stringResource(R.string.v13_home_sport)) {
                    items(today, key = { it.id }) { g ->
                        HomeCard("${g.home.name} v ${g.away.name}", if (g.state == GameState.IN) g.detail.ifEmpty { "Live" } else clockTime(g.start), g.league.name, modifier = on("g${g.id}")) { lastCard = "g${g.id}"; onGame(g) }
                    }
                }
            }
            if (favourites.isNotEmpty()) item("favourites") { ChannelRow(stringResource(R.string.v13_home_favourites), favourites, strip, settings, "f", ::on, onChannel) }
            if (recents.isNotEmpty()) item("recent") { ChannelRow(stringResource(R.string.v13_home_recent), recents.take(20), strip, settings, "r", ::on, onChannel) }
        }
        Box(Modifier.padding(start = 24.dp, top = 22.dp)) { nav() }
    }
}

@Composable
private fun HomeRow(title: String, cards: androidx.compose.foundation.lazy.LazyListScope.() -> Unit) {
    Column {
        Text(title, fontSize = 15.sp, fontWeight = FontWeight.SemiBold, color = ink, modifier = Modifier.padding(start = 50.dp, bottom = 8.dp))
        LazyRow(horizontalArrangement = Arrangement.spacedBy(12.dp), contentPadding = PaddingValues(horizontal = 50.dp, vertical = 4.dp), content = cards)
    }
}

/** Channels with what's on each now. */
@Composable
private fun ChannelRow(title: String, channels: List<ChannelEntity>, strip: List<String>, s: dev.blune.tellie.data.settings.AppSettings,
                       prefix: String, on: (String) -> Modifier, onChannel: (ChannelEntity) -> Unit) {
    val c = (LocalContext.current.applicationContext as IptvApp).container
    val now by produceState(emptyMap<Long, String>(), channels) {
        val guide = GuideRepository(c.db)
        val t = System.currentTimeMillis()
        value = channels.groupBy { it.providerId }.flatMap { (provider, list) -> guide.programmes(provider, list, t, t + 1).entries }
            .mapNotNull { (id, programmes) -> programmes.firstOrNull()?.let { id to it.title } }.toMap()
    }
    HomeRow(title) {
        items(channels, key = { it.id }) { ch -> HomeCard(ch.displayName(strip), now[ch.id].orEmpty(), null, shownLogo(ch, s.logoOrder), on(prefix + ch.id)) { lastCard = prefix + ch.id; onChannel(ch) } }
    }
}

@Composable
private fun HomeCard(title: String, detail: String, note: String?, logo: String? = null, modifier: Modifier = Modifier, onClick: () -> Unit) {
    val colors = LocalTheme.current.colors
    FocusBox(onClick = onClick, modifier = modifier) { f ->
        val fg = if (f) colors.onFocus else ink
        Column(Modifier.width(190.dp).height(104.dp).clip(RoundedCornerShape(10.dp)).background(if (f) colors.focus else colors.cell).padding(10.dp),
            verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.Start) {
            if (logo != null) coil.compose.AsyncImage(logo, null, Modifier.height(32.dp).width(80.dp))
            Text(title, fontSize = 13.sp, lineHeight = 16.sp, fontWeight = FontWeight.SemiBold, color = fg, maxLines = if (logo == null) 2 else 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 4.dp))
            if (detail.isNotEmpty()) Text(detail, fontSize = 11.sp, color = fg.copy(alpha = .75f), maxLines = 1, overflow = TextOverflow.Ellipsis)
            note?.let { Text(it, fontSize = 10.sp, color = fg.copy(alpha = .6f), maxLines = 1, overflow = TextOverflow.Ellipsis) }
        }
    }
}
