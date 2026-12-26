package nudge.android

import android.app.AlarmManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import android.os.SystemClock
import java.io.IOException
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/**
 * Turns the reminder times of the copy into exact alarms
 * (`AlarmManager.setAlarmClock`, which fires in Doze and with no
 * signal) and their notifications: Complete, Snooze 10 minutes,
 * Snooze 1 hour. Swiping one away is not an answer: it comes back
 * once, in [RENOTIFY_MS], in case it was a slip; swiped again it
 * stays in Missed only. One left showing waits quietly: putting it up
 * again (every refresh does) only updates it, with no new sound or
 * pop-up. Built on what the alarm spike (M2) proved on the
 * owner's phone. Everything it needs is in files, so the receivers
 * work in a process started just for them.
 */
object Alarms {
    const val ACTION_FIRE = "nudge.android.FIRE"
    const val ACTION_COMPLETE = "nudge.android.COMPLETE"
    const val ACTION_SNOOZE_SHORT = "nudge.android.SNOOZE_SHORT"
    const val ACTION_SNOOZE_LONG = "nudge.android.SNOOZE_LONG"
    const val ACTION_SWIPED = "nudge.android.SWIPED"

    /** Takes back a Complete made on a notification; its key is the
     * change's. */
    const val ACTION_UNDO = "nudge.android.UNDO"
    const val EXTRA_KEY = "firing_key"
    const val EXTRA_SHEET = "sheet"
    const val EXTRA_ITEM = "item_id"
    const val SHEET_SNOOZE = "snooze"
    const val SHEET_RESCHEDULE = "reschedule"

    const val SNOOZE_SHORT_MS = 10L * 60 * 1000
    const val SNOOZE_LONG_MS = 60L * 60 * 1000

    /** A swiped notification comes back this much later, once. */
    const val RENOTIFY_MS = 10L * 60 * 1000

    internal const val CHANNEL_ID = "reminders"

    /** How long a completed reminder says so, with its Undo, before
     * it goes. */
    private const val CONFIRM_MS = 10_000L

    internal val lock = Any()

    /** The notifications that say "Completed" and until when, by
     * code: the refreshes after a completion leave them up. */
    private val confirming = ConcurrentHashMap<Int, Long>()
    private val _completed = MutableStateFlow(0L)

    /** Counts changes made on the phone (Complete, Reschedule), so
     * an open screen shows them. */
    val completed: StateFlow<Long> = _completed

    fun firings(context: Context) = FiringStore { NudgeDb.get(context) }

    /** The completions waiting for [server], by default the one
     * now set up. */
    fun completes(
        context: Context,
        server: String = Settings(context).serverUrl,
    ) = CompleteQueue(
        { NudgeDb.get(context) },
        server,
    )

    /** The reschedules waiting for [server], by default the one now
     * set up. */
    fun reschedules(
        context: Context,
        server: String = Settings(context).serverUrl,
    ) = RescheduleQueue(
        { NudgeDb.get(context) },
        server,
    )

    /** Every change waiting for [server], by default the one now
     * set up, in the order made. */
    fun changes(
        context: Context,
        server: String = Settings(context).serverUrl,
    ) = ChangeQueue(
        { NudgeDb.get(context) },
        server,
    )

    /**
     * The synced copy with this phone's waiting changes on top, as
     * the lists and the alarms show it; null before the first sync.
     */
    fun overlaid(context: Context): Overlaid? {
        // One read transaction: a sync that saves its copy and drops
        // the changes it has in between could otherwise give the old
        // copy without them, bringing back the old occurrence's
        // alarms.
        val db = io { NudgeDb.get(context) }
        val (copy, waiting) = io {
            db.runInTransaction<Pair<LocalCopy?, List<PendingChange>>> {
                CopyStore(db).load() to changes(context).load()
            }
        }
        copy ?: return null
        return Overlay.apply(copy, waiting, LocalDate.now(zoneOf(copy.timeZone)))
    }

    /** The delivery log entries waiting for [server], by default
     * the one now set up. */
    fun deliveries(
        context: Context,
        server: String = Settings(context).serverUrl,
    ) = DeliveryQueue(
        { NudgeDb.get(context) },
        server,
    )

    /**
     * Adds to the delivery log and sends it when there is a signal.
     * A log that cannot be saved is given up on: the alarms matter
     * more, and the server then shows those reminders as not
     * confirmed.
     */
    internal fun report(context: Context, entries: List<DeliveryEntry>) {
        if (entries.isEmpty()) {
            return
        }

        try {
            deliveries(context).add(entries)
        } catch (e: IOException) {
            return
        }

        DeliveryWorker.sendSoon(context)
    }

