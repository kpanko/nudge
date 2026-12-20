package nudge.android

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.text.format.DateUtils
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material3.Badge
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.SnackbarResult
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import java.time.Duration
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.ZonedDateTime
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    private val model: MainModel by viewModels()

    private val askNotifications = registerForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { model.reload() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU
            && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)
            != PackageManager.PERMISSION_GRANTED
        ) {
            askNotifications.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
        if (savedInstanceState == null) {
            signedIn(intent)
        }
        setContent {
            NudgeTheme {
                val state by model.state.collectAsStateWithLifecycle()
                MainScreen(
                    state,
                    MainActions(
                        sync = model::syncNow,
                        save = model::saveSettings,
                        update = ::openUpdate,
                        google = ::signInWithGoogle,
                        add = model::quickAdd,
                        tick = model::completeSoon,
                        untick = model::undoComplete,
                        completeNow = model::completeNow,
                        dismissRefused = model::dismissRefused,
                    ),
                )
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        signedIn(intent)
    }

    /** The server's sign-in page handing back its one-time code. */
    private fun signedIn(intent: Intent?) {
        val uri = intent?.data ?: return
        if (uri.scheme == PhoneSignIn.SCHEME && uri.host == PhoneSignIn.HOST) {
            val code = uri.getQueryParameter("code") ?: return
            val challenge = uri.getQueryParameter("challenge") ?: return
            model.finishGoogleSignIn(code, challenge)
        }
    }

    /** Opens the server's Google sign-in for this phone. */
    private fun signInWithGoogle(server: String) {
        val page = model.startGoogleSignIn(server) ?: return
        startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(page)))
    }

    /** The browser downloads the new build; tapping the download
     * installs it over this one. */
    private fun openUpdate() {
        startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(Updates.APK_URL)))
    }

    override fun onResume() {
        super.onResume()
        model.syncNow()
        model.checkForUpdate()
    }

    override fun onStop() {
        // The Undo bar goes with the screen; what it offered to undo
        // is completed now.
        model.completeAll()
        super.onStop()
    }
}

/** What the main screen's controls do. */
class MainActions(
    val sync: () -> Unit,
    val save: (String, String) -> Unit,
    val update: () -> Unit,
    val google: (String) -> Unit,
    val add: (String, LocalDate?) -> Boolean,
    /** Ticks an item: it leaves the lists, with an Undo offered. */
    val tick: (ItemView) -> Long?,
    val untick: (String, Long) -> Unit,
    val completeNow: (String, Long) -> Unit,
    val dismissRefused: (List<Refusal>) -> Unit,
)

/** The pages the top bar's menu opens over the lists. */
private enum class Page { Lists, Health, Settings }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MainScreen(state: MainState, actions: MainActions) {
    var page by rememberSaveable { mutableStateOf(Page.Lists) }
    var tab by rememberSaveable { mutableIntStateOf(0) }
    var adding by rememberSaveable { mutableStateOf(false) }
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val settingUp = !state.hasToken
    val shown = if (settingUp) Page.Settings else page

    // Back leaves Health or Settings for the lists, as a page of
    // its own would.
    BackHandler(enabled = shown != Page.Lists && !settingUp) {
        page = Page.Lists
    }

