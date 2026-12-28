package nudge.android

import android.Manifest
import android.app.Activity
import android.content.ActivityNotFoundException
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.SystemClock
import android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES
import android.text.format.DateUtils
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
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
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.List
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.DateRange
import androidx.compose.material.icons.filled.MailOutline
import androidx.compose.material.icons.filled.Notifications
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.SnackbarResult
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableFloatStateOf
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
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import java.time.Duration
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.ZonedDateTime
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

class MainActivity : ComponentActivity() {
    private val model: MainModel by viewModels()

    /** The project a shortcut on the app icon asked for, until the
     * screen has opened it. */
    private var opening by mutableStateOf<String?>(null)

    private val askNotifications = registerForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { model.reload() }

    /** Back from the system's "install unknown apps" switch. Turning
     * it on can restart the app, and this still gets the answer. */
    private val askInstalls = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult(),
    ) {
        if (AppUpdate.allowed(this)) {
            model.installUpdate()
        } else {
            AppUpdate.notAllowed()
        }
    }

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
            opening = Shortcuts.projectOf(intent)
        } else {
            // Not from the intent again: it may be handled already.
            opening = savedInstanceState.getString(KEY_OPENING)
        }
        // Android's own "Update this app?", shown when it wants the
        // owner's yes; only from the open screen may it be opened.
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.RESUMED) {
                AppUpdate.step.collect {
                    if (it is UpdateStep.Confirm) {
                        AppUpdate.settle()
                        startActivity(it.prompt)
                    }
                }
            }
        }
        setContent {
            NudgeTheme {
                val state by model.state.collectAsStateWithLifecycle()
                val offer by Undo.offer.collectAsStateWithLifecycle()
                val step by AppUpdate.step.collectAsStateWithLifecycle()
                MainScreen(
                    state,
                    step,
                    MainActions(
                        sync = model::syncNow,
                        save = model::saveSettings,
                        update = ::startUpdate,
                        cancelUpdate = model::cancelUpdate,
                        updateInBrowser = ::openUpdate,
                        google = ::signInWithGoogle,
                        add = model::quickAdd,
                        tick = model::completeSoon,
                        untick = model::undoComplete,
                        completeNow = model::completeNow,
                        dismissRefused = model::dismissRefused,
                        toggleOnIcon = model::toggleOnIcon,
                        toggleChecklist = model::toggleChecklist,
                    ),
                    opening,
                    onOpened = { opening = null },
                    offer = offer,
                    onAnswered = ::answered,
                )
            }
        }
    }

    /** The bar that offered to undo something is gone. */
    private fun answered(offer: UndoOffer, undo: Boolean) {
        if (!undo) {
            Undo.settle(offer.key)
        } else if (!Alarms.undo(this, offer.key)) {
            Feedback.say(this, Feedback.TOO_LATE)
        }
        Undo.offer.compareAndSet(offer, null)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString(KEY_OPENING, opening)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        signedIn(intent)
        Shortcuts.projectOf(intent)?.let { opening = it }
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
        browse(page)
    }

    private fun browse(page: String) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(page)))
        } catch (e: ActivityNotFoundException) {
            Feedback.say(this, "This phone has no browser to open that with.")
        }
    }

    /** Updates the app in place, once the owner lets Nudge install
     * apps: Android asks for that one time, in its settings. */
    private fun startUpdate() {
        if (AppUpdate.allowed(this)) {
            model.installUpdate()
        } else {
            askInstalls.launch(
                Intent(
                    ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                    Uri.parse("package:$packageName"),
                ),
            )
        }
    }

    /** For when updating in place fails: the browser downloads the
     * new build; tapping the download installs it over this one. */
    private fun openUpdate() {
        browse(Updates.APK_URL)
    }

    override fun onResume() {
        super.onResume()
        model.syncNow()
        model.checkForUpdate()
        AppUpdate.cancelNotification(this)
    }

    override fun onStop() {
        // The Undo bar goes with the screen; what it offered to undo
        // is completed now.
        model.completeAll()
        if (!isChangingConfigurations) {
            Undo.settleOffer()
        }
        super.onStop()
    }

    private companion object {
        const val KEY_OPENING = "opening"
    }
}

