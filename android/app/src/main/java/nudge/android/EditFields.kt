package nudge.android

import android.app.TimePickerDialog
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.util.UUID

/*
 * The editor's Priority, due time, Deadline, Repeat and Reminders
 * sections. They only
 * change the draft; Save queues it.
 */

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun PrioritySection(priority: String, onPick: (String) -> Unit) {
    Text("Priority", style = MaterialTheme.typography.labelLarge)
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        for ((value, label) in PRIORITIES) {
            FilterChip(
                selected = priority == value,
                onClick = { onPick(value) },
                label = { Text(label) },
                leadingIcon = priorityColor(value)?.let { color ->
                    {
                        // As the check circle of its rows is drawn.
                        Box(
                            Modifier
                                .size(14.dp)
                                .border(2.dp, color, CircleShape),
                        )
                    }
                },
            )
        }
    }
}

/** The time of day it is due, under the due date's button. */
@Composable
internal fun TimeRow(
    time: LocalTime?,
    onPick: () -> Unit,
    onClear: () -> Unit,
) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        OutlinedButton(onClick = onPick) {
            Text(time?.let { "At $it" } ?: "Add a time")
        }
        if (time != null) {
            TextButton(onClick = onClear) {
                Text("No time")
            }
        }
    }
}

/** The day it must be done by, apart from the due date. */
@Composable
internal fun DeadlineSection(
    deadline: LocalDate?,
    today: LocalDate,
    onPick: () -> Unit,
    onClear: () -> Unit,
) {
    Text("Deadline", style = MaterialTheme.typography.labelLarge)
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        OutlinedButton(onClick = onPick) {
            Text(deadline?.let { Words.deadlineDay(it, today) } ?: "No deadline")
        }
        if (deadline != null) {
            TextButton(onClick = onClear) {
                Text("Clear")
            }
        }
    }
}

/** How often the item repeats, and from what it counts. [due] is the
 * draft's due date, which the rule starts from; [first] the day a
 * changed rule takes it to, if another. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun RepeatSection(
    repeat: RepeatDraft?,
    due: LocalDate?,
    today: LocalDate,
    first: LocalDate?,
    onChange: (RepeatDraft?) -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    var custom by remember { mutableStateOf(false) }
    val day = due ?: today
    val pick = { rule: String ->
        onChange(RepeatDraft(rule, repeat?.mode ?: Repeats.FIXED))
    }
    Text("Repeat", style = MaterialTheme.typography.labelLarge)
    Box {
        OutlinedButton(onClick = { open = true }) {
            Text(
                repeat?.let { Repeats.words(it.rule) } ?: "Does not repeat",
                Modifier.weight(1f, fill = false),
            )
            Icon(Icons.Filled.ArrowDropDown, contentDescription = null)
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            DropdownMenuItem(
                text = { Text("Does not repeat") },
                onClick = {
                    onChange(null)
                    open = false
                },
            )
            for (rule in Repeats.presets(day)) {
                DropdownMenuItem(
                    text = { Text(Repeats.words(rule)) },
                    onClick = {
                        pick(rule)
                        open = false
                    },
                )
            }
            DropdownMenuItem(
                text = { Text("Custom…") },
                onClick = {
                    custom = true
                    open = false
                },
            )
        }
    }
    if (repeat != null) {
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            for ((mode, label) in MODES) {
                FilterChip(
                    selected = repeat.mode == mode,
                    onClick = { onChange(repeat.copy(mode = mode)) },
                    label = { Text(label) },
                )
            }
        }
        Hint(
            if (repeat.mode == Repeats.AFTER) {
                "The next one is counted from the day you complete it."
            } else {
                "The next one keeps to the schedule, whenever you complete it."
            },
        )
    }
    if (first != null) {
        Hint("Moves to ${Words.day(first)}, the first day this falls on.")
    }

    if (custom) {
        CustomRepeatDialog(
            start = repeat?.let { Repeats.customOf(it.rule) }
                ?: CustomRepeat(1, "WEEKLY"),
            day = day,
            onDismiss = { custom = false },
        ) {
            pick(Repeats.ruleOf(it))
            custom = false
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun CustomRepeatDialog(
    start: CustomRepeat,
    day: LocalDate,
    onDismiss: () -> Unit,
    onDone: (CustomRepeat) -> Unit,
) {
    var every by remember { mutableStateOf("${start.every}") }
    var unit by remember { mutableStateOf(start.unit) }
    var days by remember {
        mutableStateOf(start.days.ifEmpty { setOf(Repeats.codeOf(day)) })
    }
    val number = every.toIntOrNull()
        ?.takeIf { it > 0 && (unit != "YEARLY" || it <= Repeats.MAX_YEARS) }
    val ready = number != null && (unit != "WEEKLY" || days.isNotEmpty())
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Repeat every") },
        text = {
            Column(
                Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                NumberField("Number", every, max = 3) { every = it }
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    for ((value, one, many) in UNITS) {
                        FilterChip(
                            selected = unit == value,
                            onClick = { unit = value },
                            label = { Text(if (number == 1) one else many) },
                        )
                    }
                }
                if (unit == "WEEKLY") {
                    Text("On", style = MaterialTheme.typography.labelLarge)
                    // Sunday first, as the date pickers have it.
                    val shown = listOf(Repeats.DAYS.last()) + Repeats.DAYS.dropLast(1)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        for ((code, name) in shown) {
                            FilterChip(
                                selected = code in days,
                                onClick = {
                                    days = if (code in days) days - code else days + code
                                },
                                label = { Text(name.take(3)) },
                            )
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(
                onClick = {
                    number?.let {
                        onDone(
                            CustomRepeat(it, unit, if (unit == "WEEKLY") days else emptySet()),
                        )
                    }
                },
                enabled = ready,
            ) { Text("Done") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel") } },
    )
}

/** The item's reminders, each with when it next goes off, and what
 * can be added. [item] is the item as the draft has it. */
