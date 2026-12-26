package nudge.android

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SuggestionChip
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.OffsetMapping
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.text.input.TransformedText
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import java.time.LocalDate
import java.time.ZoneId
import java.util.UUID
import kotlinx.coroutines.flow.first

/** The new item a quick-add line makes. */
object QuickAdd {
    /**
     * [captured], with [chosen] (the sheet's day chips) as its due
     * date when the line has no date words. A line that names a
     * project goes into it as a next action, as on the web; one that
     * names none goes into [into], the project the sheet was opened
     * from, the same way.
     */
    fun newItem(
        captured: Captured,
        chosen: LocalDate?,
        into: CaptureName? = null,
    ): NewItem {
        val project = captured.project ?: into
        val due = captured.due ?: chosen.takeIf { !captured.hasDate }
        return NewItem(
            id = UUID.randomUUID().toString(),
            title = captured.title.trim(),
            list = if (project != null) "nextAction" else "inbox",
            due = due?.let { DueView(it.toString()) },
            priority = captured.priority?.takeIf { it != "none" },
            projectId = project?.id,
            contextIds = captured.contexts.map { it.id }.ifEmpty { null },
            deadline = captured.deadline?.toString(),
            repeat = captured.repeatRule?.let { rule ->
                NewRepeat(rule = rule, mode = "fixedSchedule", start = captured.repeatStart.toString())
            },
        )
    }

    /** What the line was read as, in a few words, or null. */
    fun summary(captured: Captured, today: LocalDate): String? {
        val parts = buildList {
            captured.due?.let { add(Words.due(DueView(it.toString()), today)) }
            captured.repeatRule?.let {
                add("${captured.dateText?.trim()} from ${Words.day(captured.repeatStart!!)}")
            }
            captured.project?.let { add(it.name) }
            captured.contexts.forEach { add("@" + it.name) }
            captured.priority?.let {
                add(if (it == "none") "No priority" else it.replaceFirstChar(Char::uppercase) + " priority")
            }
            captured.deadline?.let { add("deadline " + Words.day(it)) }
        }
        return parts.takeIf { it.isNotEmpty() }?.joinToString(" · ")
    }

    /** What the sheet says once [item], made from [captured], is
     * saved: where it went and when it is due. */
    fun added(item: NewItem, captured: Captured, into: CaptureName?, today: LocalDate): String {
        val place = (captured.project ?: into)?.name ?: "Inbox"
        val due = item.due ?: captured.repeatStart
            ?.takeIf { captured.repeatRule != null }
            ?.let { DueView(it.toString()) }
        return "Added to $place: ${item.title}" +
            due?.let { ", due ${Words.movedTo(it, today)}" }.orEmpty()
    }

    /** The line with [typed]'s name put in place of what was typed
     * after the mark, and a space after it. */
    fun choose(value: TextFieldValue, typed: CaptureText.TypedName, name: CaptureName): TextFieldValue {
        val text = value.text
        val after = text.substring(typed.end)
        val space = if (after.startsWith(" ") || after.startsWith("\t")) "" else " "
        val put = typed.mark + name.name + space
        // After the space put here, or over the one already there.
        val caret = typed.start + put.length + (if (space.isEmpty()) 1 else 0)
        return TextFieldValue(text.substring(0, typed.start) + put + after, TextRange(caret))
    }
}

/** Colours the words read: tokens on a tint, date words bold. */
private class Marks(
    private val marks: List<CaptureMark>,
    private val token: SpanStyle,
    private val date: SpanStyle,
) : VisualTransformation {
    override fun filter(text: AnnotatedString): TransformedText {
        val builder = AnnotatedString.Builder(text)
        for (mark in marks) {
            if (mark.end <= text.length) {
                builder.addStyle(
                    if (mark.kind == CaptureMark.Kind.DATE) date else token,
                    mark.start,
                    mark.end,
                )
            }
        }
        return TransformedText(builder.toAnnotatedString(), OffsetMapping.Identity)
    }

    override fun equals(other: Any?) = other is Marks && other.marks == marks

    override fun hashCode() = marks.hashCode()
}

