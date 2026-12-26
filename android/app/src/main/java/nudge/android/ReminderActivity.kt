package nudge.android

import android.app.DatePickerDialog
import android.app.TimePickerDialog
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.os.SystemClock
import android.text.format.DateFormat
import android.view.accessibility.AccessibilityManager
import java.io.IOException
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalAccessibilityManager
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.lifecycle.ViewModel
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime
import java.util.Calendar
import kotlinx.coroutines.delay

/** What the Reschedule or Snooze sheet did, kept while the phone is
 * turned: the reminder is gone by then, so the sheet could not open
 * again. */
class RescheduledModel : ViewModel() {
    data class Done(val title: String, val zone: ZoneId, val result: Rescheduled)

    var done by mutableStateOf<Done?>(null)

    /** The server's answer, kept here once seen: the worker keeps
     * only the last few. */
    var outcome by mutableStateOf<CompleteOutcome?>(null)

    /** The item's title and what Snooze came to. */
    var snoozed by mutableStateOf<Pair<String, RescheduleNotice>?>(null)

    /** Whether the reschedule can still be undone. */
    var held by mutableStateOf(false)

    /** When its Undo goes, by [SystemClock.elapsedRealtime]. */
    var heldUntilMs = 0L

    /** What Undo came to. */
    var undone by mutableStateOf<RescheduleNotice?>(null)
}

/**
 * The Snooze and Reschedule sheets that a reminder's buttons open,
 * and the sheet of an item tapped in the lists (Complete, or a new
 * date).
 * Snooze moves only this alarm; Reschedule moves the item, keeping
 * a repeating item's rule. After one choice a reminder's sheet says
 * what came of it, then closes; an item's closes at once, and the
 * lists under it say it.
 */
class ReminderActivity : ComponentActivity() {
    private val model: RescheduledModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        intent.getStringExtra(Alarms.EXTRA_ITEM)?.let {
            openItem(it)
            return
        }

        if (model.done != null) {
            setContent { Themed { model.done?.let { DoneSheet(it) } } }
            return
        }

        model.snoozed?.let { (title, notice) ->
            setContent { Themed { NoticeSheet(title, notice) } }
            return
        }

        val key = intent.getStringExtra(Alarms.EXTRA_KEY)
        val sheet = intent.getStringExtra(Alarms.EXTRA_SHEET)
        val showing = key?.let { Alarms.showing(this, it) }
        if (key == null || showing == null) {
            Feedback.say(this, "That reminder is no longer showing.")
            finish()
            return
        }

