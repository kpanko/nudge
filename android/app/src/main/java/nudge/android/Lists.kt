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

    private fun notDeferred(item: ItemView, today: LocalDate): Boolean =
        item.deferUntil?.let { day(it) <= today } ?: true

    private fun day(text: String): LocalDate = LocalDate.parse(text)

    /** By due date and time, undated last, then by title. */
    private val byDue: Comparator<ItemView> = compareBy<ItemView>(
        { it.due?.date ?: "9999-12-31" },
        { it.due?.time ?: "99" },
    ).thenBy(String.CASE_INSENSITIVE_ORDER) { it.title }
}
