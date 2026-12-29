package dev.blune.tellie.data.repo

import dev.blune.tellie.data.parental.hideAdult
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import dev.blune.tellie.data.catalogue.cleaned
import dev.blune.tellie.data.catalogue.parseStripList
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.CategoryEntity
import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.db.CustomGroupEntity
import dev.blune.tellie.data.db.GroupPlacement
import dev.blune.tellie.data.model.Kind

/** One entry of the live guide's category rail (spec §4.3). */
sealed interface RailEntry {
    val key: String
    val title: String
    /** String resource for a fixed, app-defined title (0 = [title] is data: a category or group name). */
    @get:androidx.annotation.StringRes val titleRes: Int get() = 0

    data object Favourites : RailEntry { override val key = "fav"; override val title = "★ Favourites"; override val titleRes = dev.blune.tellie.R.string.live_rail_favourites }
    data object Recent : RailEntry { override val key = "recent"; override val title = "Recently watched"; override val titleRes = dev.blune.tellie.R.string.live_rail_recent }
    /** Every channel of the shown categories (Settings › All Channels). */
    data object All : RailEntry { override val key = "all"; override val title = "All channels"; override val titleRes = dev.blune.tellie.R.string.live_rail_all }
    /** Every channel with catch-up (#75), whatever its category. */
    data object CatchUp : RailEntry { override val key = "catchup"; override val title = "Catch-up"; override val titleRes = dev.blune.tellie.R.string.live_menu_catchup }
    data class Custom(val group: CustomGroupEntity) : RailEntry {
        override val key get() = "g${group.id}"
        override val title get() = group.name
    }
    /** #124: every playlist category of one [genre] together. */
    data class Genres(val genre: Genre, val categoryIds: List<Long>) : RailEntry {
        override val key get() = "genre:${genre.name}"
        override val title get() = genre.name
        override val titleRes get() = genre.titleRes
    }
    data class Provider(val category: CategoryEntity) : RailEntry {
        override val key get() = "c${category.id}"
        override val title get() = category.name.ifEmpty { "Uncategorised" }
        override val titleRes get() = if (category.name.isEmpty()) dev.blune.tellie.R.string.live_uncategorised else 0
    }
}

data class RailItem(val entry: RailEntry, val count: Int)

/** All Channels stops here: a much longer list can't be scrolled anyway, and loading it stalls a TV box. */
const val ALL_LIMIT = 5_000

class RailRepository(private val db: AppDatabase) {
    /**
     * Top user categories, Favourites, Recently watched, All channels (when [all]), Catch-up, normal user categories, visible
     * provider categories, bottom user categories (each set in sortOrder, then name); empty entries are left out.
     */
    fun rail(providerId: Long, globalGroups: Boolean = false, all: Boolean = false): Flow<List<RailItem>> = combine(
        db.providerDao().observe(providerId).map { parseStripList(it?.categoryStrip.orEmpty()) }.distinctUntilChanged(),
        railRaw(providerId, globalGroups, all),
    ) { strip, items -> if (strip.isEmpty()) items else items.map { i -> (i.entry as? RailEntry.Provider)?.let { RailItem(RailEntry.Provider(it.category.cleaned(strip)), i.count) } ?: i } }

    private fun railRaw(providerId: Long, globalGroups: Boolean, all: Boolean): Flow<List<RailItem>> = combine(
        combine(db.channelDao().observeFavourites(providerId), db.recentDao().observe(providerId), db.channelDao().observeCatchUpCount(providerId).distinctUntilChanged(), ::Triple),
        if (globalGroups) db.customGroupDao().observeGlobal(providerId) else db.customGroupDao().observe(providerId),
        if (globalGroups) db.customGroupDao().observeCountsAll() else db.customGroupDao().observeCounts(providerId),
        db.categoryDao().observeVisible(providerId, Kind.LIVE).hideAdult(),
        db.channelDao().observeCounts(providerId),
    ) { (favs, recents, catchUp), groups, groupCounts, cats, catCounts ->
        val gn = groupCounts.associate { it.groupId to it.n }
        val cn = catCounts.associate { it.categoryId to it.n }
        buildList {
            fun groupsAt(p: GroupPlacement) = groups.filter { it.placement == p }.forEach { add(RailItem(RailEntry.Custom(it), gn[it.id] ?: 0)) }
            groupsAt(GroupPlacement.TOP)
            add(RailItem(RailEntry.Favourites, favs.size))
            add(RailItem(RailEntry.Recent, recents.size))
            if (all) add(RailItem(RailEntry.All, minOf(ALL_LIMIT, cats.sumOf { cn[it.id] ?: 0 })))
            add(RailItem(RailEntry.CatchUp, catchUp))
            groupsAt(GroupPlacement.NORMAL)
            cats.forEach { add(RailItem(RailEntry.Provider(it), cn[it.id] ?: 0)) }
            groupsAt(GroupPlacement.BOTTOM)
        }.filter { it.count > 0 }
    }

    fun channels(providerId: Long, entry: RailEntry): Flow<List<ChannelEntity>> = when (entry) {
        RailEntry.Favourites -> db.channelDao().observeFavourites(providerId)
        RailEntry.Recent -> db.recentDao().observe(providerId)
        // The shown categories again here: Hide Adult Content goes by name, which the query can't.
        RailEntry.All -> combine(db.categoryDao().observeVisible(providerId, Kind.LIVE).hideAdult(), db.channelDao().observeAllShown(providerId, ALL_LIMIT)) { cats, channels ->
            val shown = cats.mapTo(HashSet()) { it.id }
            channels.filter { it.categoryId in shown }
        }
        RailEntry.CatchUp -> db.channelDao().observeCatchUp(providerId)
        is RailEntry.Custom -> db.customGroupDao().observeChannels(entry.group.id)
        is RailEntry.Provider -> db.channelDao().observeByCategory(entry.category.id)
        is RailEntry.Genres -> if (entry.categoryIds.isEmpty()) kotlinx.coroutines.flow.flowOf(emptyList())
            else combine(entry.categoryIds.map { db.channelDao().observeByCategory(it) }) { it.toList().flatten() }
    }
}

/** #136: the playlist's categories in A–Z order; your categories, Favourites, Recents and Catch-up keep their places. */
fun providerCategoriesAz(items: List<RailItem>): List<RailItem> {
    val az = items.filter { it.entry is RailEntry.Provider }.sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER) { (it.entry as RailEntry.Provider).category.name }).iterator()
    return items.map { if (it.entry is RailEntry.Provider) az.next() else it }
}