/** What the main screen's controls do. */
class MainActions(
    val sync: () -> Unit,
    val save: (String, String) -> Unit,
    val update: () -> Unit,
    val cancelUpdate: () -> Unit,
    val updateInBrowser: () -> Unit,
    val google: (String) -> Unit,
    val add: (Captured, LocalDate?, CaptureName?) -> NewItem?,
    /** Ticks an item: it leaves the lists, with an Undo offered. */
    val tick: (ItemView) -> Long?,
    val untick: (String, Long) -> Unit,
    val completeNow: (String, Long) -> Unit,
    val dismissRefused: (List<Refusal>) -> Unit,
    /** Puts a project on the app icon's long-press menu, or off. */
    val toggleOnIcon: (ProjectView) -> Unit,
    /** Makes a project a checklist, or an ordinary one again. */
    val toggleChecklist: (ProjectView) -> Unit,
)

/** The pages the top bar's menu opens over the lists. */
internal enum class Page(val title: String) {
    Lists("Nudge"),
    Search("Search"),
    Waiting("Waiting for"),
    Someday("Someday/maybe"),
    Review("Weekly review"),
    Health("Health"),
    Settings("Settings"),
}

/** The app's one screen. [opening] is a project to open ready to add
 * to, from a shortcut on the app icon; [onOpened] says it is done. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MainScreen(
    state: MainState,
    updateStep: UpdateStep,
    actions: MainActions,
    opening: String? = null,
    onOpened: () -> Unit = {},
    /** What was just done in a menu or the editor, to undo. */
    offer: UndoOffer? = null,
    onAnswered: (UndoOffer, Boolean) -> Unit = { _, _ -> },
) {
    var page by rememberSaveable { mutableStateOf(Page.Lists) }
    var tab by rememberSaveable { mutableIntStateOf(0) }
    var adding by rememberSaveable { mutableStateOf(false) }
    // The project open in the Projects tab; Back, or the tab again,
    // returns to the tree.
    var openProject by rememberSaveable { mutableStateOf<String?>(null) }
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val settingUp = !state.hasToken
    val shown = if (settingUp) Page.Settings else page
    // The project page that shows, if one does: what + adds to.
    val inProject = state.copy?.projects
        ?.find { it.id == openProject }
        ?.takeIf { tab == PROJECTS }
    val context = LocalContext.current
    // Counts the shortcuts opened, so that each starts at No date.
    var openings by rememberSaveable { mutableIntStateOf(0) }
    // Waits for the first sync if there is no copy yet.
    LaunchedEffect(opening, state.copy == null) {
        val projects = state.copy?.projects
        if (opening != null && projects != null) {
            val there = projects.any { it.id == opening }
            page = Page.Lists
            tab = PROJECTS
            openProject = opening.takeIf { there }
            adding = there
            openings++
            if (!there) {
                Feedback.say(context, "That project is no longer in Nudge.")
            }
            onOpened()
        }
    }

    // Back leaves a page of the menu for the lists, as a page of
    // its own would.
    BackHandler(enabled = shown != Page.Lists && !settingUp) {
        page = Page.Lists
    }
    BackHandler(
        enabled = shown == Page.Lists && inProject != null,
    ) {
        openProject = null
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
        val next = state.copy?.takeIf { item.repeat != null }?.let {
            val today = LocalDate.now(zoneOf(it.timeZone))
            val date = Overlay.nextOf(it, item.id, today)?.next
            date?.let { day -> DueView(day, item.due?.time) } to today
        }
        val ticked = actions.tick(item)
        if (ticked != null) {
            scope.launch {
                snackbar.currentSnackbarData?.dismiss()
                undoFor = item.id
                val answer = snackbar.showSnackbar(
                    message = Feedback.completed(
                        item.title,
                        next?.first,
                        next?.second ?: LocalDate.now(),
                    ),
                    actionLabel = "Undo",
                    duration = SnackbarDuration.Long,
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

    LaunchedEffect(offer) {
        if (offer != null) {
            snackbar.currentSnackbarData?.dismiss()
            // Until the offer's own end, also when the phone is
            // turned meanwhile.
            val left = offer.untilMs - SystemClock.elapsedRealtime()
            val answer = withTimeoutOrNull(left) {
                snackbar.showSnackbar(
                    message = offer.text,
                    actionLabel = "Undo",
                    duration = SnackbarDuration.Indefinite,
                )
            }
            onAnswered(offer, answer == SnackbarResult.ActionPerformed)
        }
    }

    // The menu of a row; its Complete is done here, with the Undo.
    val menu = rememberLauncherForActivityResult(
        ActivityResultContracts.StartActivityForResult(),
    ) { result ->
        val itemId = result.data?.getStringExtra(Alarms.EXTRA_ITEM)
        if (result.resultCode == Activity.RESULT_OK && itemId != null) {
            val occurrence = result.data?.getStringExtra(SheetActivity.EXTRA_OCCURRENCE)
            val item = state.copy?.items?.find { it.id == itemId }
            if (item == null || item.repeat?.occurrence != occurrence) {
                Feedback.say(context, "Could not complete it. Open it again.")
            } else {
                tick(item)
            }
        }
    }
    val openMenu = { item: ItemView ->
        menu.launch(
            Intent(context, SheetActivity::class.java)
                .putExtra(Alarms.EXTRA_ITEM, item.id),
        )
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Text(
                        if (settingUp) "Sign in" else shown.title,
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
                        if (shown != Page.Search) {
                            IconButton(onClick = { page = Page.Search }) {
                                Icon(
                                    Icons.Filled.Search,
                                    contentDescription = "Search",
                                )
                            }
                        }
                        MainMenu(
                            state,
                            onSync = actions.sync,
                            onPage = { page = it },
                        )
                    }
                },
            )
        },
        bottomBar = {
            if (shown == Page.Lists) {
                val counts = tabCounts(state)
                NavigationBar {
                    TABS.forEachIndexed { index, (name, icon) ->
                        NavigationBarItem(
                            selected = tab == index,
                            onClick = {
                                if (index == PROJECTS) {
                                    openProject = null
                                }
                                tab = index
                            },
                            icon = { TabIcon(icon, counts[index]) },
                            label = { TabLabel(name) },
                        )
                    }
                }
            }
        },
        floatingActionButton = {
            if (shown == Page.Lists && state.copy != null) {
                FloatingActionButton(onClick = { adding = true }) {
                    Icon(Icons.Filled.Add, contentDescription = "Add to ${inProject?.name ?: "Inbox"}")
                }
            }
        },
        snackbarHost = { SnackbarHost(snackbar) },
    ) { padding ->
        Column(Modifier.fillMaxSize().padding(padding)) {
            // A failure shows even if the check for a newer build, made
            // again meanwhile, found none.
            val failed = (updateStep as? UpdateStep.Failed)?.reason
            if (state.update != null || failed != null) {
                UpdateBar(
                    state.update,
                    failed,
                    onUpdate = actions.update,
                    onBrowser = actions.updateInBrowser,
                )
            }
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
                Page.Search,
                Page.Waiting,
                Page.Someday,
                Page.Review -> MorePage(
                    shown,
                    state,
                    onTick = tick,
                    onMenu = openMenu,
                    onInbox = {
                        page = Page.Lists
                        tab = INBOX
                    },
                    onProject = {
                        page = Page.Lists
                        tab = PROJECTS
                        openProject = it
                    },
                    modifier = Modifier.weight(1f),
                )
                Page.Lists -> ListsView(
                    state,
                    tab,
                    openProject,
                    onOpenProject = { openProject = it },
                    onSync = actions.sync,
                    onTick = tick,
                    onMenu = openMenu,
                    onToggleOnIcon = actions.toggleOnIcon,
                    onToggleChecklist = actions.toggleChecklist,
                    modifier = Modifier.weight(1f),
                )
            }
            StatusLine(state)
        }
    }

    UpdateProgress(updateStep, onCancel = actions.cancelUpdate)

    val copy = state.copy
    if (adding && copy != null) {
        QuickAddSheet(
            zoneOf(copy.timeZone),
            projects = copy.projects.map { CaptureName(it.id, it.name) },
            contexts = copy.contexts.map { CaptureName(it.id, it.name) },
            into = inProject?.let { CaptureName(it.id, it.name) },
            // From Today, a new item is for today, as in Todoist.
            startDay = if (tab == 0) 1 else 0,
            opening = openings,
            onAdd = { captured, due ->
                actions.add(
                    captured,
                    due,
                    inProject?.let { CaptureName(it.id, it.name) },
                )
            },
            onClose = { adding = false },
        )
    }
}