    // The item whose Undo shows, gone from the bar once its tick
    // settles some other way (leaving the screen, the deadline).
    var undoFor by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(state.finishing) {
        if (undoFor != null && undoFor !in state.finishing) {
            snackbar.currentSnackbarData?.dismiss()
        }
    }
    val tick = { item: ItemView ->
        val ticked = actions.tick(item)
        if (ticked != null) {
            scope.launch {
                snackbar.currentSnackbarData?.dismiss()
                undoFor = item.id
                val answer = snackbar.showSnackbar(
                    message = "Completed: ${item.title}",
                    actionLabel = "Undo",
                    duration = SnackbarDuration.Short,
                )
                if (undoFor == item.id) {
                    undoFor = null
                }
                // Each answer settles its own tick only.
                if (answer == SnackbarResult.ActionPerformed) {
                    actions.untick(item.id, ticked)
                } else {
                    actions.completeNow(item.id, ticked)
                }
            }
        }
        Unit
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Text(
                        when {
                            settingUp -> "Sign in"
                            shown == Page.Health -> "Health"
                            shown == Page.Settings -> "Settings"
                            else -> "Nudge"
                        },
                    )
                },
                navigationIcon = {
                    if (shown != Page.Lists && !settingUp) {
                        IconButton(onClick = { page = Page.Lists }) {
                            Icon(
                                Icons.AutoMirrored.Filled.ArrowBack,
                                contentDescription = "Back",
                            )
                        }
                    }
                },
                actions = {
                    if (!settingUp) {
                        MainMenu(
                            state,
                            onSync = actions.sync,
                            onPage = { page = it },
                        )
                    }
                },
            )
        },
        floatingActionButton = {
            if (shown == Page.Lists && state.copy != null) {
                FloatingActionButton(onClick = { adding = true }) {
                    Icon(Icons.Filled.Add, contentDescription = "Add to Inbox")
                }
            }
        },
        snackbarHost = { SnackbarHost(snackbar) },
    ) { padding ->
        Column(Modifier.fillMaxSize().padding(padding)) {
            state.update?.let { UpdateBar(it, actions.update) }
            if (state.refused.isNotEmpty()) {
                RefusedBar(state.refused) {
                    actions.dismissRefused(state.refused)
                }
            }
            when (shown) {
                Page.Health -> HealthView(Modifier.weight(1f))
                Page.Settings -> Box(Modifier.weight(1f)) {
                    SettingsForm(
                        state,
                        onSave = { url, token ->
                            actions.save(url, token)
                            page = Page.Lists
                        },
                        onGoogle = actions.google,
                    )
                }
                Page.Lists -> ListsView(
                    state,
                    tab,
                    onTab = { tab = it },
                    onSync = actions.sync,
                    onTick = tick,
                    modifier = Modifier.weight(1f),
                )
            }
            StatusLine(state)
        }
    }

    val copy = state.copy
    if (adding && copy != null) {
        QuickAddSheet(
            zoneOf(copy.timeZone),
            // From Today, a new item is for today, as in Todoist.
            startDay = if (tab == 0) 1 else 0,
            onAdd = actions.add,
            onClose = { adding = false },
        )
    }
}

