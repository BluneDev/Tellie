package dev.blune.tellie.ui.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import dev.blune.tellie.IptvApp
import dev.blune.tellie.R
import dev.blune.tellie.data.settings.AppSettings

/** Movies & Series › Scores and genres from TMDB. Its own function: the settings screen is as large as Android will verify. */
@Composable
internal fun TmdbRows(vm: SettingsViewModel, s: AppSettings) {
    SettingsHeading(R.string.v13_tmdb_heading)
    val refused by (LocalContext.current.applicationContext as IptvApp).container.tmdb.refused.collectAsState()
    EditRow(stringResource(R.string.v13_tmdb_key), stringResource(if (refused) R.string.v13_tmdb_refused else R.string.v13_tmdb_key_expl),
        if (s.tmdbKey.isEmpty()) stringResource(R.string.set_b_not_set) else "••••••", s.tmdbKey, secret = true) { k ->
        vm.setTmdbKey(k.trim())
    }
    if (s.tmdbKey.isEmpty()) return
    SwitchRow(stringResource(R.string.v13_tmdb_ratings), stringResource(R.string.v13_tmdb_ratings_expl), s.tmdbRatings) { on -> vm.update { it.copy(tmdbRatings = on) } }
    SwitchRow(stringResource(R.string.v13_tmdb_genres), stringResource(R.string.v13_tmdb_genres_expl), s.tmdbGenres) { on -> vm.update { it.copy(tmdbGenres = on) } }
    SwitchRow(stringResource(R.string.v13_tmdb_trending), stringResource(R.string.v13_tmdb_trending_expl), s.tmdbTrending) { on -> vm.update { it.copy(tmdbTrending = on) } }
    SwitchRow(stringResource(R.string.v13_tmdb_all), stringResource(R.string.v13_tmdb_all_expl), s.tmdbAllPlaylists) { on -> vm.update { it.copy(tmdbAllPlaylists = on) } }
}