/** The top bar's menu: the lists only looked over, the weekly
 * review, Sync now, Health and Settings. */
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
            for (page in listOf(Page.Waiting, Page.Someday, Page.Review)) {
                DropdownMenuItem(
                    text = { Text(page.title) },
                    onClick = {
                        open = false
                        onPage(page)
                    },
                )
            }
            HorizontalDivider()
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
    openProject: String?,
    onOpenProject: (String?) -> Unit,
    onSync: () -> Unit,
    onTick: (ItemView) -> Unit,
    onMenu: (ItemView) -> Unit,
    onToggleOnIcon: (ProjectView) -> Unit,
    onToggleChecklist: (ProjectView) -> Unit,
    modifier: Modifier,
) {
    val copy = state.copy
    val hidden = state.completing + state.finishing
    val zone = copy?.let { zoneOf(it.timeZone) } ?: ZoneId.systemDefault()
    val today by rememberToday(zone)
    val agenda = copy?.let { Lists.agenda(it, today, hidden) }.orEmpty()
    val now by rememberNow(state.firings)
    val reminders = copy?.let {
        openReminders(it, state.firings, hidden, now)
    } ?: OpenReminders()
    // Pulled down by hand: the spinner shows for that sync only,
    // not for the one each return to the app starts.
    var pulled by remember { mutableStateOf(false) }
    LaunchedEffect(state.syncing) {
        if (!state.syncing) {
            pulled = false
        }
    }

    Column(modifier) {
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
                ItemRow(item, projects[item.projectId], today, onTick, onMenu, first)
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
                PROJECTS -> {
                    val shown = openProject
                        ?.let { id -> copy.projects.find { it.id == id } }
                    if (shown == null) {
                        ProjectTree(
                            Lists.projectTree(copy, hidden),
                            onOpen = onOpenProject,
                        )
                    } else {
                        ProjectPage(
                            shown,
                            copy,
                            hidden,
                            onOpen = onOpenProject,
                            onClose = { onOpenProject(null) },
                            onIcon = shown.id in state.onIcon,
                            onToggleOnIcon = { onToggleOnIcon(shown) },
                            onToggleChecklist = { onToggleChecklist(shown) },
                        ) { item ->
                            // Every row is in this project; none names it.
                            ItemRow(item, null, today, onTick, onMenu)
                        }
                    }
                }
                else -> NotificationsList(reminders, zone, today, row)
            }
        }
    }
}