/** The top bar's menu: Sync now, Health and Settings. */
@Composable
private fun MainMenu(
    state: MainState,
    onSync: () -> Unit,
    onPage: (Page) -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    Box {
        IconButton(onClick = { open = true }) {
            Icon(Icons.Filled.MoreVert, contentDescription = "More")
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            DropdownMenuItem(
                text = {
                    Text(if (state.syncing) "Syncing…" else "Sync now")
                },
                enabled = !state.syncing,
                onClick = {
                    open = false
                    onSync()
                },
            )
            DropdownMenuItem(
                text = { Text("Health") },
                onClick = {
                    open = false
                    onPage(Page.Health)
                },
            )
            DropdownMenuItem(
                text = { Text("Settings") },
                onClick = {
                    open = false
                    onPage(Page.Settings)
                },
            )
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ListsView(
    state: MainState,
    tab: Int,
    onTab: (Int) -> Unit,
    onSync: () -> Unit,
    onTick: (ItemView) -> Unit,
    modifier: Modifier,
) {
    val copy = state.copy
    val hidden = state.completing + state.finishing
    val zone = copy?.let { zoneOf(it.timeZone) } ?: ZoneId.systemDefault()
    val today by rememberToday(zone)
    val agenda = copy?.let { Lists.agenda(it, today, hidden) }.orEmpty()
    val missed = copy?.let {
        missedReminders(it, state.firings, hidden, System.currentTimeMillis())
    }.orEmpty()
    // The Today tab counts what is late or due today, as the web
    // app's Today link does; Missed counts its rows.
    val counts = listOf(
        agenda.filter { it.name != WEEK }.sumOf { it.items.size },
        0,
        0,
        missed.size,
    )
    // Pulled down by hand: the spinner shows for that sync only,
    // not for the one each return to the app starts.
    var pulled by remember { mutableStateOf(false) }
    LaunchedEffect(state.syncing) {
        if (!state.syncing) {
            pulled = false
        }
    }

    Column(modifier) {
        TabRow(selectedTabIndex = tab) {
            TABS.forEachIndexed { index, name ->
                Tab(
                    selected = tab == index,
                    onClick = { onTab(index) },
                    text = { TabLabel(name, counts[index]) },
                )
            }
        }
        PullToRefreshBox(
            isRefreshing = pulled && state.syncing,
            onRefresh = {
                pulled = true
                onSync()
            },
            modifier = Modifier.fillMaxSize(),
        ) {
            if (copy == null) {
                Empty("Nothing synced yet. Pull down to sync.")
                return@PullToRefreshBox
            }

            val projects = copy.projects.associate { it.id to it.name }
            val row: @Composable (ItemView, String?) -> Unit = { item, first ->
                ItemRow(item, projects[item.projectId], today, onTick, first)
            }
            when (tab) {
                0 -> Grouped(
                    agenda,
                    "Nothing is late, due today or due in the next " +
                        "seven days.",
                ) { _, item ->
                    Box(
                        if (Lists.deferred(item, today)) {
                            Modifier.alpha(0.6f)
                        } else {
                            Modifier
                        },
                    ) {
                        // Today's group says the day already.
                        row(item, null)
                    }
                }
                1 -> Grouped(
                    listOf(Lists.Group("", Lists.inbox(copy, hidden))),
                    "The Inbox is empty.",
                ) { _, item -> row(item, null) }
                2 -> Grouped(
                    Lists.nextByContext(copy, today, hidden),
                    "No next actions.",
                ) { _, item -> row(item, null) }
                else -> MissedList(missed, zone, row)
            }
        }
    }
}

private const val WEEK = "Next seven days"
private val TABS = listOf("Today", "Inbox", "Next", "Missed")

@Composable
private fun TabLabel(name: String, count: Int) {
    if (count == 0) {
        Text(name)
        return
    }

    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        Text(name)
        Badge { Text("$count") }
    }
}

@Composable
private fun Empty(text: String) {
    // A list, so that an empty tab can be pulled down too.
    LazyColumn(Modifier.fillMaxSize()) {
        item {
            Text(
                text,
                style = MaterialTheme.typography.bodyLarge,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(24.dp),
            )
        }
    }
}

/** Groups under their headings; a group with no name has none. An
 * item listed in two groups (two contexts) gets a row in each. */
@Composable
private fun Grouped(
    groups: List<Lists.Group>,
    empty: String,
    row: @Composable (Lists.Group, ItemView) -> Unit,
) {
    if (groups.all { it.items.isEmpty() }) {
        Empty(empty)
        return
    }

    LazyColumn(
        Modifier.fillMaxSize(),
        // Room under the last row for the + button.
        contentPadding = PaddingValues(bottom = 88.dp),
    ) {
        for (group in groups) {
            heading(group)
            items(group.items, key = { group.key + "/" + it.id }) { item ->
                row(group, item)
                HorizontalDivider()
            }
        }
    }
}

private fun LazyListScope.heading(group: Lists.Group) {
    if (group.name.isEmpty()) {
        return
    }

    item(key = "heading/" + group.key) {
        Text(
            group.name,
            style = MaterialTheme.typography.titleSmall,
            color = MaterialTheme.colorScheme.primary,
            modifier = Modifier.padding(
                start = 16.dp,
                end = 16.dp,
                top = 20.dp,
                bottom = 4.dp,
            ),
        )
    }
}

/** Reminders that came due with no answer, as the web app's
 * Missed page lists them. */
@Composable
private fun MissedList(
    missed: List<MissedReminder>,
    zone: ZoneId,
    row: @Composable (ItemView, String?) -> Unit,
) {
    if (missed.isEmpty()) {
        Empty("No missed reminders.")
        return
    }

    LazyColumn(
        Modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = 88.dp),
    ) {
        items(missed, key = { it.key }) { line ->
            row(
                line.item,
                "reminded " + Words.instant(
                    Instant.ofEpochMilli(line.fireAtMs),
                    zone,
                ),
            )
            HorizontalDivider()
        }
    }
}

/**
 * Quick add, in a sheet the + button opens: a title, and no date,
 * today or tomorrow, into the Inbox. Works with no signal; the item
 * is sent when there is one. The sheet stays open for the next one.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun QuickAddSheet(
    zone: ZoneId,
    startDay: Int,
    onAdd: (String, LocalDate?) -> Boolean,
    onClose: () -> Unit,
) {
    var title by rememberSaveable { mutableStateOf("") }
    var dayChoice by rememberSaveable { mutableIntStateOf(startDay) }
    val focus = remember { FocusRequester() }
    val add = {
        // The lists' today, in the owner's zone.
        val today = LocalDate.now(zone)
        val due = when (dayChoice) {
            1 -> today
            2 -> today.plusDays(1)
            else -> null
        }
        if (title.isNotBlank() && onAdd(title, due)) {
            title = ""
        }
    }
    ModalBottomSheet(onDismissRequest = onClose) {
        Column(
            Modifier
                .fillMaxWidth()
                .padding(start = 16.dp, end = 16.dp, bottom = 16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedTextField(
                value = title,
                onValueChange = { title = it },
                placeholder = { Text("Add to Inbox") },
                singleLine = true,
                keyboardOptions = KeyboardOptions(
                    capitalization = KeyboardCapitalization.Sentences,
                    imeAction = ImeAction.Done,
                ),
                keyboardActions = KeyboardActions(onDone = { add() }),
                modifier = Modifier.fillMaxWidth().focusRequester(focus),
            )
            Row(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                DAYS.forEachIndexed { index, label ->
                    FilterChip(
                        selected = dayChoice == index,
                        onClick = { dayChoice = index },
                        label = { Text(label) },
                    )
                }
                Spacer(Modifier.weight(1f))
                Button(onClick = add, enabled = title.isNotBlank()) {
                    Text("Add")
                }
            }
        }
    }
    LaunchedEffect(Unit) { focus.requestFocus() }
}

private val DAYS = listOf("No date", "Today", "Tomorrow")

/**
 * One item: the circle completes it (with Undo), a tap anywhere else
 * opens its sheet (Complete, a new date, or Edit). A late date shows
 * in red, and the circle takes the item's priority colour.
 */
@Composable
private fun ItemRow(
    item: ItemView,
    project: String?,
    today: LocalDate,
    onTick: (ItemView) -> Unit,
    first: String? = null,
) {
    val context = LocalContext.current
    Row(
        Modifier
            .fillMaxWidth()
            .clickable {
                context.startActivity(
                    Intent(context, ReminderActivity::class.java)
                        .putExtra(Alarms.EXTRA_ITEM, item.id),
                )
            }
            .padding(start = 4.dp, end = 16.dp, top = 4.dp, bottom = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        CheckCircle(item, onTick)
        Column(Modifier.weight(1f).padding(vertical = 6.dp)) {
            Text(item.title, style = MaterialTheme.typography.bodyLarge)
            val late = item.due
                ?.let { LocalDate.parse(it.date) < today } == true
            val error = MaterialTheme.colorScheme.error
            val facts = buildAnnotatedString {
                val parts = listOfNotNull(
                    first,
                    item.due?.let { Words.due(it, today) },
                    project,
                    if (item.repeat != null) "repeats" else null,
                )
                parts.forEachIndexed { index, part ->
                    if (index > 0) {
                        append(" · ")
                    }
                    if (late && first == null && index == 0) {
                        withStyle(SpanStyle(color = error)) { append(part) }
                    } else {
                        append(part)
                    }
                }
            }
            if (facts.isNotEmpty()) {
                Text(
                    facts,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

/** The round check box in front of an item, as Todoist and the web
 * app draw it. */
@Composable
private fun CheckCircle(item: ItemView, onTick: (ItemView) -> Unit) {
    val color = priorityColor(item.priority)
        ?: MaterialTheme.colorScheme.outline
    IconButton(
        onClick = { onTick(item) },
        modifier = Modifier.semantics {
            contentDescription = "Complete ${item.title}"
        },
    ) {
        Box(
            Modifier
                .size(22.dp)
                .border(2.dp, color, CircleShape),
        )
    }
}

@Composable
private fun SettingsForm(
    state: MainState,
    onSave: (String, String) -> Unit,
    onGoogle: (String) -> Unit,
) {
    var server by rememberSaveable { mutableStateOf(state.serverUrl) }
    var token by rememberSaveable { mutableStateOf("") }
    var withToken by rememberSaveable { mutableStateOf(false) }
    Column(
        Modifier.fillMaxWidth().padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Text(
            "Sign in with the Google account you use for Nudge.",
            style = MaterialTheme.typography.bodyMedium,
        )
        OutlinedTextField(
            value = server,
            onValueChange = { server = it },
            label = { Text("Server") },
            singleLine = true,
            modifier = Modifier.fillMaxWidth(),
        )
        Button(
            onClick = { onGoogle(server) },
            enabled = server.isNotBlank() && !state.syncing,
        ) {
            Text("Sign in with Google")
        }
        if (!withToken) {
            TextButton(onClick = { withToken = true }) {
                Text("Use an API token instead")
            }
            return@Column
        }

        OutlinedTextField(
            value = token,
            onValueChange = { token = it },
            label = {
                Text(if (state.hasToken) "New API token (optional)" else "API token")
            },
            singleLine = true,
            visualTransformation = PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth(),
        )
        Button(
            onClick = { onSave(server, token) },
            enabled = server.isNotBlank() && (state.hasToken || token.isNotBlank()),
        ) {
            Text("Save")
        }
    }
}

@Composable
private fun UpdateBar(update: LatestBuild, onUpdate: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            "Version ${update.versionName} is ready.",
            style = MaterialTheme.typography.bodyMedium,
            modifier = Modifier.weight(1f),
        )
        Button(onClick = onUpdate) {
            Text("Update")
        }
    }
}

/**
 * Changes the server refused, newest first, so none is lost without
 * a word. The lists already show what the server has.
 */
@Composable
private fun RefusedBar(refused: List<Refusal>, onDismiss: () -> Unit) {
    var all by rememberSaveable { mutableStateOf(false) }
    val shown = if (all) refused.size else SHOWN_REFUSALS
    Column(
        Modifier
            .fillMaxWidth()
            .heightIn(max = 240.dp)
            .verticalScroll(rememberScrollState())
            .padding(horizontal = 16.dp, vertical = 4.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                if (refused.size == 1) {
                    "The server did not take a change:"
                } else {
                    "The server did not take ${refused.size} changes:"
                },
                style = MaterialTheme.typography.titleSmall,
                color = MaterialTheme.colorScheme.error,
                modifier = Modifier.weight(1f),
            )
            TextButton(onClick = onDismiss) {
                Text("Dismiss")
            }
        }
        refused.asReversed().take(shown).forEach {
            Text(
                Refusals.line(it),
                style = MaterialTheme.typography.bodySmall,
                modifier = Modifier.padding(bottom = 4.dp),
            )
        }
        if (refused.size > SHOWN_REFUSALS) {
            TextButton(onClick = { all = !all }) {
                Text(
                    if (all) {
                        "Show fewer"
                    } else {
                        "Show ${refused.size - SHOWN_REFUSALS} more"
                    },
                )
            }
        }
    }
}

private const val SHOWN_REFUSALS = 3

@Composable
private fun StatusLine(state: MainState) {
    val text = when {
        !state.notifications -> "Notifications are off: reminders will not show."
        !state.exactAlarms -> "Alarms are not allowed: reminders will not fire."
        state.syncing -> "Syncing…"
        state.lastError.isNotEmpty() -> state.lastError
        state.lastSyncAt == 0L -> "Not synced yet."
        else -> "Synced " + DateUtils.getRelativeTimeSpanString(
            state.lastSyncAt,
            System.currentTimeMillis(),
            DateUtils.MINUTE_IN_MILLIS,
        )
    }
    Text(
        text,
        style = MaterialTheme.typography.bodySmall,
        modifier = Modifier.fillMaxWidth().padding(16.dp),
    )
}

/**
 * Today in the owner's zone, kept current: read again whenever the
 * screen resumes and at each midnight in that zone while it shows.
 */
@Composable
private fun rememberToday(zone: ZoneId): State<LocalDate> {
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    return produceState(LocalDate.now(zone), zone, lifecycle) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            while (true) {
                val now = ZonedDateTime.now(zone)
                value = now.toLocalDate()
                delay(untilTomorrow(now))
            }
        }
    }
}

/** Milliseconds from [now] to just after the next midnight. */
private fun untilTomorrow(now: ZonedDateTime): Long {
    val next = now.toLocalDate().plusDays(1).atStartOfDay(now.zone)
    return Duration.between(now, next).toMillis() + 1_000
}
