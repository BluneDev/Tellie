package dev.blune.tellie.data.sports

/**
 * Leagues named in [order] come first, in that order; the rest follow, followed ones first and then as listed.
 * Same rule as Tellie for Windows.
 */
fun orderLeagues(leagues: List<League>, order: List<String>, followed: Set<String>): List<League> =
    leagues.withIndex().sortedWith(
        compareBy<IndexedValue<League>>({ if (it.value.id in order) 0 else 1 }, { order.indexOf(it.value.id).coerceAtLeast(0) },
            { if (it.value.id in followed) 0 else 1 }, { it.index }),
    ).map { it.value }

/**
 * The saved order after [id], one of the [shown] leagues (in the order on screen), is moved to place [to] in that list. Ids of
 * other lists keep their relative order, after the shown ones.
 */
fun moveLeague(order: List<String>, shown: List<String>, id: String, to: Int): List<String> {
    val list = shown.toMutableList()
    if (list.remove(id)) list.add(to.coerceIn(0, list.size), id) else return (shown + order.filter { it !in shown }).distinct()
    return (list + order.filter { it !in shown }).distinct()
}

/** Where a league sorts among sections: its place in the saved [order], else after those, followed ones first (stable, so ties keep their order). */
fun leagueRank(id: String, order: List<String>, followed: Set<String>): Int =
    order.indexOf(id).takeIf { it >= 0 } ?: (order.size + if (id in followed) 0 else 1)
