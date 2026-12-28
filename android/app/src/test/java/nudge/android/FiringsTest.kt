package nudge.android

import java.time.Instant
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class FiringsTest {
    private val now = Instant.parse("2026-11-20T12:00:00Z").toEpochMilli()
    private val hour = 60L * 60 * 1000

    private fun time(item: String, reminder: String, at: String) =
        ReminderTime(item, reminder, at)

    private fun copyWith(vararg times: ReminderTime) = LocalCopy(
        cursor = 1,
        timeZone = "America/New_York",
        items = times.map { Fixtures.item(it.itemId, "Item ${it.itemId}") }.distinct(),
        reminderTimes = times.toList(),
        projects = emptyList(),
        contexts = emptyList(),
    )

    @Test
    fun newFirings_AreSetForTheirTime_OrNowIfDueInTheLastDay() {
        val copy = copyWith(
            time("a", "r1", "2026-11-20T19:00:00Z"),
            time("b", "r2", "2026-11-20T10:00:00Z"),
            time("c", "r3", "2026-11-18T10:00:00Z"),
        )

        val plan = Firings.plan(copy, FiringBook(), emptySet(), now)

        val byItem = plan.book.firings.associateBy { it.itemId }
        assertEquals(FiringState.Pending, byItem["a"]!!.state)
        assertEquals(now + 7 * hour, byItem["a"]!!.alarmAtMs)
        assertEquals(FiringState.Pending, byItem["b"]!!.state)
        assertEquals(now, byItem["b"]!!.alarmAtMs)
        assertEquals(FiringState.Done, byItem["c"]!!.state)
        assertEquals(setOf(1, 2, 3), plan.book.firings.map { it.code }.toSet())
        assertEquals(4, plan.book.nextCode)
    }

    @Test
    fun knownFirings_KeepTheirStateAndCode() {
        val copy = copyWith(time("a", "r1", "2026-11-20T19:00:00Z"))
        val first = Firings.plan(copy, FiringBook(), emptySet(), now).book
        val snoozed = first.copy(
            firings = first.firings.map {
                it.copy(state = FiringState.Pending, alarmAtMs = now + 9 * hour)
            },
        )

        val again = Firings.plan(copy, snoozed, emptySet(), now + hour)

        assertEquals(snoozed, again.book)
        assertTrue(again.dropped.isEmpty())
    }

    @Test
    fun aNewTimeForTheSameReminder_IsANewFiring_AndTheOldIsDropped() {
        val before = copyWith(time("a", "r1", "2026-11-20T19:00:00Z"))
        val book = Firings.plan(before, FiringBook(), emptySet(), now).book
        val after = copyWith(time("a", "r1", "2026-11-27T19:00:00Z"))

        val plan = Firings.plan(after, book, emptySet(), now)

        assertEquals(listOf(1), plan.dropped.map { it.code })
        assertEquals(listOf(2), plan.book.firings.map { it.code })
    }

    @Test
    fun itemsBeingCompleted_StayDone_AndGoneItemsLoseTheirFirings() {
        val copy = copyWith(
            time("a", "r1", "2026-11-20T19:00:00Z"),
            time("b", "r2", "2026-11-20T19:00:00Z"),
        )
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book

        val completing = Firings.plan(copy, book, setOf("a"), now)
        // Sent, but the sync after it failed: the copy still has a.
        val sent = Firings.plan(copy, completing.book, emptySet(), now)
        val gone = Firings.plan(null, book, emptySet(), now)

        val states = sent.book.firings.associate { it.itemId to it.state }
        assertTrue(completing.dropped.isEmpty())
        assertEquals(FiringState.Done, states["a"])
        assertEquals(FiringState.Pending, states["b"])
        assertEquals(2, gone.dropped.size)
        assertTrue(gone.book.firings.isEmpty())
    }

    @Test
    fun completingOneFiring_DoesAllOfTheItem_EvenOnceTheQueueEmpties() {
        val copy = copyWith(
            time("a", "r1", "2026-11-20T11:00:00Z"),
            time("a", "r2", "2026-11-20T19:00:00Z"),
            time("b", "r3", "2026-11-20T19:00:00Z"),
        )
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book

        // Saved before sending; the queue then empties and the sync
        // after it fails, so the copy still has a.
        val done = Firings.completeItem(book, "a")
        val sent = Firings.plan(copy, done, emptySet(), now)

        val states = sent.book.firings.associate { it.reminderId to it.state }
        assertEquals(FiringState.Done, states["r1"])
        assertEquals(FiringState.Done, states["r2"])
        assertEquals(FiringState.Pending, states["r3"])
    }

    @Test
    fun aNewFiringOfAnItemBeingCompleted_IsDone() {
        val copy = copyWith(time("a", "r1", "2026-11-20T19:00:00Z"))

        val plan = Firings.plan(copy, FiringBook(), setOf("a"), now)

        assertEquals(FiringState.Done, plan.book.firings.single().state)
    }

    @Test
    fun knownFirings_StayUntilAnswered_HoweverOld() {
        val copy = copyWith(time("a", "r1", "2026-11-20T10:00:00Z"))
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book
        val showing = book.copy(
            firings = book.firings.map { it.copy(state = FiringState.Showing) },
        )

        val later = Firings.plan(copy, showing, emptySet(), now + 72 * hour)

        assertEquals(FiringState.Showing, later.book.firings.single().state)
    }

    private fun answer(
        id: String,
        until: String? = null,
        at: String = "2026-11-20T11:30:00Z",
    ) = ReminderAnswer(
        id = id,
        reminderId = "r1",
        fireAt = "2026-11-20T11:00:00Z",
        kind = if (until == null) "dismissed" else "snoozed",
        at = at,
        until = until,
    )

    /** One firing that came due an hour ago and shows. */
    private fun showing(change: (Firing) -> Firing = { it }): FiringBook {
        val copy = copyWith(time("a", "r1", "2026-11-20T11:00:00Z"))
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book
        return book.copy(
            firings = book.firings.map { change(it.copy(state = FiringState.Showing)) },
        )
    }

    private fun after(book: FiringBook, vararg answers: ReminderAnswer, at: Long = now) =
        Firings.answered(book, answers.toList(), at)

    @Test
    fun aDismissalElsewhere_QuietsIt_AndItStaysMissed() {
        val book = after(showing(), answer("x"))

        assertEquals(FiringState.Done, book.firings.single().state)
        val copy = copyWith(time("a", "r1", "2026-11-20T11:00:00Z"))
        assertEquals(1, openReminders(copy, book, emptySet(), now).missed.size)
        // Heard again at each sync: nothing more happens.
        assertEquals(book, after(book, answer("x")))
        assertEquals(book, Firings.plan(copy, book, emptySet(), now).book)
    }

    @Test
    fun aSnoozeElsewhere_RingsAtItsEnd() {
        val firing = after(showing(), answer("x", "2026-11-20T13:00:00Z")).firings.single()

        assertEquals(FiringState.Pending, firing.state)
        assertEquals(now + hour, firing.alarmAtMs)
        assertEquals(now + hour, firing.snoozedUntilMs)
    }

    @Test
    fun aSnoozeElsewhere_OverAlready_LeavesItShowing() {
        val firing = after(showing(), answer("x", "2026-11-20T11:45:00Z")).firings.single()

        assertEquals(FiringState.Showing, firing.state)
    }

    @Test
    fun anAnswerTakenBack_RingsAgain() {
        for (given in listOf(answer("x"), answer("x", "2026-11-21T14:00:00Z"))) {
            val quiet = after(showing(), given)

            val firing = after(quiet, at = now + 1000).firings.single()

            assertEquals(FiringState.Pending, firing.state)
            assertEquals(now + 1000, firing.alarmAtMs)
            assertEquals(null, firing.snoozedUntilMs)
            assertEquals(null, firing.answerId)
        }
    }

    @Test
    fun aDismissalTakenBackLate_RingsAgain_ButOneExpired_DoesNot() {
        val quiet = after(showing(), answer("x"))
        val day = 24 * hour

        val late = after(quiet, at = now + 3 * day).firings.single()
        assertEquals(FiringState.Pending, late.state)
        assertEquals(now + 3 * day, late.alarmAtMs)

        assertEquals(quiet, after(quiet, at = now + 30 * day))
    }

    @Test
    fun aSnoozeOverLongAgo_RingsOnlyWhatThisPhoneHadShown() {
        val over = answer("x", "2026-11-20T11:45:00Z")
        val later = now + 3 * 24 * hour

        val swiped = showing { it.copy(state = FiringState.Pending, swiped = true) }
        assertEquals(
            FiringState.Pending,
            after(swiped, over, at = later).firings.single().state,
        )
        val old = showing { it.copy(state = FiringState.Done) }
        assertEquals(FiringState.Done, after(old, over, at = later).firings.single().state)
    }

    @Test
    fun thisPhonesLaterAnswer_IsNotOverruled() {
        val late = Instant.parse("2026-11-20T11:40:00Z").toEpochMilli()
        val swiped = showing {
            it.copy(state = FiringState.Pending, swiped = true, answeredAtMs = late)
        }

        assertEquals(swiped, after(swiped, answer("x")))
        // Nor is its own answer, given back to it, a new one.
        val own = answer("mine", "2026-11-20T13:00:00Z", at = "2026-11-20T11:40:00Z")
        assertEquals(swiped, after(swiped, own))
        // One given since is.
        val newer = answer("y", at = "2026-11-20T11:50:00Z")
        assertEquals(FiringState.Done, after(swiped, newer).firings.single().state)
    }

    @Test
    fun aCompletedFiring_AndOneNeverAnswered_AreLeftAlone() {
        val done = showing { it.copy(state = FiringState.Done, completed = true) }

        assertEquals(done, after(done, answer("x")))
        assertEquals(showing(), after(showing()))
    }

    @Test
    fun aFixedReminderThatRang_IsDone_OnceItsItemMoves() {
        val copy = copyWith(time("a", "r1", "2026-11-20T10:00:00Z"))
        val book = Firings.plan(copy, FiringBook(), emptySet(), now).book
        val rang = book.copy(
            firings = book.firings.map {
                it.copy(
                    state = FiringState.Showing,
                    dueWas = Firings.dueKey(copy.items.single()),
                )
            },
        )
        val moved = copy.copy(
            items = copy.items.map { it.copy(due = DueView("2026-12-01")) },
        )

        val same = Firings.plan(copy, rang, emptySet(), now).book
        val after = Firings.plan(moved, rang, emptySet(), now).book

        assertEquals(rang, same)
        assertEquals(FiringState.Done, after.firings.single().state)
        assertTrue(after.firings.single().rescheduled)
        // One yet to ring is not touched.
        assertEquals(book, Firings.plan(moved, book, emptySet(), now).book)
    }
}
