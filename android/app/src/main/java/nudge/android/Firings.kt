package nudge.android

import java.time.Instant
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException

/** Where one firing of a reminder stands on this phone. */
@Serializable
enum class FiringState {
    /** An alarm is set for [Firing.alarmAtMs]. */
    Pending,

    /** The notification is up and has not been answered. */
    Showing,

    /** Completed, or too old to show: nothing more to do. */
    Done,
}

/**
 * One reminder firing at one instant. The same reminder at another
 * instant (the next occurrence, a new due date) is another firing,
 * so answering one never silences the next.
 */
@Serializable
data class Firing(
    val key: String,
    val itemId: String,
    val reminderId: String,
    val fireAtMs: Long,
    val state: FiringState,
    /** When the alarm goes off: the fire time, or later if snoozed
     * or swiped. */
    val alarmAtMs: Long,
    /** The alarm's and the notification's id. */
    val code: Int,
    /** The occurrence of a repeating item the notification showed,
     * so Complete names that one even if the copy has moved on. */
    val occurrence: String? = null,
    /** Completed on this phone, as against done for being old. */
    val completed: Boolean = false,
    /** Snoozed until then; cleared when it fires again or is
     * swiped. */
    val snoozedUntilMs: Long? = null,
    /** The fire time as the server wrote it, which the delivery log
     * names the firing by. */
    val fireAt: String? = null,
    /** Whether its alarm was set and reported as such. */
    val scheduled: Boolean = false,
    /** Whether its notification was reported shown; reset when it
     * comes back after a snooze or a swipe. */
    val shown: Boolean = false,
    /** Moved to another day from the notification: answered, so not
     * missed, though not completed. */
    val rescheduled: Boolean = false,
    /** The end of the latest snooze picked for it, kept when it
     * fires or is swiped. */
    val snoozeEndMs: Long? = null,
    /** Swiped away since it last rang, so it comes back; its
     * notification then says why. */
    val swiped: Boolean = false,
    /** When it was last answered or swiped on this phone. */
    val answeredAtMs: Long? = null,
    /** The answer given elsewhere that it follows now; see
     * [Firings.answered]. */
    val answerId: String? = null,
    /** The item's due date and time when it first rang, as
     * [Firings.dueKey] writes them; null before that. */
    val dueWas: String? = null,
) {
    /** When it counts as having come due, for how long it is shown:
     * its fire time, or the end of a later snooze. */
    val dueMs: Long get() = maxOf(fireAtMs, snoozeEndMs ?: 0)
}

@Serializable
data class FiringBook(
    val firings: List<Firing> = emptyList(),
    val nextCode: Int = 1,
)

/** What [Firings.plan] decided. */
data class FiringPlan(
    val book: FiringBook,
    /** Firings to forget: their alarm and notification go. */
    val dropped: List<Firing>,
)

object Firings {
    /** A firing new to this phone that came due longer ago than this
     * is not shown: the web app's Notifications page lists it. One the
     * phone knows stays until it is answered. */
    const val SHOW_FOR_MS = 24L * 60 * 60 * 1000

    /** The server gives answers for 30 days from the firing. One
     * missing for an older firing has expired, not been undone. */
    const val ANSWERS_FOR_MS = 29L * 24 * 60 * 60 * 1000

    fun dueKey(item: ItemView): String =
        item.due?.let { "${it.date} ${it.time.orEmpty()}" }.orEmpty()

    fun keyOf(time: ReminderTime): String = "${time.reminderId}@${time.fireAt}"

    /**
     * The firings the copy calls for now. Ones already known keep
     * their state, however old; new ones are set for their time, or
     * for now if they came due in the last day; older ones are done.
     * Firings of items being completed on this phone are done, and
     * stay so until the copy no longer has them, so a completion sent
     * before a failed sync cannot fire again. Firings of items being
     * rescheduled on this phone are put down the same way; once the
     * reschedule has gone, one still in the copy and still to come
     * (a reminder at a fixed time) is set again. One that rang for
     * another due date than the item now has is done. Firings no
     * longer in the copy are dropped.
     */
    fun plan(
        copy: LocalCopy?,
        book: FiringBook,
        completing: Set<String>,
        nowMs: Long,
        rescheduling: Set<String> = emptySet(),
    ): FiringPlan {
        val known = book.firings.associateBy { it.key }
        val due = copy?.items.orEmpty().associate { it.id to dueKey(it) }
        var nextCode = book.nextCode
        val kept = mutableListOf<Firing>()
        for (time in copy?.reminderTimes.orEmpty()) {
            val key = keyOf(time)
            val old = known[key]
            if (old != null) {
                // Older books lack the fire time as the server wrote it.
                val known = old.copy(fireAt = time.fireAt)
                kept += when {
                    time.itemId in completing ->
                        known.copy(state = FiringState.Done, completed = true)

                    time.itemId in rescheduling ->
                        known.copy(state = FiringState.Done, rescheduled = true)

                    old.rescheduled && old.fireAtMs > nowMs -> known.copy(
                        state = FiringState.Pending,
                        rescheduled = false,
                        alarmAtMs = old.fireAtMs,
                        snoozedUntilMs = null,
                        shown = false,
                        dueWas = null,
                    )

                    // Moved elsewhere since it rang, or done for that
                    // date: answered, though a reminder at a fixed
                    // time is still in the copy.
                    old.state != FiringState.Done
                        && old.dueWas != null
                        && due[time.itemId] != old.dueWas ->
                        known.copy(state = FiringState.Done, rescheduled = true)

                    else -> known
                }
                continue
            }

            val fireAt = Instant.parse(time.fireAt).toEpochMilli()
            val state = if (
                time.itemId !in completing
                && time.itemId !in rescheduling
                && fireAt > nowMs - SHOW_FOR_MS
            ) {
                FiringState.Pending
            } else {
                FiringState.Done
            }
            kept += Firing(
                key = key,
                itemId = time.itemId,
                reminderId = time.reminderId,
                fireAtMs = fireAt,
                state = state,
                alarmAtMs = maxOf(fireAt, nowMs),
                code = nextCode++,
                completed = time.itemId in completing,
                fireAt = time.fireAt,
                rescheduled = time.itemId in rescheduling,
            )
        }

        val keptKeys = kept.map { it.key }.toSet()
        return FiringPlan(
            FiringBook(kept, nextCode),
            book.firings.filter { it.key !in keptKeys },
        )
    }