@Composable
internal fun ReminderSection(
    item: ItemView,
    zone: ZoneId,
    onChange: (List<ReminderView>) -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    var custom by remember { mutableStateOf(false) }
    val dueTime = item.due?.time?.let { LocalTime.parse(it) }
    val times = Overlay.reminderTimes(item, zone).associate { it.reminderId to it.fireAt }
    val add = { offset: Int ->
        if (item.reminders.none { it.offsetMinutes == offset }) {
            onChange(
                item.reminders +
                    ReminderView(UUID.randomUUID().toString(), offsetMinutes = offset),
            )
        }
    }
    Text("Reminders", style = MaterialTheme.typography.labelLarge)
    for (reminder in item.reminders) {
        val fires = times[reminder.id]?.let { Words.instant(Instant.parse(it), zone) }
        val offset = reminder.offsetMinutes
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(
                    if (offset != null) {
                        ReminderPresets.words(offset, dueTime)
                    } else {
                        "At a set time"
                    },
                )
                if (fires != null) {
                    Hint(fires)
                }
            }
            IconButton(onClick = { onChange(item.reminders - reminder) }) {
                Icon(Icons.Filled.Close, contentDescription = "Remove this reminder")
            }
        }
    }
    Box {
        OutlinedButton(onClick = { open = true }) {
            Text("Add a reminder")
            Icon(Icons.Filled.ArrowDropDown, contentDescription = null)
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            val had = item.reminders.map { it.offsetMinutes }
            for (offset in ReminderPresets.offsets(dueTime).filter { it !in had }) {
                DropdownMenuItem(
                    text = { Text(ReminderPresets.choice(offset, dueTime)) },
                    onClick = {
                        add(offset)
                        open = false
                    },
                )
            }
            if (ReminderPresets.onAWholeMinute(dueTime)) {
                DropdownMenuItem(
                    text = { Text("Custom…") },
                    onClick = {
                        custom = true
                        open = false
                    },
                )
            }
        }
    }
    if (item.due == null) {
        Hint("A reminder goes off once the item has a due date.")
    }

    if (custom) {
        CustomReminderDialog(onDismiss = { custom = false }) { daysBefore, clock ->
            add(ReminderPresets.at(daysBefore, clock, dueTime))
            custom = false
        }
    }
}

@Composable
internal fun CustomReminderDialog(
    onDismiss: () -> Unit,
    onDone: (Int, LocalTime) -> Unit,
) {
    val context = LocalContext.current
    var before by remember { mutableStateOf("0") }
    var clock by remember { mutableStateOf(LocalTime.of(9, 0)) }
    val days = before.toIntOrNull()?.takeIf { it <= ReminderPresets.MAX_DAYS_BEFORE }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Remind me") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Text("At")
                    OutlinedButton(onClick = {
                        TimePickerDialog(
                            context,
                            { _, hour, minute -> clock = LocalTime.of(hour, minute) },
                            clock.hour,
                            clock.minute,
                            true,
                        ).show()
                    }) { Text(clock.toString()) }
                }
                NumberField("Days before it is due", before, max = 3) { before = it }
                Hint("0 is the due day itself.")
            }
        },
        confirmButton = {
            TextButton(
                onClick = { days?.let { onDone(it, clock) } },
                enabled = days != null,
            ) { Text("Add") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel") } },
    )
}

@Composable
private fun NumberField(
    label: String,
    value: String,
    max: Int,
    onChange: (String) -> Unit,
) {
    OutlinedTextField(
        value = value,
        onValueChange = { text ->
            onChange(text.filter { it in '0'..'9' }.take(max))
        },
        label = { Text(label) },
        singleLine = true,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
        modifier = Modifier.width(200.dp),
    )
}

@Composable
private fun Hint(text: String) {
    Text(
        text,
        style = MaterialTheme.typography.bodySmall,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
    )
}

private val PRIORITIES = listOf(
    "none" to "None",
    "low" to "Low",
    "medium" to "Medium",
    "high" to "High",
)

private val MODES = listOf(
    Repeats.FIXED to "On a fixed schedule",
    Repeats.AFTER to "After completion",
)

private val UNITS = listOf(
    Triple("DAILY", "day", "days"),
    Triple("WEEKLY", "week", "weeks"),
    Triple("MONTHLY", "month", "months"),
    Triple("YEARLY", "year", "years"),
)