    /** Shown, or blocked when notifications are off for the app or
     * for its reminders channel. */
    private fun shownKind(context: Context): DeliveryKind {
        val channel = notifications(context).getNotificationChannel(CHANNEL_ID)
        val blocked = !notificationsEnabled(context)
            || channel?.importance == NotificationManager.IMPORTANCE_NONE
        return if (blocked) DeliveryKind.Blocked else DeliveryKind.Shown
    }

    /**
     * Brings the alarms in line with the copy: after a sync, at
     * start and after a reboot. Alarms and notifications of firings
     * that are gone are taken away; pending ones are set, and those
     * already due shown; ones showing are shown again (after a
     * reboot the notification is gone).
     */
    fun refresh(
        context: Context,
        /** What a sync said was answered elsewhere, if it did. */
        answers: List<ReminderAnswer>? = null,
    ) = synchronized(lock) {
        val store = firings(context)
        val shown = overlaid(context)
        val copy = shown?.copy
        val hidden = shown?.hidden.orEmpty()
        val before = store.load()
        val now = System.currentTimeMillis()
        // Changes the copy shows set their own alarms (a repeating
        // item moved on, a new due date); only those it could not
        // place keep their firings down.
        val planned = Firings.plan(
            copy,
            before,
            completes(context).itemIds() intersect hidden,
            now,
            reschedules(context).itemIds() intersect hidden,
        )
        val plan = if (answers == null) {
            planned
        } else {
            planned.copy(book = Firings.answered(planned.book, answers, now))
        }
        val quieted = planned.book.firings
            .filter { it.state == FiringState.Showing }
            .map { it.key }
            .toSet()
        store.save(plan.book)
        for (firing in plan.dropped) {
            alarmManager(context).cancel(fireIntent(context, firing))
            takeDown(context, firing.code)
        }

        for (firing in plan.book.firings) {
            when (firing.state) {
                FiringState.Pending -> {
                    // Snoozed elsewhere: its notification goes until
                    // then.
                    if (firing.key in quieted && firing.alarmAtMs > now) {
                        takeDown(context, firing.code)
                    }
                    setOrFire(context, firing, copy)
                }
                FiringState.Showing -> {
                    if (!justPosted(context, firing.code, now)) {
                        show(context, firing, copy)
                    }
                    if (!firing.shown && shownKind(context) == DeliveryKind.Shown) {
                        reportShown(context, firing)
                    }
                }
                FiringState.Done -> {
                    // Ones that just ran out of time may still show.
                    alarmManager(context).cancel(fireIntent(context, firing))
                    takeDown(context, firing.code)
                }
            }
        }
    }

    /** Takes a notification down, but for one just completed, which
     * says so and goes by itself. */
    private fun takeDown(context: Context, code: Int) {
        val until = confirming[code]
        if (until != null && SystemClock.elapsedRealtime() < until) {
            return
        }

        confirming.remove(code)
        notifications(context).cancel(code)
    }

    /** A re-post stops the sound of an alert still playing, so one
     * posted this recently is left alone. */
    const val ALERT_MS = 60L * 1000

    /** The notification is up and went up under [ALERT_MS] ago; a
     * sync just after the alarm (the server's backup push comes
     * then) would otherwise cut its first alert short. */
    private fun justPosted(context: Context, code: Int, now: Long): Boolean =
        notifications(context).activeNotifications.any {
            it.id == code && now - it.postTime < ALERT_MS
        }

    /** The alarm went off. */
    fun fire(context: Context, key: String) = synchronized(lock) {
        val store = firings(context)
        val book = store.load()
        val firing = book.firings.find { it.key == key } ?: return
        if (firing.state != FiringState.Pending) {
            return
        }

        val showing = firing.copy(
            state = FiringState.Showing,
            snoozedUntilMs = null,
        )
        store.save(book.replace(showing))
        Settings(context).lastFiredAt = System.currentTimeMillis()
        // The copy as the alarms were planned on, changes and all, so
        // the firing keeps the occurrence it was set for.
        show(context, showing, overlaid(context)?.copy)
        reportShown(
            context,
            showing,
            DeliveryEntry.of(firing, DeliveryKind.Fired, System.currentTimeMillis()),
        )
    }

