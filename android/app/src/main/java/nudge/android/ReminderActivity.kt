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
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime
import java.util.Calendar

/**
 * The Snooze and Reschedule sheets that a reminder's buttons open,
 * and the sheet of an item tapped in the lists (Complete, or a new
 * date).
 * Snooze moves only this alarm; Reschedule moves the item, keeping
 * a repeating item's rule. Either way the sheet closes after one
 * choice, and closes at once if the reminder is no longer showing.
 */
class ReminderActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        intent.getStringExtra(Alarms.EXTRA_ITEM)?.let {
            openItem(it)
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
                if (sheet == Alarms.SHEET_RESCHEDULE) {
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
                Option("Next time it repeats") {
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
        val due = item?.due?.date?.let { runCatching { LocalDate.parse(it) }.getOrNull() }
        Sheet("Reschedule", title) {
            if (item?.repeat != null) {
                Option("Next time it repeats") {
                    reschedule(key, RescheduleTo.NextOccurrence)
                }
            }
            for (choice in ReminderChoices.reschedules(due, today)) {
                Option(choice.label) {
                    reschedule(key, RescheduleTo.Day(choice.value))
                }
            }
            Option("Pick a date…") {
                pickDate(due ?: today, today) {
                    reschedule(key, RescheduleTo.Day(it))
                }
            }
        }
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

    private fun reschedule(key: String, to: RescheduleTo) {
        if (!Alarms.reschedule(this, key, to)) {
            failed("Could not reschedule. The reminder is still there to try again.")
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
}
