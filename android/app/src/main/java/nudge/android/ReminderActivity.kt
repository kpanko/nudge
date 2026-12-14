package nudge.android

import android.app.DatePickerDialog
import android.app.TimePickerDialog
import android.os.Bundle
import android.text.format.DateFormat
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZonedDateTime

/**
 * The Snooze and Reschedule sheets that a reminder's buttons open.
 * Snooze moves only this alarm; Reschedule moves the item, keeping
 * a repeating item's rule. Either way the sheet closes after one
 * choice, and closes at once if the reminder is no longer showing.
 */
class ReminderActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val key = intent.getStringExtra(Alarms.EXTRA_KEY)
        val sheet = intent.getStringExtra(Alarms.EXTRA_SHEET)
        val showing = key?.let { Alarms.showing(this, it) }
        if (key == null || showing == null) {
            finish()
            return
        }

        val item = showing.second
        val title = item?.title ?: "Reminder"
        setContent {
            val colors = if (isSystemInDarkTheme()) {
                darkColorScheme()
            } else {
                lightColorScheme()
            }
            MaterialTheme(colorScheme = colors) {
                Dialog(onDismissRequest = { finish() }) {
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        tonalElevation = 6.dp,
                    ) {
                        if (sheet == Alarms.SHEET_RESCHEDULE) {
                            RescheduleSheet(key, title, item)
                        } else {
                            SnoozeSheet(key, title)
                        }
                    }
                }
            }
        }
    }

    @Composable
    private fun SnoozeSheet(key: String, title: String) {
        val now = ZonedDateTime.now()
        val short = now.plusNanos(Alarms.SNOOZE_SHORT_MS * 1_000_000)
        val long = now.plusNanos(Alarms.SNOOZE_LONG_MS * 1_000_000)
        Sheet("Snooze", title) {
            // Counted from the tap, not from when the sheet opened.
            Option("10 minutes (${ReminderChoices.timeLabel(short, now)})") {
                snooze(key, fromNow(Alarms.SNOOZE_SHORT_MS))
            }
            Option("1 hour (${ReminderChoices.timeLabel(long, now)})") {
                snooze(key, fromNow(Alarms.SNOOZE_LONG_MS))
            }
            Option("Until a time…") { pickTime(key) }
        }
    }

    @Composable
    private fun RescheduleSheet(key: String, title: String, item: ItemView?) {
        val today = LocalDate.now()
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
            Option("Pick a date…") { pickDate(key, due ?: today) }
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

    private fun pickDate(key: String, start: LocalDate) {
        val dialog = DatePickerDialog(
            this,
            { _, year, month, day ->
                val date = LocalDate.of(year, month + 1, day)
                reschedule(key, RescheduleTo.Day(date))
            },
            start.year,
            start.monthValue - 1,
            start.dayOfMonth,
        )
        dialog.datePicker.minDate = System.currentTimeMillis() - 1000
        dialog.setOnCancelListener { finish() }
        dialog.show()
    }
}