/** The bottom bar's views. */
private val TABS = listOf(
    "Today" to Icons.Filled.DateRange,
    "Inbox" to Icons.Filled.MailOutline,
    "Next" to Icons.Filled.PlayArrow,
    "Projects" to Icons.AutoMirrored.Filled.List,
    "Notifications" to Icons.Filled.Notifications,
)

/**
 * The bottom bar's counts: Today what is late or due today, as the
 * web app's Today link counts; Notifications those not answered, as its
 * Missed link does, without the snoozed; none on the others.
 */
@Composable
private fun tabCounts(state: MainState): List<Int> {
    val copy = state.copy ?: return TABS.map { 0 }
    val hidden = state.completing + state.finishing
    val today by rememberToday(zoneOf(copy.timeZone))
    val late = Lists.todayCount(copy, today, hidden)
    val now by rememberNow(state.firings)
    val unanswered = openReminders(
        copy,
        state.firings,
        hidden,
        now,
    ).unanswered
    return listOf(late, 0, 0, 0, unanswered)
}
private const val INBOX = 1
private const val PROJECTS = 3
private const val MAX_INDENT = 4

/** The Projects tab: every project as a tree, with its open items
 * counted; a tap opens it. */
@Composable
private fun ProjectTree(
    lines: List<Lists.ProjectLine>,
    onOpen: (String) -> Unit,
) {
    if (lines.isEmpty()) {
        Empty("No projects yet. Make them on the web.")
        return
    }

    LazyColumn(
        Modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = 88.dp),
    ) {
        items(lines, key = { it.project.id }) { line ->
            ProjectRow(line, line.depth) {
                onOpen(line.project.id)
            }
            HorizontalDivider()
        }
    }
}

