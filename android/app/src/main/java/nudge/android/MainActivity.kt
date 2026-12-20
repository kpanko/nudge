package nudge.android

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.text.format.DateUtils
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Button
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.PasswordVisualTransformation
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
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.FilterChip
import androidx.compose.ui.text.input.ImeAction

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
            val colors = if (isSystemInDarkTheme()) {
                darkColorScheme()
            } else {
                lightColorScheme()
            }
            MaterialTheme(colorScheme = colors) {
                Surface(Modifier.fillMaxSize()) {
                    val state by model.state.collectAsStateWithLifecycle()
                    MainScreen(
                        state,
                        model::syncNow,
                        model::saveSettings,
                        ::openUpdate,
                        ::signInWithGoogle,
                        model::quickAdd,
                        model::dismissRefused,
                    )
                }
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
}

@Composable
private fun MainScreen(
    state: MainState,
    onSync: () -> Unit,
    onSave: (String, String) -> Unit,
    onUpdate: () -> Unit,
    onGoogle: (String) -> Unit,
    onAdd: (String, LocalDate?) -> Boolean,
    onDismissRefused: (List<Refusal>) -> Unit,
) {
    var showSettings by rememberSaveable { mutableStateOf(false) }
    var showHealth by rememberSaveable { mutableStateOf(false) }
    val settingUp = !state.hasToken
    Column(Modifier.fillMaxSize().safeDrawingPadding()) {
        Row(
            Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text("Nudge", style = MaterialTheme.typography.titleLarge)
            Spacer(Modifier.weight(1f))
            TextButton(onClick = onSync, enabled = !state.syncing) {
                Text(if (state.syncing) "Syncing" else "Sync")
            }
            TextButton(
                onClick = {
                    showHealth = !showHealth
                    showSettings = false
                },
            ) {
                Text(if (showHealth) "Lists" else "Health")
            }
            TextButton(
                onClick = {
                    showSettings = !showSettings
                    showHealth = false
                },
            ) {
                Text(if (showSettings) "Lists" else "Settings")
            }
        }
        state.update?.let { UpdateBar(it, onUpdate) }
        if (state.refused.isNotEmpty()) {
            RefusedBar(state.refused) { onDismissRefused(state.refused) }
        }
        if (showHealth) {
            HealthView(Modifier.weight(1f))
        } else if (showSettings || settingUp) {
            SettingsForm(
                state,
                onSave = { url, token ->
                    onSave(url, token)
                    showSettings = false
                },
                onGoogle = onGoogle,
            )
        } else {
            state.copy?.let { copy ->
                QuickAddBar(zoneOf(copy.timeZone), onAdd)
            }
            ListsView(
                state.copy,
                state.completing,
                state.firings,
                Modifier.weight(1f),
            )
        }
        StatusLine(state)
    }
}

@Composable
private fun ListsView(
    copy: LocalCopy?,
    hidden: Set<String>,
    firings: FiringBook,
    modifier: Modifier,
) {
    var tab by remember { mutableIntStateOf(0) }
    val names = listOf("Today", "Inbox", "Next", "Missed")
    Column(modifier) {
        TabRow(selectedTabIndex = tab) {
            names.forEachIndexed { index, name ->
                Tab(
                    selected = tab == index,
                    onClick = { tab = index },
                    text = { Text(name) },
                )
            }
        }
        if (copy == null) {
            Text(
                "Nothing synced yet.",
                Modifier.padding(16.dp),
            )
            return@Column
        }

        val zone = zoneOf(copy.timeZone)
        val today by rememberToday(zone)
        if (tab == 3) {
            MissedView(copy, firings, hidden, today, zone)
            return@Column
        }

        val items = when (tab) {
            0 -> Lists.today(copy, today, hidden)
            1 -> Lists.inbox(copy, hidden)
            else -> Lists.nextActions(copy, today, hidden)
        }
        val projects = copy.projects.associate { it.id to it.name }
        if (items.isEmpty()) {
            Text("Nothing here.", Modifier.padding(16.dp))
        }
        LazyColumn(Modifier.fillMaxSize()) {
            items(items, key = { it.id }) { item ->
                ItemRow(item, projects[item.projectId], today)
                HorizontalDivider()
            }
        }
    }
}

/** Reminders that came due with no answer, as the web app's
 * Missed page lists them. */
@Composable
private fun MissedView(
    copy: LocalCopy,
    firings: FiringBook,
    hidden: Set<String>,
    today: LocalDate,
    zone: ZoneId,
) {
    val missed = missedReminders(
        copy,
        firings,
        hidden,
        System.currentTimeMillis(),
    )
    if (missed.isEmpty()) {
        Text("No missed reminders.", Modifier.padding(16.dp))
        return
    }

    val projects = copy.projects.associate { it.id to it.name }
    LazyColumn(Modifier.fillMaxSize()) {
        items(missed, key = { it.key }) { row ->
            ItemRow(
                row.item,
                projects[row.item.projectId],
                today,
                "reminded " + Words.instant(Instant.ofEpochMilli(row.fireAtMs), zone),
            )
            HorizontalDivider()
        }
    }
}

/**
 * Quick add: a title, and no date, today or tomorrow, into the
 * Inbox. Works with no signal; the item is sent when there is one.
 */
@Composable
private fun QuickAddBar(
    zone: ZoneId,
    onAdd: (String, LocalDate?) -> Boolean,
) {
    var title by rememberSaveable { mutableStateOf("") }
    var dayChoice by rememberSaveable { mutableIntStateOf(0) }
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
            dayChoice = 0
        }
    }
    Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(
                value = title,
                onValueChange = { title = it },
                placeholder = { Text("Add to Inbox") },
                singleLine = true,
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
                keyboardActions = KeyboardActions(onDone = { add() }),
                modifier = Modifier.weight(1f),
            )
            TextButton(onClick = add, enabled = title.isNotBlank()) {
                Text("Add")
            }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            listOf("No date", "Today", "Tomorrow").forEachIndexed { index, label ->
                FilterChip(
                    selected = dayChoice == index,
                    onClick = { dayChoice = index },
                    label = { Text(label) },
                )
            }
        }
    }
}

/** One item; a tap opens its sheet (Complete, or a new date). */
@Composable
private fun ItemRow(
    item: ItemView,
    project: String?,
    today: LocalDate,
    first: String? = null,
) {
    val context = LocalContext.current
    Column(
        Modifier
            .fillMaxWidth()
            .clickable {
                context.startActivity(
                    Intent(context, ReminderActivity::class.java)
                        .putExtra(Alarms.EXTRA_ITEM, item.id),
                )
            }
            .padding(horizontal = 16.dp, vertical = 10.dp),
    ) {
        Text(item.title, style = MaterialTheme.typography.bodyLarge)
        val facts = listOfNotNull(
            first,
            item.due?.let { Words.due(it, today) },
            project,
            if (item.repeat != null) "repeats" else null,
        )
        if (facts.isNotEmpty()) {
            Text(
                facts.joinToString(" · "),
                style = MaterialTheme.typography.bodySmall,
            )
        }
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