    /**
     * Reports a notification that just went up, as shown or blocked.
     * A firing reported shown remembers it; one that was blocked is
     * reported shown at the first refresh that shows it after
     * notifications are back.
     */
    private fun reportShown(
        context: Context,
        firing: Firing,
        before: DeliveryEntry? = null,
    ) {
        val kind = shownKind(context)
        if (kind == DeliveryKind.Shown) {
            // Read again: showing it may have saved the occurrence.
            val store = firings(context)
            val book = store.load()
            book.firings.find { it.key == firing.key }?.let {
                store.save(book.replace(it.copy(shown = true)))
            }
        }

        report(
            context,
            listOfNotNull(
                before,
                DeliveryEntry.of(firing, kind, System.currentTimeMillis()),
            ),
        )
    }

    /** A notification action, or a swipe. */
    fun answer(context: Context, action: String, key: String) {
        synchronized(lock) {
            val store = firings(context)
            val book = store.load()
            val firing = book.firings.find { it.key == key } ?: return
            if (firing.state != FiringState.Showing) {
                return
            }

            val now = System.currentTimeMillis()
            when {
                action == ACTION_COMPLETE -> {
                    // Queued first: if that fails, the notification
                    // stays and can be tapped again.
                    val title = titleOf(context, firing.itemId)
                    val before = try {
                        val before = Undo.before(context, firing.itemId)
                        completes(context).add(
                            PendingComplete(firing.itemId, firing.occurrence),
                        )
                        before
                    } catch (e: IOException) {
                        Feedback.say(context, "Could not complete it. Try again.")
                        return
                    }

                    // Every firing of the item, before it is sent.
                    store.save(Firings.completeItem(book, firing.itemId))
                    Undo.hold(
                        context,
                        before,
                        listOf(DeliveryEntry.of(firing, DeliveryKind.Completed, now)),
                    )
                    for (done in book.firings) {
                        if (done.itemId == firing.itemId) {
                            alarmManager(context).cancel(fireIntent(context, done))
                            if (done.code != firing.code) {
                                notifications(context).cancel(done.code)
                            }
                        }
                    }
                    confirmCompleted(context, firing, title)
                    _completed.value += 1
                }

                action == ACTION_SWIPED && Firings.swipeEnds(firing, now) -> {
                    // Swiped again, or at the end of its day.
                    sayOnce(context, "It will not come back. It is listed in Missed.")
                    store.save(
                        book.replace(
                            firing.copy(
                                state = FiringState.Done,
                                answeredAtMs = now,
                                answerId = null,
                            ),
                        ),
                    )
                    Undo.answered(firing)
                    report(
                        context,
                        listOf(DeliveryEntry.of(firing, DeliveryKind.Swiped, now)),
                    )
                }

                action == ACTION_SNOOZE_SHORT
                    || action == ACTION_SNOOZE_LONG
                    || action == ACTION_SWIPED -> {
                    val wait = when (action) {
                        ACTION_SNOOZE_SHORT -> SNOOZE_SHORT_MS
                        ACTION_SNOOZE_LONG -> SNOOZE_LONG_MS
                        else -> RENOTIFY_MS
                    }
                    putBack(
                        context,
                        store,
                        book,
                        firing,
                        now + wait,
                        swiped = action == ACTION_SWIPED,
                        now,
                    )
                    if (action == ACTION_SWIPED) {
                        sayOnce(context, Feedback.SWIPED)
                    }
                }

                else -> return
            }
        }

        if (action == ACTION_COMPLETE) {
            CompleteWorker.sendSoon(context)
            refresh(context)
        }
    }

    private var saidAt = 0L

    /** Says [text] once for a "Clear all", not for each reminder. */
    private fun sayOnce(context: Context, text: String) {
        val now = SystemClock.elapsedRealtime()
        if (saidAt == 0L || now - saidAt > SAY_AGAIN_MS) {
            saidAt = now
            Feedback.say(context, text)
        }
    }

    private const val SAY_AGAIN_MS = 5_000L

