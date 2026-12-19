package nudge.android

import android.app.DatePickerDialog
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import java.io.IOException
import java.time.LocalDate

/**
 * The item editor: title, notes, list, project, contexts and due
 * date, or delete. Saving queues the changes and shows them at once,
 * signal or not. The repeat rule and reminders are edited on the web.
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
        val item = copy?.items?.find { it.id == itemId }
        if (copy == null || item == null) {
            finish()
            return
        }

        setContent {
            val colors = if (isSystemInDarkTheme()) {
                darkColorScheme()
            } else {
                lightColorScheme()
            }
            MaterialTheme(colorScheme = colors) {
                Surface(Modifier.fillMaxSize()) {
                    Editor(item, copy)
                }
            }
        }
    }

    @Composable
    private fun Editor(item: ItemView, copy: LocalCopy) {
        var draft by remember { mutableStateOf(ItemDraft.of(item)) }
        var confirmDelete by remember { mutableStateOf(false) }
        Column(
            Modifier
                .fillMaxSize()
                .safeDrawingPadding()
                .verticalScroll(rememberScrollState())
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text("Edit", style = MaterialTheme.typography.titleLarge)
            OutlinedTextField(
                value = draft.title,
                onValueChange = { draft = draft.copy(title = it) },
                label = { Text("Title") },
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = draft.notes,
                onValueChange = { draft = draft.copy(notes = it) },
                label = { Text("Notes") },
                minLines = 3,
                modifier = Modifier.fillMaxWidth(),
            )
            Text("List", style = MaterialTheme.typography.labelLarge)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                for ((value, label) in LISTS) {
                    FilterChip(
                        selected = draft.list == value,
                        onClick = { draft = draft.copy(list = value) },
                        label = { Text(label) },
                    )
                }
            }
            ProjectPicker(copy, draft.projectId) { draft = draft.copy(projectId = it) }
            if (copy.contexts.isNotEmpty()) {
                Text("Contexts", style = MaterialTheme.typography.labelLarge)
                for (context in copy.contexts.sortedBy { it.name.lowercase() }) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(
                            checked = context.id in draft.contextIds,
                            onCheckedChange = { on ->
                                draft = draft.copy(
                                    contextIds = if (on) {
                                        draft.contextIds + context.id
                                    } else {
                                        draft.contextIds - context.id
                                    },
                                )
                            },
                        )
                        Text(context.name)
                    }
                }
            }
            Text("Due", style = MaterialTheme.typography.labelLarge)
            Row(verticalAlignment = Alignment.CenterVertically) {
                val due = draft.due
                Text(
                    due?.let { ReminderChoices.dayLabel(it) } ?: "No date",
                    Modifier.weight(1f),
                )
                TextButton(onClick = {
                    pickDate(due ?: LocalDate.now()) { draft = draft.copy(due = it) }
                }) { Text("Pick") }
                if (item.repeat == null && due != null) {
                    TextButton(onClick = { draft = draft.copy(due = null) }) {
                        Text("Clear")
                    }
                }
            }
            if (item.repeat != null) {
                Text(
                    "Repeats. The rule and reminders are changed on the web.",
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                TextButton(onClick = { confirmDelete = true }) { Text("Delete") }
                Spacer(Modifier.weight(1f))
                TextButton(onClick = { finish() }) { Text("Cancel") }
                TextButton(
                    onClick = { save(item.id, draft) },
                    enabled = draft.title.isNotBlank(),
                ) { Text("Save") }
            }
        }

        if (confirmDelete) {
            AlertDialog(
                onDismissRequest = { confirmDelete = false },
                title = { Text("Delete this item?") },
                text = { Text(item.title) },
                confirmButton = {
                    TextButton(onClick = { delete(item.id) }) { Text("Delete") }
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
            TextButton(onClick = { open = true }) {
                Text(projectId?.let { names[it] } ?: "No project")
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

    private fun save(itemId: String, draft: ItemDraft) {
        done(Alarms.editItem(this, itemId, draft), "Could not save the changes.")
    }

    private fun delete(itemId: String) {
        done(Alarms.deleteItem(this, itemId), "Could not delete it.")
    }

    private fun done(ok: Boolean, failure: String) {
        if (!ok) {
            Toast.makeText(applicationContext, failure, Toast.LENGTH_LONG).show()
        }
        finish()
    }

    private fun pickDate(start: LocalDate, then: (LocalDate) -> Unit) {
        DatePickerDialog(
            this,
            { _, year, month, day -> then(LocalDate.of(year, month + 1, day)) },
            start.year,
            start.monthValue - 1,
            start.dayOfMonth,
        ).show()
    }

    private companion object {
        val LISTS = listOf(
            "inbox" to "Inbox",
            "nextAction" to "Next",
            "waitingFor" to "Waiting",
            "someday" to "Someday",
        )
    }
}
