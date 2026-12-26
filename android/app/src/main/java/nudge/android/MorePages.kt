package nudge.android

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp

/**
 * The pages of the menu that show items: Search, Waiting for,
 * Someday/maybe and the weekly review. They read the phone's copy,
 * so they work with no signal.
 */
@Composable
internal fun MorePage(
    page: Page,
    state: MainState,
    onTick: (ItemView) -> Unit,
    onMenu: (ItemView) -> Unit,
    onInbox: () -> Unit,
    onProject: (String) -> Unit,
    modifier: Modifier,
) {
    val copy = state.copy
    Box(modifier) {
        if (copy == null) {
            Empty("Nothing synced yet. Sync now is in the menu.")
            return@Box
        }

        val hidden = state.completing + state.finishing
        val today by rememberToday(zoneOf(copy.timeZone))
        val projects = copy.projects.associate { it.id to it.name }
        val row: @Composable (ItemView) -> Unit = { item ->
            ItemRow(item, projects[item.projectId], today, onTick, onMenu)
        }
        when (page) {
            Page.Waiting -> Grouped(
                listOf(Lists.Group("", Lists.onList(copy, "waitingFor", hidden))),
                "You are waiting for nothing.",
            ) { _, item -> row(item) }

            Page.Someday -> Grouped(
                listOf(Lists.Group("", Lists.onList(copy, "someday", hidden))),
                "Nothing for someday.",
            ) { _, item -> row(item) }

            Page.Review -> ReviewPage(
                Lists.review(copy, today, hidden),
                onInbox,
                onProject,
                row,
            )

            else -> SearchPage(copy, hidden, onProject) { item ->
                // Which list it is on, as the web app's search says.
                val place = listOfNotNull(
                    Lists.nameOf(item.list),
                    projects[item.projectId],
                ).joinToString(" · ")
                ItemRow(item, place, today, onTick, onMenu)
            }
        }
    }
}

/** A checklist to go through, as the web app's; nothing on it but
 * its rows changes anything. */
@Composable
private fun ReviewPage(
    review: Lists.Review,
    onInbox: () -> Unit,
    onProject: (String) -> Unit,
    row: @Composable (ItemView) -> Unit,
) {
    LazyColumn(
        Modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = 24.dp),
    ) {
        heading(Lists.Group("Empty the Inbox", emptyList(), "inbox"))
        if (review.inbox == 0) {
            nothing("inbox", "The Inbox is empty.")
        } else {
            item(key = "inbox") {
                val many = if (review.inbox == 1) "item" else "items"
                TextButton(
                    onClick = onInbox,
                    modifier = Modifier.padding(start = 4.dp),
                ) { Text("${review.inbox} $many in the Inbox") }
            }
        }
        heading(Lists.Group("Projects without a next action", emptyList(), "stuck"))
        if (review.stuck.isEmpty()) {
            nothing("stuck", "Every project has one.")
        }
        items(review.stuck, key = { "project/" + it.project.id }) { line ->
            ProjectRow(line, 0) { onProject(line.project.id) }
            HorizontalDivider()
        }
        for (group in review.groups) {
            heading(group)
            if (group.items.isEmpty()) {
                nothing(group.key, "Nothing here.")
            }
            items(group.items, key = { group.key + "/" + it.id }) { item ->
                row(item)
                HorizontalDivider()
            }
        }
    }
}

/** Finds as it is typed; what was typed stays when an item is
 * opened and closed. */
@Composable
private fun SearchPage(
    copy: LocalCopy,
    hidden: Set<String>,
    onProject: (String) -> Unit,
    row: @Composable (ItemView) -> Unit,
) {
    var query by rememberSaveable { mutableStateOf("") }
    val box = remember { FocusRequester() }
    val focus = LocalFocusManager.current
    LaunchedEffect(Unit) {
        if (query.isEmpty()) {
            box.requestFocus()
        }
    }
    val found = remember(copy, query, hidden) { Lists.search(copy, query, hidden) }
    Column {
        OutlinedTextField(
            value = query,
            onValueChange = { query = it },
            label = { Text("Search items and projects") },
            singleLine = true,
            trailingIcon = {
                if (query.isNotEmpty()) {
                    IconButton(onClick = {
                        query = ""
                        box.requestFocus()
                    }) {
                        Icon(Icons.Filled.Close, contentDescription = "Clear the search")
                    }
                }
            },
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
            keyboardActions = KeyboardActions(onSearch = { focus.clearFocus() }),
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 8.dp)
                .focusRequester(box),
        )
        if (query.isBlank()) {
            return@Column
        }

        LazyColumn(
            Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = 24.dp),
        ) {
            if (found.projects.isNotEmpty()) {
                heading(Lists.Group("Projects", emptyList(), "projects"))
                items(found.projects, key = { "project/" + it.project.id }) { line ->
                    ProjectRow(line, 0) { onProject(line.project.id) }
                    HorizontalDivider()
                }
            }
            if (found.items.isEmpty()) {
                nothing("items", "No items match “${query.trim()}”.")
            } else {
                heading(Lists.Group("Items", emptyList(), "items"))
                items(found.items, key = { "item/" + it.id }) { item ->
                    row(item)
                    HorizontalDivider()
                }
            }
            if (found.capped) {
                nothing(
                    "capped",
                    "Showing the first ${Lists.MAX_FOUND} items. " +
                        "Type more to narrow them down.",
                )
            }
        }
    }
}

/** A plain line where a group has no rows, or after them. */
private fun LazyListScope.nothing(key: String, text: String) {
    item(key = "nothing/$key") {
        Text(
            text,
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp),
        )
    }
}
