package dev.blune.tellie.data.repo

import androidx.room.withTransaction
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.map
import dev.blune.tellie.data.catalogue.displayName
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.SortBy
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.settings.SettingsRepository

/** Number from 1 in Each Category: each channel shows its place in the list. Shown only, never saved. */
fun numberedByPlace(list: List<ChannelEntity>): List<ChannelEntity> = list.mapIndexed { i, ch -> ch.copy(customNumber = i + 1) }

/** [ch] with the number [list] shows for it, for the banner over a channel opened from elsewhere (Home, Search); unlisted, as it is. */
fun numberAsIn(ch: ChannelEntity, list: List<ChannelEntity>): ChannelEntity =
    list.firstOrNull { it.id == ch.id }?.takeIf { it.customNumber != ch.customNumber }?.let { ch.copy(customNumber = it.customNumber) } ?: ch

/** The channel a dialled number means while counting from 1: the [n]th of the list. */
fun channelAtPlace(list: List<ChannelEntity>, n: Int): ChannelEntity? = list.getOrNull(n - 1)

/**
 * Sort by (issue #9), shared by the guide and Settings: Playlist, channel number and A–Z are worked out when shown, Manual is the
 * entry's saved order (channel.sortOrder, member order, favourite order).
 */
object ChannelSort {
    fun byName(strip: List<String>) = compareBy(java.text.Collator.getInstance()) { ch: ChannelEntity -> ch.displayName(strip) }
    /** The playlist's order: its channel numbers, then (none, e.g. M3U without tvg-chno) the order it was first listed in. */
    val playlistOrder: Comparator<ChannelEntity> = compareBy(nullsLast<Int>()) { ch: ChannelEntity -> ch.number }.thenBy { it.id }

    fun sorted(list: List<ChannelEntity>, by: SortBy, strip: List<String>): List<ChannelEntity> = when (by) {
        SortBy.MANUAL -> list
        SortBy.PLAYLIST -> list.sortedWith(playlistOrder)
        // The number you gave a channel (Change channel number) stands in for the playlist's; none goes last.
        SortBy.NUMBER -> list.sortedWith(compareBy(nullsLast<Int>()) { ch: ChannelEntity -> ch.customNumber ?: ch.number }.then(byName(strip)))
        SortBy.AZ -> list.sortedWith(byName(strip))
    }

    /** Favourites have no stored choice until one is made: Manual, the order they were added in (new ones at the bottom). */
    fun observe(db: AppDatabase, settings: SettingsRepository, providerId: Long, e: RailEntry): Flow<SortBy> = when (e) {
        RailEntry.Favourites -> settings.settings.map { it.favouritesSortBy ?: SortBy.MANUAL }
        is RailEntry.Custom -> db.customGroupDao().observeSortBy(e.group.id).map { it ?: SortBy.PLAYLIST }
        is RailEntry.Provider -> db.categoryDao().observeSortBy(e.category.id).map { it ?: SortBy.PLAYLIST }
        RailEntry.All, RailEntry.Recent, RailEntry.CatchUp, is RailEntry.Genres -> flowOf(SortBy.MANUAL)
    }.distinctUntilChanged()

    /** Favourites as the screen lists them: what "First Favourite" on start goes by. */
    suspend fun shownFavourites(db: AppDatabase, settings: SettingsRepository, providerId: Long, strip: List<String>): List<ChannelEntity> =
        sorted(db.channelDao().observeFavourites(providerId).first(), observe(db, settings, providerId, RailEntry.Favourites).first(), strip)

    /** Switching to Manual keeps the order now shown, so nothing jumps; the others only change how it's shown. */
    suspend fun set(db: AppDatabase, settings: SettingsRepository, providerId: Long, e: RailEntry, by: SortBy, strip: List<String>) {
        val was = observe(db, settings, providerId, e).first()
        if (by == SortBy.MANUAL && was != SortBy.MANUAL) save(db, providerId, e, sorted(channels(db, providerId, e), was, strip))
        setMode(db, settings, e, by)
    }

    /** Sort A–Z once: an A–Z order saved as the entry's own (Manual), so channels can still be moved after. */
    suspend fun sortOnce(db: AppDatabase, settings: SettingsRepository, providerId: Long, e: RailEntry, strip: List<String>) {
        save(db, providerId, e, sorted(channels(db, providerId, e), SortBy.AZ, strip))
        setMode(db, settings, e, SortBy.MANUAL)
    }

    private suspend fun setMode(db: AppDatabase, settings: SettingsRepository, e: RailEntry, by: SortBy) = when (e) {
        RailEntry.Favourites -> settings.update { it.copy(favouritesSortBy = by) }
        is RailEntry.Custom -> db.customGroupDao().setSortBy(e.group.id, by)
        is RailEntry.Provider -> db.categoryDao().setSortBy(e.category.id, by)
        RailEntry.All, RailEntry.Recent, RailEntry.CatchUp, is RailEntry.Genres -> Unit
    }

    /** A playlist category's channels include hidden ones, so one shown again keeps its place. */
    private suspend fun channels(db: AppDatabase, providerId: Long, e: RailEntry): List<ChannelEntity> = when (e) {
        RailEntry.Favourites -> db.channelDao().observeFavourites(providerId).first()
        is RailEntry.Custom -> db.customGroupDao().observeChannels(e.group.id).first()
        is RailEntry.Provider -> db.channelDao().allByCategory(e.category.id)
        RailEntry.All, RailEntry.Recent, RailEntry.CatchUp, is RailEntry.Genres -> emptyList()
    }

    private suspend fun save(db: AppDatabase, providerId: Long, e: RailEntry, order: List<ChannelEntity>) = db.withTransaction {
        order.forEachIndexed { n, x ->
            when (e) {
                RailEntry.Favourites -> db.favouriteDao().setSortOrder(x.providerId, Kind.LIVE, x.id, n) // Favourites span playlists
                is RailEntry.Custom -> db.customGroupDao().setMemberOrder(e.group.id, x.id, n)
                is RailEntry.Provider -> db.channelDao().setSortOrder(x.id, n)
                RailEntry.All, RailEntry.Recent, RailEntry.CatchUp, is RailEntry.Genres -> Unit
            }
        }
    }
}
