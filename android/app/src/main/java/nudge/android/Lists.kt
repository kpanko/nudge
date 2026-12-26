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
     * What the Today tab counts: the items of [today], but not those
     * on a checklist, though they are listed.
     */
    fun todayCount(
        copy: LocalCopy,
        today: LocalDate,
        hidden: Set<String> = emptySet(),
    ): Int {
        val checklists = checklists(copy)
        return today(copy, today, hidden).count { it.projectId !in checklists }
    }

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

    /**
     * Every project as a tree, as the web app's Projects page lists
     * them: by name at each level, each under its parent, with its
     * own open items counted (not those of the projects under it).
     * A project whose parent is not in the copy is shown at the top.
     */
    fun projectTree(
        copy: LocalCopy,
        hidden: Set<String> = emptySet(),
    ): List<ProjectLine> {
        val ids = copy.projects.map { it.id }.toSet()
        val counts = copy.items
            .filter { it.id !in hidden && it.projectId != null }
            .groupingBy { it.projectId!! }
            .eachCount()
        val children = copy.projects.groupBy {
            it.parentId?.takeIf { parent -> parent in ids }
        }
        val lines = mutableListOf<ProjectLine>()
        val seen = mutableSetOf<String>()
        fun add(parent: String?, depth: Int) {
            val level = children[parent].orEmpty()
                .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER) { it.name })
            for (project in level) {
                // A loop in the parents is drawn once, not forever.
                if (!seen.add(project.id)) {
                    continue
                }
                lines += ProjectLine(project, depth, counts[project.id] ?: 0)
                add(project.id, depth + 1)
            }
        }
        add(null, 0)
        return lines
    }

    /**
     * One project's open items by list, in the web app's order and
     * words: Inbox, Next action (Checklist, if it is one), Waiting
     * for, Someday/maybe.
     */
    fun project(
        copy: LocalCopy,
        projectId: String,
        hidden: Set<String> = emptySet(),
    ): List<Group> {
        val items = copy.items
            .filter { it.id !in hidden && it.projectId == projectId }
            .sortedWith(byDue)
        val checklist = projectId in checklists(copy)
        return LIST_NAMES.map { (list, name) ->
            Group(
                if (checklist && list == "nextAction") "Checklist" else name,
                items.filter { it.list == list },
                key = list,
            )
        }.filter { it.items.isNotEmpty() }
    }

    /**
     * What a row says under its title: [first] if given, the due
     * date, the deadline, [project] and whether it repeats, in the
     * web app's order. A due date gone by is late unless [first]
     * leads the row; a deadline gone by always is.
     */
    fun facts(
        item: ItemView,
        project: String?,
        today: LocalDate,
        first: String? = null,
    ): List<Fact> = listOfNotNull(
        first?.let { Fact(it) },
        item.due?.let {
            Fact(Words.due(it, today), late = first == null && day(it.date) < today)
        },
        item.deadline?.let { day(it) }?.let {
            Fact(Words.deadline(it, today), late = it < today)
        },
        project?.let { Fact(it) },
        if (item.repeat != null) Fact("repeats") else null,
    )

    /** One of a row's facts; a [late] one is drawn in red. */
    data class Fact(val text: String, val late: Boolean = false)

    /** True if [item] is deferred past [today]: not actionable yet. */
    fun deferred(item: ItemView, today: LocalDate): Boolean =
        !notDeferred(item, today)

    fun inbox(copy: LocalCopy, hidden: Set<String> = emptySet()): List<ItemView> =
        copy.items
            .filter { it.id !in hidden && it.list == "inbox" }
            .sortedWith(byDue)

    /** Waiting for or Someday/maybe: every open item of [list], a
     * deferred one too, as the web app's pages of them. */
    fun onList(
        copy: LocalCopy,
        list: String,
        hidden: Set<String> = emptySet(),
    ): List<ItemView> =
        copy.items
            .filter { it.id !in hidden && it.list == list }
            .sortedWith(byDue)

    /** What the web app calls [list]. */
    fun nameOf(list: String): String =
        LIST_NAMES.find { it.first == list }?.second ?: list

    /** What the weekly review goes through, by the rules of the web
     * app's page. */
    fun review(
        copy: LocalCopy,
        today: LocalDate,
        hidden: Set<String> = emptySet(),
    ): Review {
        val open = copy.items.filter { it.id !in hidden }.sortedWith(byDue)
        val checklists = checklists(copy)
        val moving = open.filter { it.list == "nextAction" }
            .mapNotNull { it.projectId }
            .toSet()
        fun due(item: ItemView) = item.due?.let { day(it.date) }
        return Review(
            inbox = open.count { it.list == "inbox" && it.projectId !in checklists },
            stuck = projectTree(copy, hidden).filter {
                !it.project.checklist && it.project.id !in moving
            },
            groups = listOf(
                Group("Overdue", open.filter { item -> due(item)?.let { it < today } == true }),
                Group(
                    "Due in the next seven days",
                    open.filter { item ->
                        due(item)?.let { it >= today && it < today.plusDays(7) } == true
                    },
                ),
                Group("Waiting for", open.filter { it.list == "waitingFor" }),
                Group("Someday/maybe", open.filter { it.list == "someday" }),
            ),
        )
    }

    /** The weekly review: how many items the Inbox has, the projects
     * with no next action of their own, and lists to look over, each
     * there even if empty. */
    data class Review(
        val inbox: Int,
        val stuck: List<ProjectLine>,
        val groups: List<Group>,
    )

    /**
     * What [query] finds, by the rules of the web app's search: every
     * word, as part of a word and ignoring case, in an item's title
     * or notes, or in a project's name. Items found by their title
     * come before those found by their notes.
     */
    fun search(
        copy: LocalCopy,
        query: String,
        hidden: Set<String> = emptySet(),
    ): Found {
        val words = query.split(SPACES).filter { it.isNotEmpty() }
        if (words.isEmpty()) {
            return Found(emptyList(), emptyList(), capped = false)
        }

        val items = copy.items
            .filter { it.id !in hidden }
            .filter { item ->
                words.all {
                    item.title.contains(it, ignoreCase = true)
                        || item.notes.contains(it, ignoreCase = true)
                }
            }
            .sortedWith(
                compareBy<ItemView> { item ->
                    !words.all { item.title.contains(it, ignoreCase = true) }
                }.then(byDue),
            )
        return Found(
            projects = projectTree(copy, hidden)
                .filter { line ->
                    words.all { line.project.name.contains(it, ignoreCase = true) }
                }
                .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER) { it.project.name }),
            items = items.take(MAX_FOUND),
            capped = items.size > MAX_FOUND,
        )
    }

    /** What a search found; [capped] if more items matched than
     * are given. */
    data class Found(
        val projects: List<ProjectLine>,
        val items: List<ItemView>,
        val capped: Boolean,
    )

    /** How many items a search shows at most. */
    const val MAX_FOUND = 50

    private val SPACES = Regex("\\s+")

    /** Next actions, leaving out those deferred past [today] and
     * those on a checklist. */
    fun nextActions(
        copy: LocalCopy,
        today: LocalDate,
        hidden: Set<String> = emptySet(),
    ): List<ItemView> {
        val checklists = checklists(copy)
        return copy.items
            .filter { it.id !in hidden && it.list == "nextAction" }
            .filter { it.projectId !in checklists }
            .filter { item -> notDeferred(item, today) }
            .sortedWith(byDue)
    }

    /** The ids of the projects that are checklists. */
    private fun checklists(copy: LocalCopy): Set<String> =
        copy.projects.filter { it.checklist }.map { it.id }.toSet()

    /** A project in the tree; [depth] 0 at the top. */
    data class ProjectLine(
        val project: ProjectView,
        val depth: Int,
        val openItems: Int,
    )

    private val LIST_NAMES = listOf(
        "inbox" to "Inbox",
        "nextAction" to "Next action",
        "waitingFor" to "Waiting for",
        "someday" to "Someday/maybe",
    )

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
