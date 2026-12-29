package dev.blune.tellie.data.repo

import dev.blune.tellie.data.model.Category
import dev.blune.tellie.data.model.Channel
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.Movie
import dev.blune.tellie.data.model.MovieDetail
import dev.blune.tellie.data.model.Series
import dev.blune.tellie.data.model.SeriesDetail
import dev.blune.tellie.data.source.PlaylistSource

class FakeSource(
    var liveCats: List<Category> = emptyList(),
    var channels: List<Channel> = emptyList(),
    var vodCats: List<Category> = emptyList(),
    var movieList: List<Movie> = emptyList(),
    var seriesCats: List<Category> = emptyList(),
    var seriesList: List<Series> = emptyList(),
    var epg: List<String> = emptyList(),
    var skippedCount: Int = 0,
    var headerEpg: List<String> = emptyList(),
) : PlaylistSource {
    override suspend fun headerEpgUrls() = headerEpg
    override suspend fun skipped() = skippedCount
    override suspend fun liveCategories() = liveCats
    override suspend fun liveChannels() = channels
    override suspend fun vodCategories() = vodCats
    override suspend fun movies() = movieList
    override suspend fun movieDetail(id: String): MovieDetail = error("unused")
    override suspend fun seriesCategories() = seriesCats
    override suspend fun series() = seriesList
    override suspend fun seriesDetail(id: String): SeriesDetail = error("unused")
    override fun epgUrls() = epg
}

fun live(id: String, name: String) = Category(id, name, Kind.LIVE)

fun channel(id: String, name: String, cat: String? = "5", number: Int? = null, logo: String? = null) =
    Channel(id, cat, name, logo = logo, number = number, tvgId = null, streamUrl = "http://h/live/u/p/$id.ts")
