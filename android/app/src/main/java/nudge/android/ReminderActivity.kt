package nudge.android

import android.app.DatePickerDialog
import android.app.TimePickerDialog
import android.content.Intent
import android.os.Bundle
import android.text.format.DateFormat
import android.widget.Toast
import java.io.IOException
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.foundation.layout.Column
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

/** What the Reschedule sheet did, kept while the phone is turned: the
 * reminder is gone by then, so the sheet could not open again. */
class RescheduledModel : ViewModel() {
    data class Done(val title: String, val zone: ZoneId, val result: Rescheduled)

    var done by mutableStateOf<Done?>(null)

    /** The server's answer, kept here once seen: the worker keeps
     * only the last few. */
    var outcome by mutableStateOf<CompleteOutcome?>(null)
}

/**
 * The Snooze and Reschedule sheets that a reminder's buttons open,
 * and the sheet of an item tapped in the lists (Complete, or a new
 * date).
 * Snooze moves only this alarm; Reschedule moves the item, keeping
 * a repeating item's rule. The sheet closes after one choice, and
 * closes at once if the reminder is no longer showing; a reminder's
 * Reschedule first says what came of it.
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

        val key = intent.getStringExtra(Alarms.EXTRA_KEY)
        val sheet = intent.getStringExtra(Alarms.EXTRA_SHEET)
        val showing = key?.let { Alarms.showing(this, it) }
        if (key == null || showing == null) {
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
                if (done != null) {
                    DoneSheet(done)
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
                done(
                    Alarms.completeItem(this, item.id, occurrence),
                    "Could not complete it. Open it again.",
                )
            }
            if (item.repeat != null) {
                Option(ReminderChoices.nextTime(nextDay(item, today), today)) {
                    move(item.id, occurrence, RescheduleTo.NextOccurrence)
                }
            }
            for (choice in ReminderChoices.reschedules(due, today)) {
                Option(choice.label) {
                    move(item.id, occurrence, RescheduleTo.Day(choice.value))
                }
            }
            Option("Pick a date…") {
                pickDate(due ?: today, today) {
                    move(item.id, occurrence, RescheduleTo.Day(it))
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

    private fun move(itemId: String, occurrence: String?, to: RescheduleTo) {
        done(
            Alarms.moveItem(this, itemId, occurrence, to),
            "Could not reschedule it. Open it again.",
        )
    }

    private fun done(ok: Boolean, failure: String) {
        if (!ok) {
            failed(failure)
        }
        finish()
    }

    @Composable
    private fun SnoozeSheet(key: String, title: String) {
        Sheet("Snooze", title) {
            // Counted from the tap, not from when the sheet opened.
            Option("10 minutes") {
                snooze(key, fromNow(Alarms.SNOOZE_SHORT_MS))
            }
            Option("1 hour") {
                snooze(key, fromNow(Alarms.SNOOZE_LONG_MS))
            }
            Option("Until a time…") { pickTime(key) }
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
        LaunchedEffect(Unit) {
            delay(SYNC_WAIT_MS)
            late = true
        }
        val notice = RescheduleNotice.of(
            moved?.copy(due = due) ?: done.result,
            outcome,
            late,
            today,
        )
        val readMs = LocalAccessibilityManager.current
            ?.calculateRecommendedTimeoutMillis(READ_MS, containsText = true, containsControls = true)
            ?: READ_MS
        LaunchedEffect(notice.closes, notice.date, notice.note) {
            if (notice.closes) {
                delay(readMs)
                finish()
            }
        }
        DoneContent(notice, done.title) { finish() }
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

    private fun snooze(key: String, until: ZonedDateTime) {
        if (!Alarms.snooze(this, key, until.toInstant().toEpochMilli())) {
            failed("Could not snooze: the reminder is no longer showing.")
        }
        finish()
    }

    private fun failed(text: String) {
        Toast.makeText(applicationContext, text, Toast.LENGTH_LONG).show()
    }

    private fun pickTime(key: String) {
        val now = ZonedDateTime.now()
        val dialog = TimePickerDialog(
            this,
            { _, hour, minute ->
                val until = ReminderChoices.snoozeUntil(
                    LocalTime.of(hour, minute),
                    ZonedDateTime.now(),
                )
                snooze(key, until)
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

    private companion object {
        /** How long the sheet says "Syncing" before it says the
         * change is still waiting. */
        const val SYNC_WAIT_MS = 5_000L

        /** How long the outcome stays up before the sheet closes. */
        const val READ_MS = 4_000L
    }
}

@Composable
internal fun DoneContent(notice: RescheduleNotice, title: String, close: () -> Unit) {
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
        TextButton(
            onClick = close,
            modifier = Modifier
                .padding(start = 16.dp, end = 16.dp, top = 8.dp)
                .align(Alignment.End),
        ) { Text("OK") }
    }
}