    /**
     * Takes back the change that queued [key]: off the queue, and the
     * item's reminders as they were, those that showed showing again.
     * False if it is too late: it was sent, or the item has been
     * changed again since.
     */
    fun undo(context: Context, key: String): Boolean {
        synchronized(lock) {
            val step = Undo.take(key) ?: return false
            val itemId = step.before.itemId
            val was: FiringBook
            val restored: FiringBook
            try {
                val queue = changes(context, step.server)
                if (step.server != Settings(context).serverUrl
                    || step.changedSince(queue.rowsOf(itemId).map { it.key }.toSet())
                ) {
                    Undo.release(context, step)
                    return false
                }

                val store = firings(context)
                was = store.load()
                restored = restoreItem(was, itemId, step.before.firings, step.answered)
                // All or nothing: a completion taken back with its
                // reminder still done would never ring again.
                io {
                    NudgeDb.get(context).runInTransaction {
                        queue.undo(step.keys, step.replaced)
                        deliveries(context, step.server).remove(step.entries)
                        store.save(restored)
                    }
                }
            } catch (e: IOException) {
                // The change stands, and is sent.
                Undo.release(context, step)
                return false
            }

            // One it replaced is waiting again, with no worker.
            if (step.replaced.any { !it.sent }) {
                CompleteWorker.sendSoon(context)
            }

            val now = restored.firings.filter { it.itemId == itemId }
            val kept = now.map { it.code }.toSet()
            for (firing in was.firings) {
                if (firing.itemId == itemId) {
                    alarmManager(context).cancel(fireIntent(context, firing))
                    if (firing.code !in kept) {
                        notifications(context).cancel(firing.code)
                    }
                }
            }
            try {
                // At once, over the "Completed" the notification may
                // still say, which a refresh would leave alone.
                val copy = overlaid(context)?.copy
                for (firing in now) {
                    if (firing.state == FiringState.Showing) {
                        show(context, firing, copy)
                    }
                }
                refresh(context)
            } catch (e: IOException) {
                // It is undone; the next refresh sets the alarms.
            }
        }

        _completed.value += 1
        return true
    }

    private fun titleOf(context: Context, itemId: String): String? =
        try {
            overlaid(context)?.copy?.items?.find { it.id == itemId }?.title
        } catch (e: IOException) {
            null
        }

