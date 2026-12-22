package dev.blune.tellie.data.settings

import dev.blune.tellie.data.db.ChannelEntity
import dev.blune.tellie.data.repo.GuideProgramme

/** The Home page's content rows, in the default order. */
val HOME_ROWS = listOf("continue", "sport", "favourites", "soon", "tonight", "recent")

/** The rows top to bottom: the saved order ([AppSettings.homeRows]), unknown keys dropped and any missing row added at the end. */
fun homeRowOrder(saved: String): List<String> {
    val known = saved.split(',').filter { it in HOME_ROWS }.distinct()
    return known + HOME_ROWS.filter { it !in known }
}

/** The rows with [key] moved to [position] (1 = the top), as saved. */
fun moveHomeRow(saved: String, key: String, position: Int): String {
    val order = homeRowOrder(saved).toMutableList()
    if (order.remove(key)) order.add((position - 1).coerceIn(0, order.size), key)
    return order.joinToString(",")
}

/** This evening, 7 pm to midnight where the TV is. */
fun evening(now: Long, zone: java.time.ZoneId = java.time.ZoneId.systemDefault()): Pair<Long, Long> =
    java.time.Instant.ofEpochMilli(now).atZone(zone).toLocalDate().let { d ->
        d.atTime(19, 0).atZone(zone).toInstant().toEpochMilli() to d.plusDays(1).atStartOfDay(zone).toInstant().toEpochMilli()
    }

/** Each of [channels]' first programme of 20 minutes or more starting from [from] until [until], soonest first. */
fun startingIn(guide: Map<Long, List<GuideProgramme>>, channels: List<ChannelEntity>, from: Long, until: Long): List<Pair<ChannelEntity, GuideProgramme>> =
    channels.distinctBy { it.id }.mapNotNull { ch ->
        guide[ch.id]?.filter { it.start >= from && it.start < until && it.stop - it.start >= 20 * 60_000L }?.minByOrNull { it.start }?.let { ch to it }
    }.sortedBy { it.second.start }.take(20)