        val item = showing.second
        val title = item?.title ?: "Reminder"
        val zone = try {
            Alarms.overlaid(this)?.copy?.let { zoneOf(it.timeZone) }
        } catch (e: IOException) {
            null
        } ?: ZoneId.systemDefault()
        setContent {
            Themed {
                val done = model.done
                val snoozed = model.snoozed
                if (done != null) {
                    DoneSheet(done)
                } else if (snoozed != null) {
                    NoticeSheet(snoozed.first, snoozed.second)
                } else if (sheet == Alarms.SHEET_RESCHEDULE) {
                    RescheduleSheet(key, title, item, zone)
                } else {
                    SnoozeSheet(key, title)
                }
            }
        }
    }

    /** The sheet for an item tapped in the app's lists: Complete,
     * or move it, with no signal needed. */
    private fun openItem(itemId: String) {
        val copy = try {
            Alarms.overlaid(this)?.copy
        } catch (e: IOException) {
            null
        }
        val item = copy?.items?.find { it.id == itemId }
        if (item == null) {
            Feedback.say(this, "That item is no longer in Nudge.")
            finish()
            return
        }

        setContent {
            Themed {
                ItemSheet(item, zoneOf(copy.timeZone))
            }
        }
    }

    @Composable
    private fun Themed(content: @Composable () -> Unit) {
        NudgeTheme {
            Dialog(onDismissRequest = { finish() }) {
                Surface(
                    shape = MaterialTheme.shapes.large,
                    tonalElevation = 6.dp,
                ) {
                    content()
                }
            }
        }
    }

    @Composable
    private fun ItemSheet(item: ItemView, zone: ZoneId) {
        // The lists' today, in the owner's zone, not the phone's.
        val today by rememberToday(zone)
        // Each choice is for the occurrence shown; one a sync moved
        // on meanwhile is refused, to be opened again.
        val occurrence = item.repeat?.occurrence
        val due = item.due?.date?.let { runCatching { LocalDate.parse(it) }.getOrNull() }
        Sheet(item.title, item.due?.let { Words.due(it, today) } ?: "No due date") {
            Option("Complete") {
                // The lists complete it, as their round button does,
                // so that it can be undone there.
                setResult(
                    RESULT_OK,
                    Intent()
                        .putExtra(Alarms.EXTRA_ITEM, item.id)
                        .putExtra(EXTRA_OCCURRENCE, occurrence),
                )
                finish()
            }
            if (item.repeat != null) {
                Option(ReminderChoices.nextTime(nextDay(item, today), today)) {
                    move(item.id, occurrence, RescheduleTo.NextOccurrence, today)
                }
            }
            for (choice in ReminderChoices.reschedules(due, today)) {
                Option(choice.label) {
                    move(item.id, occurrence, RescheduleTo.Day(choice.value), today)
                }
            }
            Option("Pick a date…") {
                pickDate(due ?: today, today) {
                    move(item.id, occurrence, RescheduleTo.Day(it), today)
                }
            }
            Option("Edit…") {
                startActivity(
                    Intent(this, EditActivity::class.java)
                        .putExtra(Alarms.EXTRA_ITEM, item.id),
                )
                finish()
            }
        }
    }

    private fun move(
        itemId: String,
        occurrence: String?,
        to: RescheduleTo,
        today: LocalDate,
    ) {
        val result = Alarms.moveItem(this, itemId, occurrence, to)
        val said = Feedback.moved(result, today)
        if (result is Rescheduled.Moved) {
            Feedback.offerUndo(this, said, itemId)
        } else {
            Feedback.say(this, said)
        }
        // With no next time, the menu stays for a date to be picked.
        if (result != Rescheduled.LastTime) {
            finish()
        }
    }

    @Composable
    private fun SnoozeSheet(key: String, title: String) {
        Sheet("Snooze", title) {
            // Counted from the tap, not from when the sheet opened.
            Option("10 minutes") {
                snooze(key, title, fromNow(Alarms.SNOOZE_SHORT_MS))
            }
            Option("1 hour") {
                snooze(key, title, fromNow(Alarms.SNOOZE_LONG_MS))
            }
            Option("Until a time…") { pickTime(key, title) }
        }
    }

    @Composable
    private fun RescheduleSheet(
        key: String,
        title: String,
        item: ItemView?,
        zone: ZoneId,
    ) {
        val today by rememberToday(zone)
        val choose = { to: RescheduleTo ->
            // A second tap before the sheet changes is not a choice.
            if (model.done == null) {
                model.done = RescheduledModel.Done(
                    title,
                    zone,
                    Alarms.reschedule(this, key, to),
                )
                model.held = model.done?.result is Rescheduled.Moved
                model.heldUntilMs = SystemClock.elapsedRealtime() +
                    readTime(UNDO_MS).coerceAtMost(Undo.HOLD_MS - 1_000)
            }
        }
        val due = item?.due?.date?.let { runCatching { LocalDate.parse(it) }.getOrNull() }
        Sheet("Reschedule", title) {
            if (item?.repeat != null) {
                Option(ReminderChoices.nextTime(nextDay(item, today), today)) {
                    choose(RescheduleTo.NextOccurrence)
                }
            }
            for (choice in ReminderChoices.reschedules(due, today)) {
                Option(choice.label) {
                    choose(RescheduleTo.Day(choice.value))
                }
            }
            Option("Pick a date…") {
                pickDate(due ?: today, today) {
                    choose(RescheduleTo.Day(it))
                }
            }
        }
    }

    /** The day "next time it repeats" means, if the phone knows;
     * read again after a sync, which may bring it. */
    @Composable
    private fun nextDay(item: ItemView, today: LocalDate): LocalDate? {
        val syncs by Syncer.finished.collectAsState()
        return remember(item.id, today, syncs) {
            val copy = try {
                Alarms.overlaid(this)?.copy
            } catch (e: IOException) {
                null
            }
            copy?.let { Overlay.nextOf(it, item.id, today)?.next }
                ?.let { runCatching { LocalDate.parse(it) }.getOrNull() }
        }
    }

    /** What the Reschedule sheet turns into after a choice: the new
     * date, and whether the server has it. Closes by itself once it
     * has gone well; a failure stays until it is closed. */
    @Composable
    private fun DoneSheet(done: RescheduledModel.Done) {
        model.undone?.let {
            NoticeSheet(done.title, it)
            return
        }

        val today by rememberToday(done.zone)
        val outcomes by CompleteWorker.outcomes.collectAsState()
        val syncs by Syncer.finished.collectAsState()
        val moved = done.result as? Rescheduled.Moved
        val answer = moved?.let { outcomes[it.change.key] }
        LaunchedEffect(answer) {
            if (answer != null) {
                model.outcome = answer
            }
        }
        val outcome = answer ?: model.outcome
        // The sync brings a next date the phone did not know, or the
        // server's own where the phone's was off (a skip sent after
        // midnight).
        val due = remember(moved, syncs) {
            moved?.let { Alarms.movedTo(this, it.change) ?: it.due }
        }
        var late by remember { mutableStateOf(false) }
        // Undo is offered first; then it is sent.
        LaunchedEffect(model.held) {
            if (model.held) {
                delay(model.heldUntilMs - SystemClock.elapsedRealtime())
                model.held = false
                moved?.let { Undo.settle(it.change.key) }
            } else {
                delay(SYNC_WAIT_MS)
                late = true
            }
        }
        val notice = RescheduleNotice.of(
            moved?.copy(due = due) ?: done.result,
            outcome,
            late,
            today,
        )
        if (moved != null && model.held) {
            DoneContent(
                notice.copy(note = "Saved on this phone. It syncs once this closes."),
                done.title,
                undo = { undo(moved.change.key) },
            ) { finish() }
        } else {
            NoticeSheet(done.title, notice)
        }
    }

    private fun undo(key: String) {
        val ok = Alarms.undo(this, key)
        model.held = false
        model.undone = if (ok) {
            RescheduleNotice(
                heading = "Not rescheduled",
                date = null,
                note = "Undone. The reminder is showing again.",
                closes = true,
            )
        } else {
            RescheduleNotice(
                heading = "Rescheduled",
                date = null,
                note = Feedback.TOO_LATE,
                closes = false,
            )
        }
    }

    override fun onStop() {
        // The Undo goes with the sheet, but not when the phone is
        // turned.
        val moved = model.done?.result as? Rescheduled.Moved
        if (!isChangingConfigurations && moved != null) {
            model.held = false
            Undo.settle(moved.change.key)
        }
        super.onStop()
    }

    /** How long to leave words up, for this phone's settings. */
    private fun readTime(ms: Long): Long = if (Build.VERSION.SDK_INT >= 29) {
        getSystemService(AccessibilityManager::class.java)
            .getRecommendedTimeoutMillis(
                ms.toInt(),
                AccessibilityManager.FLAG_CONTENT_TEXT or
                    AccessibilityManager.FLAG_CONTENT_CONTROLS,
            )
            .toLong()
    } else {
        ms
    }

    /** What was done, closing by itself once it has gone well. */
    @Composable
    private fun NoticeSheet(title: String, notice: RescheduleNotice) {
        val readMs = LocalAccessibilityManager.current
            ?.calculateRecommendedTimeoutMillis(READ_MS, containsText = true, containsControls = true)
            ?: READ_MS
        LaunchedEffect(notice.closes, notice.date, notice.note) {
            if (notice.closes) {
                delay(readMs)
                finish()
            }
        }
        DoneContent(notice, title) { finish() }
    }

    @Composable
    private fun Sheet(
        heading: String,
        title: String,
        options: @Composable () -> Unit,
    ) {
        Column(Modifier.padding(vertical = 16.dp)) {
            Text(
                heading,
                style = MaterialTheme.typography.titleLarge,
                modifier = Modifier.padding(horizontal = 24.dp),
            )
            Text(
                title,
                style = MaterialTheme.typography.bodyMedium,
                modifier = Modifier.padding(
                    start = 24.dp,
                    end = 24.dp,
                    bottom = 8.dp,
                ),
            )
            options()
            TextButton(
                onClick = { finish() },
                modifier = Modifier
                    .padding(horizontal = 16.dp)
                    .align(Alignment.End),
            ) { Text("Cancel") }
        }
    }

    @Composable
    private fun Option(label: String, onClick: () -> Unit) {
        TextButton(
            onClick = onClick,
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 8.dp),
        ) {
            Text(label, Modifier.fillMaxWidth())
        }
    }

    private fun fromNow(ms: Long): ZonedDateTime =
        ZonedDateTime.now().plusNanos(ms * 1_000_000)

    private fun snooze(key: String, title: String, until: ZonedDateTime) {
        // A second tap before the sheet changes is not a choice.
        if (model.snoozed != null) {
            return
        }

        val ok = Alarms.snooze(this, key, until.toInstant().toEpochMilli())
        model.snoozed = title to Feedback.snoozed(
            until.takeIf { ok },
            LocalDate.now(until.zone),
            Alarms.canScheduleExact(this),
        )
    }

    private fun pickTime(key: String, title: String) {
        val now = ZonedDateTime.now()
        val dialog = TimePickerDialog(
            this,
            { _, hour, minute ->
                val until = ReminderChoices.snoozeUntil(
                    LocalTime.of(hour, minute),
                    ZonedDateTime.now(),
                )
                snooze(key, title, until)
            },
            now.hour,
            now.minute,
            DateFormat.is24HourFormat(this),
        )
        dialog.setOnCancelListener { finish() }
        dialog.show()
    }

    /** A date from [start], none before [today]. */
    private fun pickDate(
        start: LocalDate,
        today: LocalDate,
        then: (LocalDate) -> Unit,
    ) {
        val dialog = DatePickerDialog(
            this,
            { _, year, month, day -> then(LocalDate.of(year, month + 1, day)) },
            start.year,
            start.monthValue - 1,
            start.dayOfMonth,
        )
        dialog.datePicker.firstDayOfWeek = Calendar.SUNDAY
        // The picker reads its bound in the phone's zone.
        dialog.datePicker.minDate = today
            .atStartOfDay(ZoneId.systemDefault())
            .toInstant()
            .toEpochMilli()
        dialog.setOnCancelListener { finish() }
        dialog.show()
    }

    companion object {
        /** With a completion handed back to the lists: the occurrence
         * the sheet showed. */
        const val EXTRA_OCCURRENCE = "occurrence"

        /** How long the sheet says "Syncing" before it says the
         * change is still waiting. */
        private const val SYNC_WAIT_MS = 5_000L

        /** How long the outcome stays up before the sheet closes. */
        private const val READ_MS = 4_000L

        /** How long the sheet offers Undo before it syncs. */
        private const val UNDO_MS = 6_000L
    }
}

