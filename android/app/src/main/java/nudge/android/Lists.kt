package nudge.android

import java.time.LocalDate

/**
 * The lists the app shows, worked out from the copy. Items completed
 * on the phone and not yet sent ([hidden]) are left out.
 */
object Lists {
    /**
     * Overdue and due today, earliest first, leaving out Someday/maybe
     * and items deferred past [today], as the server's Today view does.
     */
    fun today(
        copy: LocalCopy,
        today: LocalDate,
        hidden: Set<String> = emptySet(),
    ): List<ItemView> =
        copy.items
            .filter { it.id !in hidden }
            .filter { item -> item.due?.let { day(it.date) <= today } == true }
            .filter { it.list != "someday" }
            .filter { item -> notDeferred(item, today) }
            .sortedWith(byDue)

    /**
     * The Today tab as the web app's Today view groups it: Overdue,
     * Today, and Next seven days, leaving out empty groups. Next
     * seven days keeps items deferred past [today], for planning the
     * week (the tab draws them dimmed); the others leave them out.
     */
    fun agenda(
        copy: LocalCopy,
        today: LocalDate,
        hidden: Set<String> = emptySet(),
    ): List<Group> {
        val now = today(copy, today, hidden)
        val week = copy.items
            .filter { it.id !in hidden && it.list != "someday" }
            .filter { item ->
                item.due?.let { day(it.date) }
                    ?.let { it > today && it <= today.plusDays(7) } == true
            }
            .sortedWith(byDue)
        return listOf(
            Group("Overdue", now.filter { day(it.due!!.date) < today }),
            Group("Today", now.filter { day(it.due!!.date) == today }),
            Group("Next seven days", week),
        ).filter { it.items.isNotEmpty() }
    }

    /**
     * Next actions by context, as the web app lists them: contexts
     * by name, then "No context". An item with two contexts is under
     * both.
     */
    fun nextByContext(
        copy: LocalCopy,
        today: LocalDate,
        hidden: Set<String> = emptySet(),
    ): List<Group> {
        val items = nextActions(copy, today, hidden)
        val known = copy.contexts.associateBy { it.id }
        val groups = copy.contexts
            .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER) { it.name })
            .map { context ->
                Group(
                    context.name,
                    items.filter { context.id in it.contextIds },
                    key = "context:" + context.id,
                )
            }
        val none = items.filter { item -> item.contextIds.none { it in known } }
        return (groups + Group("No context", none, key = "none"))
            .filter { it.items.isNotEmpty() }
    }

    /** True if [item] is deferred past [today]: not actionable yet. */
    fun deferred(item: ItemView, today: LocalDate): Boolean =
        !notDeferred(item, today)

    fun inbox(copy: LocalCopy, hidden: Set<String> = emptySet()): List<ItemView> =
        copy.items
            .filter { it.id !in hidden && it.list == "inbox" }
            .sortedWith(byDue)

    /** Next actions, leaving out those deferred past [today]. */
    fun nextActions(
        copy: LocalCopy,
        today: LocalDate,
        hidden: Set<String> = emptySet(),
    ): List<ItemView> =
        copy.items
            .filter { it.id !in hidden && it.list == "nextAction" }
            .filter { item -> notDeferred(item, today) }
            .sortedWith(byDue)

    /** A heading and its rows. */
    data class Group(
        val name: String,
        val items: List<ItemView>,
        /** Unique among the groups shown together, whatever the
         * names (a context may be called "No context"). */
        val key: String = name,
    )

    private fun notDeferred(item: ItemView, today: LocalDate): Boolean =
        item.deferUntil?.let { day(it) <= today } ?: true

    private fun day(text: String): LocalDate = LocalDate.parse(text)

    /** By due date and time, undated last, then by title. */
    private val byDue: Comparator<ItemView> = compareBy<ItemView>(
        { it.due?.date ?: "9999-12-31" },
        { it.due?.time ?: "99" },
    ).thenBy(String.CASE_INSENSITIVE_ORDER) { it.title }
}
