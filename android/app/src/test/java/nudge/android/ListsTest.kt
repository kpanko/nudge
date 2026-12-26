package nudge.android

import java.time.LocalDate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ListsTest {
    private val today = LocalDate.parse("2026-11-20")

    private fun copyOf(vararg items: ItemView) = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = items.toList(),
        reminderTimes = emptyList(),
        projects = emptyList(),
        contexts = emptyList(),
    )

    @Test
    fun today_HasOverdueAndToday_ByDateThenTime() {
        val copy = copyOf(
            Fixtures.item("1", "Tomorrow", due = "2026-11-21"),
            Fixtures.item("2", "Today late", due = "2026-11-20", time = "18:00:00"),
            Fixtures.item("3", "Overdue", due = "2026-11-18"),
            Fixtures.item("4", "Today early", due = "2026-11-20", time = "08:00:00"),
            Fixtures.item("5", "Undated"),
        )

        assertEquals(
            listOf("Overdue", "Today early", "Today late"),
            Lists.today(copy, today).map { it.title },
        )
    }

    @Test
    fun today_LeavesOutDeferredAndSomeday() {
        val copy = copyOf(
            Fixtures.item("1", "Due", due = "2026-11-20"),
            Fixtures.item(
                "2",
                "Deferred",
                due = "2026-11-20",
                deferUntil = "2026-11-22",
            ),
            Fixtures.item(
                "3",
                "Deferred to today",
                due = "2026-11-19",
                deferUntil = "2026-11-20",
            ),
            Fixtures.item(
                "4",
                "Maybe",
                due = "2026-11-20",
                list = "someday",
            ),
        )

        assertEquals(
            listOf("Deferred to today", "Due"),
            Lists.today(copy, today).map { it.title },
        )
    }

    @Test
    fun nextActions_LeaveOutDeferredAndOtherLists() {
        val copy = copyOf(
            Fixtures.item("1", "Paint"),
            Fixtures.item("2", "Later", deferUntil = "2026-11-25"),
            Fixtures.item("3", "Now", deferUntil = "2026-11-20"),
            Fixtures.item("4", "Capture", list = "inbox"),
        )

        assertEquals(
            listOf("Now", "Paint"),
            Lists.nextActions(copy, today).map { it.title },
        )
        assertEquals(listOf("Capture"), Lists.inbox(copy).map { it.title })
    }

    @Test
    fun itemsBeingCompleted_AreLeftOut() {
        val copy = copyOf(
            Fixtures.item("1", "Done here", list = "inbox", due = "2026-11-20"),
            Fixtures.item("2", "Still open", list = "inbox", due = "2026-11-20"),
        )

        assertEquals(
            listOf("Still open"),
            Lists.today(copy, today, setOf("1")).map { it.title },
        )
        assertEquals(
            listOf("Still open"),
            Lists.inbox(copy, setOf("1")).map { it.title },
        )
    }

    @Test
    fun dueWords() {
        assertEquals("Today 14:30", Words.due(DueView("2026-11-20", "14:30:00"), today))
        assertEquals("Tomorrow", Words.due(DueView("2026-11-21"), today))
        assertEquals("Wed 25 Nov", Words.due(DueView("2026-11-25"), today))
    }

    @Test
    fun deadlineWords_HaveTheYearWhenItIsNotThisOne() {
        fun words(day: String) = Words.deadline(LocalDate.parse(day), today)

        assertEquals("deadline Today", words("2026-11-20"))
        assertEquals("deadline Tomorrow", words("2026-11-21"))
        assertEquals("deadline Yesterday", words("2026-11-19"))
        assertEquals("deadline Fri 27 Nov", words("2026-11-27"))
        assertEquals("deadline Fri 15 Jan 2027", words("2027-01-15"))
    }

    @Test
    fun facts_HaveTheDeadlineAfterTheDueDate() {
        val item = Fixtures.item("1", "Pay the bill", due = "2026-11-21")
            .copy(deadline = "2026-11-27")

        assertEquals(
            listOf("Tomorrow", "deadline Fri 27 Nov", "Home"),
            Lists.facts(item, "Home", today).map { it.text },
        )
        assertEquals(
            listOf("deadline Fri 27 Nov"),
            Lists.facts(item.copy(due = null), null, today).map { it.text },
        )
    }

    @Test
    fun facts_ADateGoneByIsLate_TheDeadlineOnItsOwn() {
        fun late(due: String?, deadline: String, first: String? = null) =
            Lists.facts(
                Fixtures.item("1", "Pay", due = due).copy(deadline = deadline),
                "Home",
                today,
                first,
            ).filter { it.late }.map { it.text }

        assertEquals(listOf("deadline Yesterday"), late("2026-11-21", "2026-11-19"))
        assertEquals(listOf("Yesterday"), late("2026-11-19", "2026-11-20"))
        assertEquals(emptyList<String>(), late(null, "2026-11-20"))
        assertEquals(
            listOf("deadline Yesterday"),
            late("2026-11-19", "2026-11-19", first = "reminded Thu 19 Nov 08:00"),
        )
    }

    @Test
    fun agenda_GroupsOverdueTodayAndTheWeek() {
        val copy = copyOf(
            Fixtures.item("1", "Late", due = "2026-11-18"),
            Fixtures.item("2", "Now", due = "2026-11-20"),
            Fixtures.item("3", "Soon", due = "2026-11-27"),
            Fixtures.item("4", "Too far", due = "2026-11-28"),
            Fixtures.item("5", "Undated"),
            Fixtures.item("6", "Maybe", due = "2026-11-22", list = "someday"),
        )

        assertEquals(
            listOf(
                "Overdue" to listOf("Late"),
                "Today" to listOf("Now"),
                "Next seven days" to listOf("Soon"),
            ),
            Lists.agenda(copy, today).map { g -> g.name to g.items.map { it.title } },
        )
    }

    @Test
    fun agenda_KeepsDeferredInTheWeekOnly_AndDropsEmptyGroups() {
        val copy = copyOf(
            Fixtures.item("1", "Deferred today", due = "2026-11-20", deferUntil = "2026-11-21"),
            Fixtures.item("2", "Deferred soon", due = "2026-11-23", deferUntil = "2026-11-22"),
        )

        val groups = Lists.agenda(copy, today)

        assertEquals(listOf("Next seven days"), groups.map { it.name })
        assertEquals(listOf("Deferred soon"), groups[0].items.map { it.title })
        assertEquals(true, Lists.deferred(groups[0].items[0], today))
    }

    @Test
    fun nextByContext_ByNameThenNoContext_ItemUnderEach() {
        val copy = copyOf(
            Fixtures.item("1", "Call").copy(contextIds = listOf("c2")),
            Fixtures.item("2", "Both").copy(contextIds = listOf("c1", "c2")),
            Fixtures.item("3", "Loose"),
            Fixtures.item("4", "Unknown context").copy(contextIds = listOf("gone")),
            Fixtures.item("5", "Inbox", list = "inbox"),
        ).copy(
            contexts = listOf(ContextView("c2", "phone"), ContextView("c1", "Computer")),
        )

        assertEquals(
            listOf(
                "Computer" to listOf("Both"),
                "phone" to listOf("Both", "Call"),
                "No context" to listOf("Loose", "Unknown context"),
            ),
            Lists.nextByContext(copy, today).map { g -> g.name to g.items.map { it.title } },
        )
    }

    @Test
    fun nextByContext_KeysDiffer_WhenAContextIsCalledNoContext() {
        val copy = copyOf(
            Fixtures.item("1", "Named").copy(contextIds = listOf("c1")),
            Fixtures.item("2", "Loose"),
        ).copy(contexts = listOf(ContextView("c1", "No context")))

        val keys = Lists.nextByContext(copy, today).map { it.key }

        assertEquals(2, keys.toSet().size)
    }

    @Test
    fun projectTree_ByNameUnderParents_WithOwnOpenCounts() {
        val copy = copyOf(
            Fixtures.item("1", "Paint").copy(projectId = "kitchen"),
            Fixtures.item("2", "Tiles").copy(projectId = "kitchen"),
            Fixtures.item("3", "Plan").copy(projectId = "house"),
            Fixtures.item("4", "Done here").copy(projectId = "house"),
        ).copy(
            projects = listOf(
                ProjectView("kitchen", "Kitchen", parentId = "house"),
                ProjectView("garden", "garden"),
                ProjectView("house", "House"),
                ProjectView("bath", "Bathroom", parentId = "house"),
                ProjectView("lost", "Orphan", parentId = "gone"),
            ),
        )

        assertEquals(
            listOf(
                Triple("garden", 0, 0),
                Triple("House", 0, 1),
                Triple("Bathroom", 1, 0),
                Triple("Kitchen", 1, 2),
                Triple("Orphan", 0, 0),
            ),
            Lists.projectTree(copy, hidden = setOf("4"))
                .map { Triple(it.project.name, it.depth, it.openItems) },
        )
    }

    @Test
    fun checklist_StaysOutOfNextAndTheCount_ButIsOnItsPageAndToday() {
        val copy = copyOf(
            Fixtures.item("1", "Milk").copy(projectId = "shop"),
            Fixtures.item("2", "Eggs", due = "2026-11-20").copy(projectId = "shop"),
            Fixtures.item("3", "Paint", due = "2026-11-20").copy(projectId = "home"),
            Fixtures.item("4", "Go shopping"),
        ).copy(
            projects = listOf(
                ProjectView("shop", "Groceries", checklist = true),
                ProjectView("home", "Home"),
            ),
        )

        assertEquals(
            listOf("Paint", "Go shopping"),
            Lists.nextByContext(copy, today).flatMap { g -> g.items.map { it.title } },
        )
        assertEquals(listOf("Eggs", "Paint"), Lists.today(copy, today).map { it.title })
        assertEquals(1, Lists.todayCount(copy, today))
        assertEquals(0, Lists.todayCount(copy, today, hidden = setOf("3")))
        assertEquals(
            listOf("Checklist" to listOf("Eggs", "Milk")),
            Lists.project(copy, "shop").map { g -> g.name to g.items.map { it.title } },
        )
    }

    @Test
    fun project_ItsItemsByList_InTheWebOrder() {
        val copy = copyOf(
            Fixtures.item("1", "Maybe", list = "someday").copy(projectId = "p"),
            Fixtures.item("2", "Do").copy(projectId = "p"),
            Fixtures.item("3", "New", list = "inbox").copy(projectId = "p"),
            Fixtures.item("4", "Elsewhere").copy(projectId = "q"),
        )

        assertEquals(
            listOf(
                "Inbox" to listOf("New"),
                "Next action" to listOf("Do"),
                "Someday/maybe" to listOf("Maybe"),
            ),
            Lists.project(copy, "p").map { g -> g.name to g.items.map { it.title } },
        )
    }

    @Test
    fun onList_HasEveryOpenItemOfIt_DeferredToo() {
        val copy = copyOf(
            Fixtures.item("a", "Reply from the printer", list = "waitingFor"),
            Fixtures.item("b", "Parcel", list = "waitingFor", due = "2026-11-14"),
            Fixtures.item("c", "Quote", list = "waitingFor", deferUntil = "2027-01-01"),
            Fixtures.item("d", "Learn to sail", list = "someday"),
        )

        assertEquals(
            listOf("b", "a"),
            Lists.onList(copy, "waitingFor", setOf("c")).map { it.id },
        )
        assertEquals(3, Lists.onList(copy, "waitingFor").size)
        assertEquals(listOf("d"), Lists.onList(copy, "someday").map { it.id })
    }

    @Test
    fun review_HasTheWebPagesParts() {
        val copy = copyOf(
            Fixtures.item("in", "Sort this", list = "inbox"),
            Fixtures.item("milk", "Milk", list = "inbox").copy(projectId = "shop"),
            Fixtures.item("next", "Dig", due = "2026-11-12").copy(projectId = "garden"),
            Fixtures.item("wait", "Seeds", list = "waitingFor", due = "2026-11-19")
                .copy(projectId = "porch"),
            Fixtures.item("later", "Pond", list = "someday", due = "2026-11-20"),
        ).copy(
            projects = listOf(
                ProjectView("garden", "Garden"),
                ProjectView("porch", "Porch"),
                ProjectView("shop", "Groceries", checklist = true),
            ),
        )

        val review = Lists.review(copy, LocalDate.parse("2026-11-13"))

        assertEquals(1, review.inbox)
        assertEquals(listOf("porch"), review.stuck.map { it.project.id })
        assertEquals(
            listOf(
                "Overdue" to listOf("next"),
                "Due in the next seven days" to listOf("wait"),
                "Waiting for" to listOf("wait"),
                "Someday/maybe" to listOf("later"),
            ),
            review.groups.map { group -> group.name to group.items.map { it.id } },
        )
    }

    @Test
    fun search_EveryWordInTitleOrNotes_TitlesFirst() {
        val copy = copyOf(
            Fixtures.item("notes", "Shop", due = "2026-11-12").copy(notes = "garden HOSE"),
            Fixtures.item("title", "Coil the garden hose", list = "someday"),
            Fixtures.item("one", "Garden chairs"),
        ).copy(projects = listOf(ProjectView("p", "My Garden"), ProjectView("q", "Porch")))

        val both = Lists.search(copy, "  hose gard ")
        assertEquals(listOf("title", "notes"), both.items.map { it.id })
        assertTrue(both.projects.isEmpty())

        val one = Lists.search(copy, "GARDEN", hidden = setOf("one"))
        assertEquals(listOf("title", "notes"), one.items.map { it.id })
        assertEquals(listOf("p"), one.projects.map { it.project.id })

        assertTrue(Lists.search(copy, " ").items.isEmpty())
    }

    @Test
    fun search_ShowsSoManyAtMost_AndSaysSo() {
        val many = (1..Lists.MAX_FOUND + 1).map { Fixtures.item("i$it", "Bulb $it") }
        val copy = copyOf(*many.toTypedArray())

        val found = Lists.search(copy, "bulb")

        assertEquals(Lists.MAX_FOUND, found.items.size)
        assertTrue(found.capped)
    }
}