    /**
     * The book with the snoozes and dismissals the server gave,
     * from the web or another phone, taken over: dismissed is done
     * though still listed as missed, snoozed rings again at its end. One
     * given before this phone's own last answer is left be. A
     * firing whose answer the server no longer gives (its Undo)
     * rings again.
     */
    fun answered(
        book: FiringBook,
        answers: List<ReminderAnswer>,
        nowMs: Long,
    ): FiringBook {
        val byFiring = answers.associateBy {
            it.reminderId to Instant.parse(it.fireAt).toEpochMilli()
        }
        return book.copy(
            firings = book.firings.map { firing ->
                val answer = byFiring[firing.reminderId to firing.fireAtMs]
                when {
                    firing.completed || firing.rescheduled -> firing
                    answer == null -> takenBack(firing, nowMs)
                    answer.id == firing.answerId -> firing
                    firing.answerId == null
                        && Instant.parse(answer.at).toEpochMilli()
                        <= (firing.answeredAtMs ?: 0) -> firing
                    else -> follow(firing, answer, nowMs)
                }
            },
        )
    }

    private fun follow(firing: Firing, answer: ReminderAnswer, nowMs: Long): Firing {
        val until = answer.until?.let { Instant.parse(it).toEpochMilli() }
            ?: return firing.copy(
                state = FiringState.Done,
                snoozedUntilMs = null,
                swiped = false,
                answerId = answer.id,
            )
        if (until <= nowMs) {
            // Over already: it shows, unless it was too old when new
            // to this phone and the snooze ended long ago too.
            val snoozed = firing.copy(snoozeEndMs = until, answerId = answer.id)
            val old = firing.state == FiringState.Done
                && firing.answerId == null
                && snoozed.dueMs <= nowMs - SHOW_FOR_MS
            return if (firing.state == FiringState.Showing || old) {
                snoozed
            } else {
                ringNow(snoozed, nowMs)
            }
        }

        return firing.copy(
            state = FiringState.Pending,
            alarmAtMs = until,
            snoozedUntilMs = until,
            snoozeEndMs = until,
            shown = false,
            swiped = false,
            answerId = answer.id,
        )
    }

    private fun takenBack(firing: Firing, nowMs: Long): Firing =
        when {
            firing.answerId == null -> firing
            firing.fireAtMs <= nowMs - ANSWERS_FOR_MS -> firing
            // Rang again since, so there is nothing to bring back.
            firing.state == FiringState.Showing -> firing.copy(answerId = null)
            else -> ringNow(firing.copy(snoozeEndMs = null, answerId = null), nowMs)
        }

    private fun ringNow(firing: Firing, nowMs: Long): Firing =
        firing.copy(
            state = FiringState.Pending,
            alarmAtMs = maxOf(firing.fireAtMs, nowMs),
            snoozedUntilMs = null,
            shown = false,
            swiped = false,
        )

    /**
     * The book with every firing of [itemId] done, not only the one
     * answered: saved before the completion can be sent, so another
     * firing of the item cannot go off if the queue empties before
     * a sync brings the completed item.
     */
    fun completeItem(book: FiringBook, itemId: String): FiringBook =
        book.copy(
            firings = book.firings.map {
                if (it.itemId == itemId) {
                    it.copy(state = FiringState.Done, completed = true)
                } else {
                    it
                }
            },
        )
}

/** The firings of an item whose reschedule the server refused:
 * those that came due are no longer taken as answered, so the
 * Notifications tab lists them; the rest are set again by the next plan. */