@Composable
internal fun ProjectRow(
    line: Lists.ProjectLine,
    depth: Int,
    onClick: () -> Unit,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(
                // Capped, so a deep project's name stays in sight.
                start = 16.dp + 20.dp * minOf(depth, MAX_INDENT),
                end = 16.dp,
                top = 14.dp,
                bottom = 14.dp,
            ),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            "#",
            color = MaterialTheme.colorScheme.primary,
            style = MaterialTheme.typography.titleMedium,
            modifier = Modifier.padding(end = 12.dp),
        )
        Text(
            line.project.name,
            style = MaterialTheme.typography.bodyLarge,
            modifier = Modifier.weight(1f),
        )
        val note = when {
            // Its items are not counted, as on the web.
            line.project.checklist -> "checklist"
            line.openItems > 0 -> "${line.openItems}"
            else -> null
        }
        if (note != null) {
            Text(
                note,
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

/**
 * One project, as its web page shows it: the projects under it,
 * then its open items by list.
 */
@Composable
private fun ProjectPage(
    project: ProjectView,
    copy: LocalCopy,
    hidden: Set<String>,
    onOpen: (String) -> Unit,
    onClose: () -> Unit,
    onIcon: Boolean,
    onToggleOnIcon: () -> Unit,
    onToggleChecklist: () -> Unit,
    row: @Composable (ItemView) -> Unit,
) {
    val groups = Lists.project(copy, project.id, hidden)
    val children = Lists.projectTree(copy, hidden)
        .filter { it.project.parentId == project.id }
    // Each project opens at its top, not where the last one was.
    key(project.id) {
        LazyColumn(
            Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = 88.dp),
        ) {
            item(key = "head") {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onClose) {
                        Icon(
                            Icons.AutoMirrored.Filled.ArrowBack,
                            contentDescription = "All projects",
                        )
                    }
                    Text(
                        project.name,
                        style = MaterialTheme.typography.titleLarge,
                        modifier = Modifier.weight(1f),
                    )
                    ProjectMenu(
                        onIcon,
                        onToggleOnIcon,
                        project.checklist,
                        onToggleChecklist,
                    )
                }
            }
            if (children.isNotEmpty()) {
                heading(Lists.Group("Projects in it", emptyList(), "children"))
                items(children, key = { "child/" + it.project.id }) { line ->
                    ProjectRow(line, 0) {
                        onOpen(line.project.id)
                    }
                    HorizontalDivider()
                }
            }
            for (group in groups) {
                heading(group)
                items(group.items, key = { group.key + "/" + it.id }) { item ->
                    row(item)
                    HorizontalDivider()
                }
            }
            if (groups.isEmpty()) {
                item(key = "empty") {
                    Text(
                        "No open items in this project.",
                        style = MaterialTheme.typography.bodyLarge,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(24.dp),
                    )
                }
            }
        }
    }
}