    /** Turns the reminder just completed into a word that it was,
     * with a repeating item's next date, in the same place: a toast
     * would be hidden behind the open notification shade. */
    private fun confirmCompleted(context: Context, firing: Firing, title: String?) {
        val copy = try {
            overlaid(context)?.copy
        } catch (e: IOException) {
            null
        }
        val next = copy?.items?.find { it.id == firing.itemId }
            ?.takeIf { it.repeat != null && it.repeat.occurrence != firing.occurrence }
            ?.due
        val today = LocalDate.now(copy?.let { zoneOf(it.timeZone) } ?: ZoneId.systemDefault())
        val shownAt = SystemClock.elapsedRealtime()
        confirming.values.removeIf { it <= shownAt }
        confirming[firing.code] = shownAt + CONFIRM_MS
        val notification = Notification.Builder(context, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle("Completed: ${title ?: "Reminder"}")
            .setContentText(next?.let { "Next: ${Words.movedTo(it, today)}" })
            .setCategory(Notification.CATEGORY_STATUS)
            .setOnlyAlertOnce(true)
            .setAutoCancel(true)
            .setTimeoutAfter(CONFIRM_MS)
            .setGroup(firing.key)
            .apply {
                Undo.keyOf(firing.itemId)?.let {
                    addAction(button("Undo", undoIntent(context, firing.code, it)))
                }
            }
            .setContentIntent(openApp(context, firing.code))
            .build()
        notifications(context).notify(firing.code, notification)
    }

    /** Takes a showing notification down until [untilMs]. */
    private fun putBack(
        context: Context,
        store: FiringStore,
        book: FiringBook,
        firing: Firing,
        untilMs: Long,
        swiped: Boolean,
        now: Long,
    ) {
        notifications(context).cancel(firing.code)
        val again = firing.copy(
            state = FiringState.Pending,
            alarmAtMs = untilMs,
            snoozedUntilMs = if (swiped) null else untilMs,
            snoozeEndMs = if (swiped) firing.snoozeEndMs else untilMs,
            shown = false,
            swiped = swiped,
            answeredAtMs = now,
            answerId = null,
        )
        store.save(book.replace(again))
        Undo.answered(firing)
        set(context, again)
        report(
            context,
            listOf(
                if (swiped) {
                    DeliveryEntry.of(firing, DeliveryKind.Swiped, now)
                } else {
                    DeliveryEntry.of(
                        firing,
                        DeliveryKind.Snoozed,
                        now,
                        untilMs = untilMs,
                    )
                },
            ),
        )
    }

    /** The firing behind a notification, and its item, for the
     * Snooze and Reschedule sheets; null if it is not showing. */
    fun showing(context: Context, key: String): Pair<Firing, ItemView?>? =
        synchronized(lock) {
            val firing = firings(context).load().firings
                .find { it.key == key && it.state == FiringState.Showing }
                ?: return null
            val item = overlaid(context)?.copy?.items
                ?.find { it.id == firing.itemId }
            firing to item
        }

    /**
     * Snoozes a showing notification until [untilMs], from the
     * Snooze sheet. Only this alarm moves; the item and its other
     * reminders stay as they are. False if it is no longer showing
     * or the time has passed.
     */
    fun snooze(context: Context, key: String, untilMs: Long): Boolean =
        synchronized(lock) {
            val store = firings(context)
            val book = store.load()
            val firing = book.firings.find { it.key == key }
                ?: return false
            val now = System.currentTimeMillis()
            if (firing.state != FiringState.Showing || untilMs <= now) {
                return false
            }

            putBack(context, store, book, firing, untilMs, swiped = false, now)
            true
        }

    /**
     * Moves the item behind a showing notification, from the
     * Reschedule sheet, to a day at its due time or on to its next
     * occurrence: queued for the server (which keeps a repeating
     * item's rule, so only this occurrence moves), and every firing
     * of the item put down until the next sync brings its new times.
     * Not queued if it is no longer showing, or the item has no next
     * occurrence.
     */
    fun reschedule(context: Context, key: String, to: RescheduleTo): Rescheduled {
        val change = synchronized(lock) {
            val store = firings(context)
            val book = store.load()
            val firing = book.firings.find { it.key == key }
                ?: return Rescheduled.Failed
            if (firing.state != FiringState.Showing) {
                return Rescheduled.Failed
            }

            val now = System.currentTimeMillis()
            val queued = try {
                val copy = overlaid(context)?.copy
                val item = copy?.items?.find { it.id == firing.itemId }
                if (to == RescheduleTo.NextOccurrence
                    && copy != null
                    && isLast(copy, item, firing.occurrence)
                ) {
                    return Rescheduled.LastTime
                }

                val pending = when (to) {
                    is RescheduleTo.Day -> PendingReschedule(
                        firing.itemId,
                        date = to.date.toString(),
                        time = item?.due?.time,
                        occurrence = firing.occurrence,
                    )

                    RescheduleTo.NextOccurrence -> PendingReschedule(
                        firing.itemId,
                        skip = firing.occurrence ?: return Rescheduled.Failed,
                    )
                }
                val before = Undo.before(context, firing.itemId)
                reschedules(context).add(pending)
                Undo.hold(
                    context,
                    before,
                    listOf(DeliveryEntry.of(firing, DeliveryKind.Rescheduled, now)),
                )
                pending
            } catch (e: IOException) {
                return Rescheduled.Failed
            }

            store.save(rescheduleItem(book, firing.itemId))
            for (done in book.firings) {
                if (done.itemId == firing.itemId) {
                    alarmManager(context).cancel(fireIntent(context, done))
                    notifications(context).cancel(done.code)
                }
            }
            queued
        }

        changed(context)
        return Rescheduled.Moved(change, movedTo(context, change))
    }

    /** Whether the server's dates say [item] does not repeat again
     * after [occurrence]. */
    private fun isLast(copy: LocalCopy, item: ItemView?, occurrence: String?): Boolean {
        if (item?.repeat == null || item.repeat.occurrence != occurrence) {
            return false
        }

        val today = LocalDate.now(zoneOf(copy.timeZone))
        val next = Overlay.nextOf(copy, item.id, today)
        return next != null && next.next == null
    }

    /** The date [change] moved its item to: the one picked, or for a
     * skip the one the copy now has; null while the phone does not
     * know it. */
    fun movedTo(context: Context, change: PendingReschedule): DueView? {
        change.date?.let { return DueView(it, change.time) }
        val item = try {
            overlaid(context)?.copy?.items?.find { it.id == change.itemId }
        } catch (e: IOException) {
            null
        }
        return item?.takeIf { it.repeat?.occurrence != change.skip }?.due
    }

    /** After a change is queued: sends it when there is a signal and
     * sets the alarms of the item's new dates now. Those can be set
     * again later, so a failure here does not undo the change. */
    private fun changed(context: Context) {
        CompleteWorker.sendSoon(context)
        try {
            refresh(context)
        } catch (e: IOException) {
            // The next refresh, at the next sync, sets them.
        }
        _completed.value += 1
    }

    /**
     * Completes [itemId] from the app's lists: queued for the server
     * with [occurrence], the one the sheet showed, and every firing
     * of the item put down. False if the item is not shown, has moved
     * on from [occurrence] since, or the queue cannot be read or
     * saved.
     */
    fun completeItem(
        context: Context,
        itemId: String,
        occurrence: String?,
    ): Boolean {
        synchronized(lock) {
            try {
                shownAt(context, itemId, occurrence) ?: return false
                completes(context).add(PendingComplete(itemId, occurrence))
            } catch (e: IOException) {
                return false
            }

            putDownQuietly(context, itemId) { book ->
                Firings.completeItem(book, itemId)
            }
        }

        changed(context)
        return true
    }

    /** The item as the lists show it, if still at [occurrence] (null
     * for one that does not repeat). */
    private fun shownAt(
        context: Context,
        itemId: String,
        occurrence: String?,
    ): ItemView? = overlaid(context)?.copy?.items
        ?.find { it.id == itemId }
        ?.takeIf { it.repeat?.occurrence == occurrence }

    /** [putDown], where a failure leaves the alarms to the refresh
     * after: the change is already queued. */
    private fun putDownQuietly(
        context: Context,
        itemId: String,
        change: (FiringBook) -> FiringBook,
    ) {
        try {
            putDown(context, itemId, change)
        } catch (e: IOException) {
            // The refresh after takes the old alarms down.
        }
    }

    /**
     * Moves [itemId] from the app's lists, as the Reschedule sheet of
     * a reminder does. Failed if the item is not shown, has moved on
     * from [occurrence] (the one the sheet showed), cannot skip, or
     * the queue cannot be read or saved.
     */
    fun moveItem(
        context: Context,
        itemId: String,
        occurrence: String?,
        to: RescheduleTo,
    ): Rescheduled {
        val change = synchronized(lock) {
            val queued = try {
                val item = shownAt(context, itemId, occurrence)
                    ?: return Rescheduled.Failed
                val copy = overlaid(context)?.copy
                if (to == RescheduleTo.NextOccurrence
                    && copy != null
                    && isLast(copy, item, occurrence)
                ) {
                    return Rescheduled.LastTime
                }

                val pending = when (to) {
                    is RescheduleTo.Day -> PendingReschedule(
                        itemId,
                        date = to.date.toString(),
                        time = item.due?.time,
                        occurrence = occurrence,
                    )

                    RescheduleTo.NextOccurrence -> PendingReschedule(
                        itemId,
                        skip = occurrence ?: return Rescheduled.Failed,
                    )
                }
                val before = Undo.before(context, itemId)
                reschedules(context).add(pending)
                Undo.hold(context, before)
                pending
            } catch (e: IOException) {
                return Rescheduled.Failed
            }

            putDownQuietly(context, itemId) { book ->
                rescheduleItem(book, itemId)
            }
            queued
        }

        changed(context)
        return Rescheduled.Moved(change, movedTo(context, change))
    }

    /**
     * Adds a new item made on the phone, [title] on [list], due on
     * [due] if given: queued for the server under an id made here,
     * and shown at once. Null if the queue cannot be saved; else the
     * new item's id.
     */
    fun addItem(
        context: Context,
        title: String,
        list: String = "inbox",
        due: LocalDate? = null,
    ): String? = addItem(
        context,
        NewItem(
            id = UUID.randomUUID().toString(),
            title = title.trim(),
            list = list,
            due = due?.let { DueView(it.toString()) },
        ),
    )

    /** Adds [item], as [addItem] does; null if it could not be
     * saved. */
    fun addItem(context: Context, item: NewItem): String? {
        try {
            changes(context).addCreate(item)
        } catch (e: IOException) {
            return null
        }

        CompleteWorker.sendSoon(context)
        _completed.value += 1
        return item.id
    }

    /**
     * Saves what the editor holds for the item it [opened], as the
     * changes from there, shown at once. A new due date puts the
     * item's firings down, as a reschedule does, and its new alarms
     * are set from the copy. False if the item is not shown, has
     * moved on to another occurrence since, or the queue cannot be
     * read or saved.
     */
    fun editItem(context: Context, opened: ItemView, draft: ItemDraft): Boolean {
        val itemId = opened.id
        synchronized(lock) {
            val changes = try {
                // Only what was edited since the editor opened, and only
                // while the item is still at the occurrence it showed.
                shownAt(context, itemId, opened.repeat?.occurrence)
                    ?: return false
                Edits.of(opened, draft).also {
                    if (it.isNotEmpty()) {
                        val before = Undo.before(context, itemId)
                        changes(context).addAll(it)
                        Undo.hold(context, before)
                    }
                }
            } catch (e: IOException) {
                return false
            }
            if (changes.isEmpty()) {
                return true
            }

            if (changes.any { it.kind == ChangeRow.DUE || it.kind == ChangeRow.CLEAR_DUE }) {
                putDownQuietly(context, itemId) { book -> rescheduleItem(book, itemId) }
            }
        }

        changed(context)
        return true
    }

    /** Makes [projectId] a [checklist], or an ordinary project:
     * queued, and shown at once. False if it could not be saved. */
    fun setChecklist(context: Context, projectId: String, checklist: Boolean): Boolean {
        try {
            changes(context).add(
                ChangeRow.CHECKLIST,
                projectId,
                NudgeJson.encodeToString(ChecklistBody.serializer(), ChecklistBody(checklist)),
            )
        } catch (e: IOException) {
            return false
        }

        CompleteWorker.sendSoon(context)
        _completed.value += 1
        return true
    }

    /** Deletes [itemId]: queued, hidden at once, its alarms and
     * notifications taken down. */
    fun deleteItem(context: Context, itemId: String): Boolean {
        synchronized(lock) {
            try {
                val before = Undo.before(context, itemId)
                changes(context).add(ChangeRow.DELETE, itemId)
                Undo.hold(context, before)
            } catch (e: IOException) {
                return false
            }

            putDownQuietly(context, itemId) { book ->
                Firings.completeItem(book, itemId)
            }
        }

        changed(context)
        return true
    }

    /** Saves [change] of the book, then takes down every alarm and
     * notification of the item; the refresh after sets those of its
     * new dates. */
    private fun putDown(
        context: Context,
        itemId: String,
        change: (FiringBook) -> FiringBook,
    ) {
        val store = firings(context)
        val book = store.load()
        store.save(change(book))
        for (done in book.firings) {
            if (done.itemId == itemId) {
                alarmManager(context).cancel(fireIntent(context, done))
                notifications(context).cancel(done.code)
            }
        }
    }

    /**
     * The server refused the reschedule of [itemId] for good: its
     * reminders that came due go back to being unanswered, so the
     * Missed tab lists them.
     */
    fun rescheduleRefused(context: Context, itemId: String) =
        synchronized(lock) {
            val store = firings(context)
            store.save(
                rescheduleRefused(store.load(), itemId, System.currentTimeMillis()),
            )
        }

    fun canScheduleExact(context: Context): Boolean =
        Build.VERSION.SDK_INT < Build.VERSION_CODES.S
            || alarmManager(context).canScheduleExactAlarms()

    fun notificationsEnabled(context: Context): Boolean =
        notifications(context).areNotificationsEnabled()

    private fun setOrFire(context: Context, firing: Firing, copy: LocalCopy?) {
        if (firing.alarmAtMs > System.currentTimeMillis()) {
            // Reported once, when an alarm is first really set; with
            // exact alarms not allowed, at the first refresh after
            // they are.
            if (set(context, firing) && !firing.scheduled) {
                val store = firings(context)
                val book = store.load()
                book.firings.find { it.key == firing.key }?.let {
                    store.save(book.replace(it.copy(scheduled = true)))
                }
                report(
                    context,
                    listOf(
                        DeliveryEntry.of(
                            firing,
                            DeliveryKind.Scheduled,
                            System.currentTimeMillis(),
                        ),
                    ),
                )
            }
            return
        }

        val showing = firing.copy(
            state = FiringState.Showing,
            snoozedUntilMs = null,
        )
        val store = firings(context)
        store.save(store.load().replace(showing))
        show(context, showing, copy)
        reportShown(context, showing)
    }

    /** Sets the firing's alarm; false if exact alarms are not
     * allowed. */
    private fun set(context: Context, firing: Firing): Boolean {
        val manager = alarmManager(context)
        if (!canScheduleExact(context)) {
            return false
        }

        return try {
            val info = AlarmManager.AlarmClockInfo(
                firing.alarmAtMs,
                openApp(context, firing.code),
            )
            manager.setAlarmClock(info, fireIntent(context, firing))
            true
        } catch (e: SecurityException) {
            // Exact alarms were taken away between the check and
            // here; the status line says so.
            false
        }
    }

    private fun show(context: Context, firing: Firing, copy: LocalCopy?) {
        val notifications = notifications(context)
        ensureChannel(notifications)
        val item = copy?.items?.find { it.id == firing.itemId }
        val occurrence = item?.repeat?.occurrence
        if (occurrence != firing.occurrence) {
            val store = firings(context)
            val shown = firing.copy(occurrence = occurrence)
            store.save(store.load().replace(shown))
        }

        val left = firing.dueMs + Firings.SHOW_FOR_MS -
            System.currentTimeMillis()
        val zone = copy?.let { zoneOf(it.timeZone) } ?: ZoneId.systemDefault()
        val text = item?.due?.let { Words.due(it, LocalDate.now(zone)) }
            ?: Words.instant(Instant.ofEpochMilli(firing.fireAtMs), zone)
        val notification = Notification.Builder(context, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(item?.title ?: "Reminder")
            .setContentText(text)
            .apply {
                if (firing.swiped) {
                    val why = "$text\n${Feedback.CAME_BACK}"
                    setSubText("Back after a swipe")
                    setStyle(Notification.BigTextStyle().bigText(why))
                }
            }
            .setCategory(Notification.CATEGORY_REMINDER)
            .setWhen(firing.fireAtMs)
            .setShowWhen(true)
            .setAutoCancel(false)
            // Refreshes after each sync put it up again; only the
            // first time, or after a swipe, may sound or pop up.
            .setOnlyAlertOnce(true)
            .setTimeoutAfter(maxOf(left, 1L))
            .setContentIntent(editIntent(context, firing))
            // Each on its own: Android bundles ungrouped ones, and a
            // tap on the bundle only opens the app.
            .setGroup(firing.key)
            .setDeleteIntent(actionIntent(context, ACTION_SWIPED, firing))
            .addAction(button("Complete", actionIntent(context, ACTION_COMPLETE, firing)))
            .addAction(button("Snooze", sheetIntent(context, SHEET_SNOOZE, firing)))
            .addAction(button("Reschedule", sheetIntent(context, SHEET_RESCHEDULE, firing)))
            .build()
        confirming.remove(firing.code)
        notifications.notify(firing.code, notification)
    }

    internal fun ensureChannel(notifications: NotificationManager) {
        if (notifications.getNotificationChannel(CHANNEL_ID) != null) {
            return
        }

        val channel = NotificationChannel(
            CHANNEL_ID,
            "Reminders",
            NotificationManager.IMPORTANCE_HIGH,
        )
        channel.description = "Reminders of Nudge items"
        notifications.createNotificationChannel(channel)
    }

    private fun button(title: String, intent: PendingIntent): Notification.Action =
        Notification.Action.Builder(null as Icon?, title, intent).build()

    private fun fireIntent(context: Context, firing: Firing): PendingIntent =
        actionIntent(context, ACTION_FIRE, firing)

    /** One request code per firing and action, so none replaces
     * another's pending intent. */
    private fun actionIntent(
        context: Context,
        action: String,
        firing: Firing,
    ): PendingIntent {
        val intent = Intent(context, AlarmReceiver::class.java)
            .setAction(action)
            .putExtra(EXTRA_KEY, firing.key)
        val slot = when (action) {
            ACTION_FIRE -> 0
            ACTION_COMPLETE -> 1
            ACTION_SNOOZE_SHORT -> 2
            ACTION_SNOOZE_LONG -> 3
            else -> 4
        }
        return PendingIntent.getBroadcast(
            context,
            firing.code * 8 + slot,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }

    /** Undoes the change that queued [key], from the notification
     * that says it was made. */
    private fun undoIntent(context: Context, code: Int, key: String): PendingIntent =
        PendingIntent.getBroadcast(
            context,
            code * 8,
            Intent(context, AlarmReceiver::class.java)
                .setAction(ACTION_UNDO)
                .putExtra(EXTRA_KEY, key),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

    /** Opens the Snooze or Reschedule sheet for the firing. */
    private fun sheetIntent(
        context: Context,
        sheet: String,
        firing: Firing,
    ): PendingIntent {
        val intent = Intent(context, ReminderActivity::class.java)
            .putExtra(EXTRA_KEY, firing.key)
            .putExtra(EXTRA_SHEET, sheet)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK)
        return PendingIntent.getActivity(
            context,
            firing.code * 8 + if (sheet == SHEET_SNOOZE) 5 else 6,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }

    /** Opens the item's editor, with the main screen under it:
     * closing the editor (or an item that is gone) leaves the app
     * open there, on the page it last showed. */
    private fun editIntent(context: Context, firing: Firing): PendingIntent {
        val lists = Intent(context, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        val editor = Intent(context, EditActivity::class.java)
            .putExtra(EXTRA_ITEM, firing.itemId)
        return PendingIntent.getActivities(
            context,
            firing.code * 8 + 7,
            arrayOf(lists, editor),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }

    private fun openApp(context: Context, code: Int): PendingIntent {
        val intent = Intent(context, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP)
        return PendingIntent.getActivity(
            context,
            code,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }

    private fun alarmManager(context: Context): AlarmManager =
        context.getSystemService(AlarmManager::class.java)

    private fun notifications(context: Context): NotificationManager =
        context.getSystemService(NotificationManager::class.java)

    private fun FiringBook.replace(firing: Firing): FiringBook =
        copy(firings = firings.map { if (it.key == firing.key) firing else it })
}

fun zoneOf(id: String): ZoneId =
    try {
        ZoneId.of(id)
    } catch (e: java.time.DateTimeException) {
        ZoneId.systemDefault()
    }