@Composable
internal fun DoneContent(
    notice: RescheduleNotice,
    title: String,
    undo: (() -> Unit)? = null,
    close: () -> Unit,
) {
    Column(
        Modifier
            .fillMaxWidth()
            .padding(vertical = 16.dp),
    ) {
        Column(
            Modifier
                .padding(horizontal = 24.dp)
                .semantics(mergeDescendants = true) { liveRegion = LiveRegionMode.Polite },
        ) {
            Text(notice.heading, style = MaterialTheme.typography.titleLarge)
            Text(title, style = MaterialTheme.typography.bodyMedium)
            notice.date?.let {
                Text(
                    it,
                    style = MaterialTheme.typography.titleMedium,
                    color = MaterialTheme.colorScheme.primary,
                    modifier = Modifier.padding(top = 16.dp),
                )
            }
            Text(
                notice.note,
                style = MaterialTheme.typography.bodyMedium,
                modifier = Modifier.padding(top = if (notice.date == null) 16.dp else 4.dp),
            )
        }
        Row(
            Modifier
                .padding(start = 16.dp, end = 16.dp, top = 8.dp)
                .align(Alignment.End),
        ) {
            undo?.let { TextButton(onClick = it) { Text("Undo") } }
            TextButton(onClick = close) { Text("OK") }
        }
    }
}