/**
 * Quick add, in a sheet the + button opens. The line is read as the
 * web's capture box reads it, as in Todoist: #project, @context, p1
 * to p4 and {deadline} anywhere, and date words ("tomorrow", "every
 * friday") at the start or the end. Names are offered while # or @
 * is typed. With no date words, the day chips give the date. Works
 * with no signal; the item is sent when there is one. The sheet
 * stays open for the next one. A line that names no project goes
 * into [into], or the Inbox if that is null; the field's label always
 * says which. The day chips go back to [startDay] when [opening]
 * changes, as it does at each tap of a shortcut on the app icon.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun QuickAddSheet(
    zone: ZoneId,
    projects: List<CaptureName>,
    contexts: List<CaptureName>,
    into: CaptureName?,
    startDay: Int,
    opening: Int,
    onAdd: (Captured, LocalDate?) -> NewItem?,
    onClose: () -> Unit,
) {
    var field by rememberSaveable(stateSaver = TextFieldValue.Saver) {
        mutableStateOf(TextFieldValue(""))
    }
    var dismissed by rememberSaveable { mutableStateOf<String?>(null) }
    var dayChoice by rememberSaveable(startDay, opening) { mutableIntStateOf(startDay) }
    // What came of the last Add, until the next line is typed.
    var said by rememberSaveable { mutableStateOf<String?>(null) }
    var failed by rememberSaveable { mutableStateOf(false) }
    val focus = remember { FocusRequester() }
    // The lists' today, in the owner's zone.
    val today = LocalDate.now(zone)
    val captured = remember(field.text, dismissed, projects, contexts, today) {
        CaptureText.read(field.text, today, projects, contexts, dismissed)
    }
    val typed = if (field.selection.collapsed) {
        CaptureText.typedName(field.text, field.selection.start, projects, contexts)
    } else {
        null
    }
    val colors = MaterialTheme.colorScheme
    val marks = Marks(
        captured.marks,
        SpanStyle(color = colors.primary, background = colors.primaryContainer.copy(alpha = 0.6f)),
        SpanStyle(color = colors.primary, fontWeight = FontWeight.Bold, background = Color.Transparent),
    )
    val add = {
        // Read again against today as it is now, in case the sheet
        // stayed open past midnight.
        val now = LocalDate.now(zone)
        val sent = CaptureText.read(field.text, now, projects, contexts, dismissed)
        val chosen = when (dayChoice) {
            1 -> now
            2 -> now.plusDays(1)
            else -> null
        }
        if (sent.title.isNotBlank()) {
            val item = onAdd(sent, chosen)
            failed = item == null
            if (item == null) {
                said = "Could not save it. Try again."
            } else {
                said = QuickAdd.added(item, sent, into, now)
                field = TextFieldValue("")
                dismissed = null
            }
        }
    }
    ModalBottomSheet(onDismissRequest = onClose) {
        // Here, for the sheet's own window: opened from the app icon
        // it has no focus yet, and the keyboard shows only once it has.
        val window = LocalWindowInfo.current
        val keyboard = LocalSoftwareKeyboardController.current
        LaunchedEffect(Unit) {
            focus.requestFocus()
            snapshotFlow { window.isWindowFocused }.first { it }
            keyboard?.show()
        }
        Column(
            Modifier
                .fillMaxWidth()
                .padding(start = 16.dp, end = 16.dp, bottom = 16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedTextField(
                value = field,
                onValueChange = {
                    if (it.text != field.text) {
                        said = null
                    }
                    field = it
                    // Over once its words are no longer where they were.
                    if (!CaptureText.stillDismissed(it.text, dismissed, projects, contexts)) {
                        dismissed = null
                    }
                },
                label = { Text("Add to ${into?.name ?: "Inbox"}") },
                singleLine = true,
                visualTransformation = marks,
                keyboardOptions = KeyboardOptions(
                    capitalization = KeyboardCapitalization.Sentences,
                    imeAction = ImeAction.Done,
                ),
                keyboardActions = KeyboardActions(onDone = { add() }),
                modifier = Modifier.fillMaxWidth().focusRequester(focus),
            )
            said?.let {
                Text(
                    it,
                    style = MaterialTheme.typography.bodyMedium,
                    color = if (failed) colors.error else colors.primary,
                    modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite },
                )
            }
            if (typed != null) {
                Row(
                    Modifier.horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    typed.fits.forEach { name ->
                        SuggestionChip(
                            onClick = { field = QuickAdd.choose(field, typed, name) },
                            label = { Text(typed.mark + name.name) },
                        )
                    }
                }
            }
            QuickAdd.summary(captured, today)?.let { summary ->
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        summary,
                        style = MaterialTheme.typography.bodyMedium,
                        color = colors.primary,
                        modifier = Modifier.weight(1f),
                    )
                    if (captured.hasDate) {
                        TextButton(onClick = { dismissed = captured.dismissal }) {
                            Text("Date as text")
                        }
                    }
                }
            }
            Row(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (!captured.hasDate) {
                    DAYS.forEachIndexed { index, label ->
                        FilterChip(
                            selected = dayChoice == index,
                            onClick = { dayChoice = index },
                            label = { Text(label) },
                        )
                    }
                }
                Spacer(Modifier.weight(1f))
                Button(onClick = add, enabled = captured.title.isNotBlank()) {
                    Text("Add")
                }
            }
        }
    }
}

private val DAYS = listOf("No date", "Today", "Tomorrow")