/** A project page's own menu, for what is set once and left. */
@Composable
private fun ProjectMenu(
    onIcon: Boolean,
    onToggleOnIcon: () -> Unit,
    checklist: Boolean,
    onToggleChecklist: () -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    Box {
        IconButton(onClick = { open = true }) {
            Icon(
                Icons.Filled.Settings,
                contentDescription = "Project settings",
                tint = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            DropdownMenuItem(
                text = {
                    Text(if (onIcon) "Take off app icon" else "Put on app icon")
                },
                onClick = {
                    open = false
                    onToggleOnIcon()
                },
            )
            DropdownMenuItem(
                text = {
                    Text(if (checklist) "Make it an ordinary project" else "Make it a checklist")
                },
                onClick = {
                    open = false
                    onToggleChecklist()
                },
            )
        }
    }
}

/** A tab's name, made smaller until all of it fits: "Notifications"
 * is wider than a fifth of a phone's screen. */
@Composable
private fun TabLabel(name: String) {
    val style = LocalTextStyle.current
    var scale by remember(name) { mutableFloatStateOf(1f) }
    Text(
        name,
        maxLines = 1,
        softWrap = false,
        fontSize = style.fontSize * scale,
        letterSpacing = if (scale < 1f) 0.sp else style.letterSpacing,
        onTextLayout = {
            if (it.hasVisualOverflow && scale > SMALLEST_LABEL) {
                scale -= 0.05f
            }
        },
    )
}

private const val SMALLEST_LABEL = 0.6f

@Composable
private fun TabIcon(icon: ImageVector, count: Int) {
    BadgedBox(
        badge = {
            if (count > 0) {
                Badge { Text("$count") }
            }
        },
    ) {
        Icon(icon, contentDescription = null)
    }
}

@Composable
internal fun Empty(text: String) {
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
internal fun Grouped(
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

internal fun LazyListScope.heading(group: Lists.Group) {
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

/** Every reminder that has rung on an item still open: what shows
 * now, what is snoozed and until when, and what was missed. */
@Composable
internal fun NotificationsList(
    reminders: OpenReminders,
    zone: ZoneId,
    today: LocalDate,
    row: @Composable (ItemView, String?) -> Unit,
) {
    val groups = listOf(
        Triple("Active", reminders.active) { line: OpenReminder ->
            line.backAtMs?.let { "swiped away, back ${back(it)}" }
                ?: "reminded ${soon(line.fireAtMs, zone, today)}"
        },
        Triple("Snoozed", reminders.snoozed) { line: OpenReminder ->
            line.backAtMs?.let { "snoozed until ${back(it)}" }.orEmpty()
        },
        Triple("Missed", reminders.missed) { line: OpenReminder ->
            "reminded ${soon(line.fireAtMs, zone, today)}"
        },
    ).filter { it.second.isNotEmpty() }
    if (groups.isEmpty()) {
        Empty("No active or snoozed notifications.")
        return
    }

    LazyColumn(
        Modifier.fillMaxSize(),
        contentPadding = PaddingValues(bottom = 88.dp),
    ) {
        for ((name, lines, says) in groups) {
            heading(Lists.Group(name, emptyList()))
            items(lines, key = { it.key }) { line ->
                row(line.item, says(line))
                HorizontalDivider()
            }
        }
    }
}

/** In the phone's own zone, as the Snooze sheet takes and says it. */
private fun back(ms: Long): String {
    val zone = ZoneId.systemDefault()
    return soon(ms, zone, LocalDate.now(zone))
}

private fun soon(ms: Long, zone: ZoneId, today: LocalDate): String =
    Words.soon(Instant.ofEpochMilli(ms), zone, today)

/**
 * One item: the circle completes it (with Undo), a tap anywhere else
 * opens its sheet (Complete, a new date, or Edit). A late date or
 * deadline shows in red, and the circle takes the item's priority colour.
 */
@Composable
internal fun ItemRow(
    item: ItemView,
    project: String?,
    today: LocalDate,
    onTick: (ItemView) -> Unit,
    onMenu: (ItemView) -> Unit,
    first: String? = null,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .clickable { onMenu(item) }
            .padding(start = 4.dp, end = 16.dp, top = 4.dp, bottom = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        CheckCircle(item, onTick)
        Column(Modifier.weight(1f).padding(vertical = 6.dp)) {
            Text(item.title, style = MaterialTheme.typography.bodyLarge)
            val error = MaterialTheme.colorScheme.error
            val facts = buildAnnotatedString {
                val parts = Lists.facts(item, project, today, first)
                parts.forEachIndexed { index, part ->
                    if (index > 0) {
                        append(" · ")
                    }
                    if (part.late) {
                        withStyle(SpanStyle(color = error)) { append(part.text) }
                    } else {
                        append(part.text)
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

/** Offers the newer build; after a failed try, says why and offers
 * the browser too. */
@Composable
private fun UpdateBar(
    update: LatestBuild?,
    failed: String?,
    onUpdate: () -> Unit,
    onBrowser: () -> Unit,
) {
    Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(
                update?.let { "Version ${it.versionName} is ready." }
                    ?: "Update",
                style = MaterialTheme.typography.bodyMedium,
                modifier = Modifier.weight(1f),
            )
            Button(onClick = onUpdate) {
                Text(if (failed == null) "Update" else "Try again")
            }
        }
        if (failed != null) {
            Text(
                failed,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.error,
            )
            TextButton(onClick = onBrowser) {
                Text("Download in the browser")
            }
        }
    }
}

/**
 * The update under way, over the whole screen: installing closes the
 * app, which would lose anything half typed.
 */
@Composable
private fun UpdateProgress(step: UpdateStep, onCancel: () -> Unit) {
    if (step is UpdateStep.Downloading) {
        AlertDialog(
            onDismissRequest = {},
            title = { Text("Downloading the update") },
            text = {
                val percent = step.percent
                if (percent == null) {
                    LinearProgressIndicator(Modifier.fillMaxWidth())
                } else {
                    LinearProgressIndicator(
                        progress = { percent / 100f },
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            },
            confirmButton = {
                TextButton(onClick = onCancel) { Text("Cancel") }
            },
        )
    } else if (step == UpdateStep.Installing) {
        AlertDialog(
            onDismissRequest = {},
            title = { Text("Installing the update") },
            text = {
                Text(
                    "Nudge closes when it is done. " +
                        "A notification opens the new version. " +
                        "Anything you type before then is lost.",
                )
            },
            confirmButton = {
                TextButton(onClick = AppUpdate::settle) { Text("Hide") }
            },
        )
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
    // Read again each minute, so that "3 minutes ago" stays true.
    val now by produceState(System.currentTimeMillis(), state.lastSyncAt, state.syncing) {
        while (true) {
            value = System.currentTimeMillis()
            delay(DateUtils.MINUTE_IN_MILLIS)
        }
    }
    val text = when {
        !state.notifications -> "Notifications are off: reminders will not show."
        !state.exactAlarms -> "Alarms are not allowed: reminders will not fire."
        state.syncing -> "Syncing…"
        state.lastError.isNotEmpty() -> state.lastError
        state.lastSyncAt == 0L -> "Not synced yet."
        now - state.lastSyncAt < DateUtils.MINUTE_IN_MILLIS -> "Synced just now"
        else -> "Synced " + DateUtils.getRelativeTimeSpanString(
            state.lastSyncAt,
            now,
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
internal fun rememberToday(zone: ZoneId): State<LocalDate> {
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

/** The time, read again whenever the screen resumes and whenever a
 * reminder of [firings] comes due or its snooze ends. */
@Composable
private fun rememberNow(firings: FiringBook): State<Long> {
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    return produceState(System.currentTimeMillis(), firings, lifecycle) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            while (true) {
                val now = System.currentTimeMillis()
                value = now
                delay((nextTurn(firings, now) ?: break) - now)
            }
        }
    }
}

/** Milliseconds from [now] to just after the next midnight. */
private fun untilTomorrow(now: ZonedDateTime): Long {
    val next = now.toLocalDate().plusDays(1).atStartOfDay(now.zone)
    return Duration.between(now, next).toMillis() + 1_000
}
