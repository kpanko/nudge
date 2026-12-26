package nudge.android

import android.app.DatePickerDialog
import android.app.TimePickerDialog
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.listSaver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.unit.dp
import java.io.IOException
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.util.Calendar
import kotlinx.serialization.builtins.ListSerializer

/**
 * The item editor: title, notes, list, priority, project, contexts,
 * due date and time, deadline, repeat rule and reminders, or delete. Saving queues the changes and
 * shows them at once, signal or not.
 */
class EditActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val itemId = intent.getStringExtra(Alarms.EXTRA_ITEM)
        val copy = try {
            Alarms.overlaid(this)?.copy
        } catch (e: IOException) {
            null
        }
        // After a rotation, the item as the editor first opened it:
        // the draft's edits are measured from it.
        val item = savedInstanceState?.getString(OPENED)
            ?.let { runCatching { NudgeJson.decodeFromString(ItemView.serializer(), it) }.getOrNull() }
            ?: copy?.items?.find { it.id == itemId }
        if (copy == null || item == null) {
            Feedback.say(this, "That item is no longer in Nudge.")
            finish()
            return
        }

        opened = item

        setContent {
            NudgeTheme {
                Surface(Modifier.fillMaxSize()) {
                    Editor(item, copy)
                }
            }
        }
    }

    private var opened: ItemView? = null

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        opened?.let {
            outState.putString(OPENED, NudgeJson.encodeToString(ItemView.serializer(), it))
        }
    }

    @OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
    @Composable
    private fun Editor(item: ItemView, copy: LocalCopy) {
        var draft by rememberSaveable(stateSaver = DRAFT_SAVER) {
            mutableStateOf(ItemDraft.of(item))
        }
        var confirmDelete by remember { mutableStateOf(false) }
        var confirmLeave by rememberSaveable { mutableStateOf(false) }
        val edited = draft.differsFrom(ItemDraft.of(item))
        val leave = { if (edited) confirmLeave = true else finish() }
        BackHandler(enabled = edited) { confirmLeave = true }
        Scaffold(
            topBar = {
                TopAppBar(
                    title = { Text("Edit") },
                    navigationIcon = {
                        IconButton(onClick = { leave() }) {
                            Icon(Icons.Filled.Close, contentDescription = "Cancel")
                        }
                    },
                    actions = {
                        // Save stays in sight however long the form.
                        TextButton(
                            onClick = { save(item, draft) },
                            enabled = draft.title.isNotBlank(),
                        ) { Text("Save") }
                    },
                )
            },
        ) { padding ->
            Column(
                Modifier
                    .fillMaxSize()
                    .padding(padding)
                    .imePadding()
                    .verticalScroll(rememberScrollState())
                    .padding(16.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                OutlinedTextField(
                    value = draft.title,
                    onValueChange = { draft = draft.copy(title = it) },
                    label = { Text("Title") },
                    keyboardOptions = KeyboardOptions(
                        capitalization = KeyboardCapitalization.Sentences,
                    ),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { draft = draft.copy(notes = it) },
                    label = { Text("Notes") },
                    minLines = 3,
                    keyboardOptions = KeyboardOptions(
                        capitalization = KeyboardCapitalization.Sentences,
                    ),
                    modifier = Modifier.fillMaxWidth(),
                )
                Text("List", style = MaterialTheme.typography.labelLarge)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    for ((value, label) in LISTS) {
                        FilterChip(
                            selected = draft.list == value,
                            onClick = { draft = draft.copy(list = value) },
                            label = { Text(label) },
                        )
                    }
                }
                PrioritySection(draft.priority) {
                    draft = draft.copy(priority = it)
                }
                ProjectPicker(copy, draft.projectId) {
                    draft = draft.copy(projectId = it)
                }
                if (copy.contexts.isNotEmpty()) {
                    Text("Contexts", style = MaterialTheme.typography.labelLarge)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        val sorted = copy.contexts.sortedBy { it.name.lowercase() }
                        for (context in sorted) {
                            val on = context.id in draft.contextIds
                            FilterChip(
                                selected = on,
                                onClick = {
                                    draft = draft.copy(
                                        contextIds = if (on) {
                                            draft.contextIds - context.id
                                        } else {
                                            draft.contextIds + context.id
                                        },
                                    )
                                },
                                label = { Text(context.name) },
                            )
                        }
                    }
                }
                Text("Due", style = MaterialTheme.typography.labelLarge)
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    val due = draft.due
                    OutlinedButton(onClick = {
                        pickDate(due ?: LocalDate.now()) {
                            draft = draft.copy(due = it)
                        }
                    }) {
                        Text(due?.let { ReminderChoices.dayLabel(it) } ?: "No date")
                    }
                    if (draft.repeat == null && due != null) {
                        TextButton(onClick = {
                            draft = draft.copy(due = null, time = null)
                        }) {
                            Text("Clear")
                        }
                    }
                }
                if (draft.due != null) {
                    TimeRow(
                        time = draft.time,
                        onPick = {
                            pickTime(draft.time ?: LocalTime.of(9, 0)) {
                                draft = draft.copy(time = it)
                            }
                        },
                        onClear = { draft = draft.copy(time = null) },
                    )
                }
                val zone = zoneOf(copy.timeZone)
                val today = LocalDate.now(zone)
                DeadlineSection(
                    deadline = draft.deadline,
                    today = today,
                    onPick = {
                        pickDate(draft.deadline ?: today) {
                            draft = draft.copy(deadline = it)
                        }
                    },
                    onClear = { draft = draft.copy(deadline = null) },
                )
                // Where Save takes it: a new rule moves the due date
                // to the first day it allows.
                val first = draft.repeat
                    ?.takeIf { it != ItemDraft.of(item).repeat }
                    ?.let { rule -> draft.due?.let { Repeats.firstDay(rule, it) } }
                RepeatSection(
                    repeat = draft.repeat,
                    due = draft.due,
                    today = today,
                    first = first?.takeIf { it != draft.due },
                ) {
                    // A repeating item must have a due date.
                    draft = draft.copy(
                        repeat = it,
                        due = draft.due ?: if (it != null) today else null,
                    )
                }
                ReminderSection(
                    item = item.copy(
                        due = (first ?: draft.due)?.let { DueView(it.toString(), draft.time?.toString()) },
                        reminders = draft.reminders,
                    ),
                    zone = zone,
                ) { draft = draft.copy(reminders = it) }
                Spacer(Modifier.height(8.dp))
                TextButton(
                    onClick = { confirmDelete = true },
                    colors = ButtonDefaults.textButtonColors(
                        contentColor = MaterialTheme.colorScheme.error,
                    ),
                ) { Text("Delete") }
            }
        }

        if (confirmLeave) {
            AlertDialog(
                onDismissRequest = { confirmLeave = false },
                title = { Text("Discard your changes?") },
                text = { Text("What you changed here has not been saved.") },
                confirmButton = {
                    TextButton(onClick = { finish() }) { Text("Discard") }
                },
                dismissButton = {
                    TextButton(onClick = { confirmLeave = false }) { Text("Keep editing") }
                },
            )
        }

        if (confirmDelete) {
            AlertDialog(
                onDismissRequest = { confirmDelete = false },
                title = { Text("Delete this item?") },
                text = { Text(item.title) },
                confirmButton = {
                    TextButton(onClick = { delete(item) }) { Text("Delete") }
                },
                dismissButton = {
                    TextButton(onClick = { confirmDelete = false }) { Text("Cancel") }
                },
            )
        }
    }

    @Composable
    private fun ProjectPicker(
        copy: LocalCopy,
        projectId: String?,
        onPick: (String?) -> Unit,
    ) {
        var open by remember { mutableStateOf(false) }
        val names = copy.projects.associate { it.id to it.name }
        Text("Project", style = MaterialTheme.typography.labelLarge)
        Box {
            OutlinedButton(onClick = { open = true }) {
                Text(projectId?.let { names[it] } ?: "No project")
                Icon(Icons.Filled.ArrowDropDown, contentDescription = null)
            }
            DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                DropdownMenuItem(
                    text = { Text("No project") },
                    onClick = {
                        onPick(null)
                        open = false
                    },
                )
                for (project in copy.projects.sortedBy { it.name.lowercase() }) {
                    DropdownMenuItem(
                        text = { Text(project.name) },
                        onClick = {
                            onPick(project.id)
                            open = false
                        },
                    )
                }
            }
        }
    }

    private fun save(item: ItemView, draft: ItemDraft) {
        val changed = Edits.of(item, draft).isNotEmpty()
        if (!Alarms.editItem(this, item, draft)) {
            // Stays open, the draft kept.
            Feedback.say(
                this,
                "Could not save the changes. If it changed meanwhile, " +
                    "open it again.",
            )
            return
        }

        val copy = try {
            Alarms.overlaid(this)?.copy
        } catch (e: IOException) {
            null
        }
        val now = copy?.items?.find { it.id == item.id }
        val today = LocalDate.now(copy?.let { zoneOf(it.timeZone) } ?: ZoneId.systemDefault())
        val said = Feedback.saved(
            changed,
            item.due,
            if (now == null) item.due else now.due,
            today,
        )
        if (changed) {
            Feedback.offerUndo(this, said, item.id)
        } else {
            Feedback.say(this, said)
        }
        finish()
    }

    private fun delete(item: ItemView) {
        if (!Alarms.deleteItem(this, item.id)) {
            Feedback.say(this, "Could not delete it. Try again.")
            return
        }

        Feedback.offerUndo(this, "Deleted: ${item.title}", item.id)
        finish()
    }

    private fun pickDate(start: LocalDate, then: (LocalDate) -> Unit) {
        val dialog = DatePickerDialog(
            this,
            { _, year, month, day -> then(LocalDate.of(year, month + 1, day)) },
            start.year,
            start.monthValue - 1,
            start.dayOfMonth,
        )
        dialog.datePicker.firstDayOfWeek = Calendar.SUNDAY
        dialog.show()
    }

    private fun pickTime(start: LocalTime, then: (LocalTime) -> Unit) {
        TimePickerDialog(
            this,
            { _, hour, minute -> then(LocalTime.of(hour, minute)) },
            start.hour,
            start.minute,
            true,
        ).show()
    }

    private companion object {
        const val OPENED = "opened"

        val REMINDERS = ListSerializer(ReminderView.serializer())

        /** The draft as strings, kept across a rotation. */
        val DRAFT_SAVER = listSaver<ItemDraft, String?>(
            save = {
                listOf(
                    it.title,
                    it.notes,
                    it.list,
                    it.projectId,
                    it.due?.toString(),
                    it.repeat?.let { repeat ->
                        NudgeJson.encodeToString(RepeatDraft.serializer(), repeat)
                    },
                    NudgeJson.encodeToString(REMINDERS, it.reminders),
                    it.deadline?.toString(),
                    it.time?.toString(),
                    it.priority,
                ) + it.contextIds
            },
            restore = {
                ItemDraft(
                    title = it[0].orEmpty(),
                    notes = it[1].orEmpty(),
                    list = it[2].orEmpty(),
                    projectId = it[3],
                    contextIds = it.drop(10).filterNotNull(),
                    due = it[4]?.let { day -> LocalDate.parse(day) },
                    repeat = it[5]?.let { json ->
                        NudgeJson.decodeFromString(RepeatDraft.serializer(), json)
                    },
                    reminders = NudgeJson.decodeFromString(REMINDERS, it[6].orEmpty()),
                    deadline = it[7]?.let { day -> LocalDate.parse(day) },
                    time = it[8]?.let { time -> LocalTime.parse(time) },
                    priority = it[9].orEmpty(),
                )
            },
        )

        val LISTS = listOf(
            "inbox" to "Inbox",
            "nextAction" to "Next",
            "waitingFor" to "Waiting",
            "someday" to "Someday",
        )
    }
}