fun rescheduleRefused(
    book: FiringBook,
    itemId: String,
    nowMs: Long,
): FiringBook =
    book.copy(
        firings = book.firings.map {
            if (it.itemId == itemId && it.fireAtMs <= nowMs) {
                it.copy(rescheduled = false)
            } else {
                it
            }
        },
    )

/** The book with the firings of [itemId] as they were in [before],
 * for an Undo; those in [answered] stay as they are now. */
fun restoreItem(
    book: FiringBook,
    itemId: String,
    before: List<Firing>,
    answered: Set<String> = emptySet(),
): FiringBook {
    val now = book.firings.filter { it.key in answered }.associateBy { it.key }
    return book.copy(
        firings = book.firings.filter { it.itemId != itemId } +
            before.map { now[it.key] ?: it },
    )
}

/** Every firing of the item done, as moved to another day. */
fun rescheduleItem(book: FiringBook, itemId: String): FiringBook =
    book.copy(
        firings = book.firings.map {
            if (it.itemId == itemId) {
                it.copy(state = FiringState.Done, rescheduled = true)
            } else {
                it
            }
        },
    )

/** A reminder that has rung, or should have, on an item still open:
 * one row of the Notifications tab. */
data class OpenReminder(
    val item: ItemView,
    val fireAtMs: Long,
    /** The firing's key, unique even when two reminders of one item
     * come due at the same time. */
    val key: String,
    /** When it rings again: the end of its snooze, or just after a
     * swipe; null while it is not waiting to. */
    val backAtMs: Long? = null,
)

/** The Notifications tab's rows by where each reminder stands. */
data class OpenReminders(
    /** Showing on this phone, or swiped and back in a moment. */
    val active: List<OpenReminder> = emptyList(),
    /** Quiet until its snooze ends; the first to ring is first. */
    val snoozed: List<OpenReminder> = emptyList(),
    /** Not answered, and not going to ring again on this phone:
     * dismissed on the web, or too old when the phone heard of it. */
    val missed: List<OpenReminder> = emptyList(),
) {
    /** Those that want an answer now. */
    val unanswered: Int get() = active.size + missed.size
}

/**
 * The reminders that came due on items still open and not being
 * completed here. Active and missed ones together are what the web
 * app's menu counts. Swiping is not an answer, so a swiped one
 * stays active. Earliest first.
 */
fun openReminders(
    copy: LocalCopy,
    book: FiringBook,
    hidden: Set<String>,
    nowMs: Long,
): OpenReminders {
    val items = copy.items.associateBy { it.id }
    val open = book.firings
        .filter { it.fireAtMs <= nowMs && !it.completed && !it.rescheduled }
        .filter { it.itemId !in hidden && it.itemId in items }
        .sortedBy { it.fireAtMs }
    // Done first: one put down while snoozed (a move the server then
    // refused) keeps its snooze's end, but does not ring again.
    val (missed, waiting) = open.partition { it.state == FiringState.Done }
    val (snoozed, active) = waiting.partition { (it.snoozedUntilMs ?: 0) > nowMs }
    fun row(firing: Firing, backAtMs: Long? = null) =
        OpenReminder(items.getValue(firing.itemId), firing.fireAtMs, firing.key, backAtMs)
    return OpenReminders(
        active = active.map { firing ->
            row(
                firing,
                firing.alarmAtMs.takeIf {
                    firing.swiped && firing.state == FiringState.Pending && it > nowMs
                },
            )
        },
        snoozed = snoozed
            .sortedBy { it.snoozedUntilMs }
            .map { row(it, it.snoozedUntilMs) },
        missed = missed.map { row(it) },
    )
}

/** When [openReminders] next changes by the clock alone; null if
 * nothing in [book] is still to come. */
fun nextTurn(book: FiringBook, nowMs: Long): Long? =
    book.firings
        .filter { it.state != FiringState.Done }
        .flatMap { listOfNotNull(it.fireAtMs, it.alarmAtMs, it.snoozedUntilMs) }
        .filter { it > nowMs }
        .minOrNull()

/** Keeps a [FiringBook] in the database, saved whole as
 * [CopyStore] saves. */
class FiringStore(private val open: () -> NudgeDb) {
    /** On [db], already open. */
    constructor(db: NudgeDb) : this({ db })

    // Opened at each use, inside io, so that a database that cannot
    // be opened fails as a failed read or write does.
    private val db: NudgeDb get() = open()

    fun load(): FiringBook = io {
        val dao = db.firings()
        try {
            FiringBook(
                firings = dao.rows().map {
                    NudgeJson.decodeFromString(Firing.serializer(), it.json)
                },
                nextCode = dao.state()?.nextCode ?: 1,
            )
        } catch (e: SerializationException) {
            FiringBook()
        } catch (e: IllegalArgumentException) {
            FiringBook()
        }
    }

    fun save(book: FiringBook) = io {
        db.firings().replace(
            book.firings.mapIndexed { pos, firing ->
                FiringRow(pos, NudgeJson.encodeToString(Firing.serializer(), firing))
            },
            FiringStateRow(nextCode = book.nextCode),
        )
    }
}
