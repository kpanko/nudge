package nudge.android

import android.app.Application
import android.os.Build
import android.widget.Toast
import androidx.core.content.pm.PackageInfoCompat
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import java.io.IOException
import java.time.LocalDate
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch

/** What the screen shows. */
data class MainState(
    val copy: LocalCopy?,
    val serverUrl: String,
    val hasToken: Boolean,
    val lastSyncAt: Long,
    val lastError: String,
    val syncing: Boolean,
    /** Items completed here and not yet sent. */
    val completing: Set<String>,
    val exactAlarms: Boolean,
    val notifications: Boolean,
    /** A newer build to install, if one is published. */
    val update: LatestBuild? = null,
    /** Where each reminder stands on this phone. */
    val firings: FiringBook = FiringBook(),
    /** Items ticked in the lists whose Undo is still offered: left
     * out of the lists, and not completed yet. */
    val finishing: Set<String> = emptySet(),
    /** Changes the server refused, until dismissed. */
    val refused: List<Refusal> = emptyList(),
    /** Ids of the projects on the app icon's long-press menu. */
    val onIcon: Set<String> = emptySet(),
)

class MainModel(app: Application) : AndroidViewModel(app) {
    private val settings = Settings(app)
    private var update: LatestBuild? = null
    private var updating: Job? = null
    private val finishing = mutableMapOf<String, Finishing>()
    private var ticks = 0L
    private val _state = MutableStateFlow(read(syncing = false))
    val state: StateFlow<MainState> = _state

    init {
        // Background syncs change the copy too; show what they bring.
        // The first value read again closes the gap since read() above.
        viewModelScope.launch {
            Syncer.finished.collect {
                _state.value = read(syncing = _state.value.syncing)
            }
        }
        // So does Complete on a notification while the screen is open.
        viewModelScope.launch {
            Alarms.completed.collect { reload() }
        }
        // And a change the server refused, as soon as it is kept.
        viewModelScope.launch {
            Refusals.changed.collect { reload() }
        }
    }

    /** Reads the files again, for example after a notification
     * action changed them. */
    fun reload() {
        _state.value = read(syncing = _state.value.syncing)
    }

    /** The owner has read [shown]; any refused since stay. */
    fun dismissRefused(shown: List<Refusal>) {
        val refusals = Refusals(getApplication())
        refusals.remove(shown)
        if (refusals.load().isEmpty()) {
            Refusals.cancelNotification(getApplication())
        }
        reload()
    }

    fun syncNow() {
        if (_state.value.syncing) {
            return
        }

        _state.value = read(syncing = true)
        viewModelScope.launch {
            try {
                Syncer.run(getApplication())
            } finally {
                _state.value = read(syncing = false)
            }
        }
    }

    /** Adds a new item, shown at once and sent when there is a
     * network: as a next action in the project the line named or
     * else [into], or to the Inbox. False if it could not be saved. */
    fun quickAdd(captured: Captured, due: LocalDate?, into: CaptureName?): Boolean {
        val item = QuickAdd.newItem(captured, due, into)
        val added = Alarms.addItem(getApplication(), item) != null
        if (!added) {
            settings.lastError = SAVE_FAILED
        } else if (settings.lastError == SAVE_FAILED) {
            // Only this one: a sync's error stays until a sync clears it.
            settings.lastError = ""
        }
        reload()
        return added
    }

    /** Puts [project] on the app icon's long-press menu, or takes it
     * off. */
    fun toggleOnIcon(project: ProjectView) {
        val app = getApplication<Application>()
        val said = when {
            project.id in Shortcuts.projects(app) -> {
                Shortcuts.remove(app, project.id)
                "${project.name} is off the app icon."
            }
            Shortcuts.add(app, project) ->
                "Long-press the Nudge icon to add to ${project.name}."
            else ->
                "The app icon has room for ${Shortcuts.MOST} projects. Take one off first."
        }
        Toast.makeText(app, said, Toast.LENGTH_LONG).show()
        reload()
    }

    /** Offers a home screen button that adds to [project] by voice. */
    fun pinMicrophone(project: ProjectView) {
        val app = getApplication<Application>()
        if (!Shortcuts.pinMicrophone(app, project)) {
            Toast.makeText(
                app,
                "This home screen does not take buttons from apps.",
                Toast.LENGTH_LONG,
            ).show()
        }
    }

    /** Makes [project] a checklist, or an ordinary project again. */
    fun toggleChecklist(project: ProjectView) {
        val app = getApplication<Application>()
        val said = when {
            !Alarms.setChecklist(app, project.id, !project.checklist) ->
                "Could not save it. Try again."
            project.checklist ->
                "${project.name} is an ordinary project again."
            else ->
                "${project.name} is a checklist: its items stay out of Next and the counts."
        }
        Toast.makeText(app, said, Toast.LENGTH_LONG).show()
        reload()
    }

    /**
     * Ticks [item] in the lists: it leaves them at once, and is
     * completed when its Undo goes ([completeNow]) or after
     * [UNDO_MS] at the latest.
     */
    fun completeSoon(item: ItemView): Long? {
        if (item.id in finishing) {
            return null
        }

        val occurrence = item.repeat?.occurrence
        val tick = ++ticks
        val job = viewModelScope.launch {
            delay(UNDO_MS)
            completeNow(item.id, tick)
        }
        finishing[item.id] = Finishing(occurrence, job, tick)
        reload()
        return tick
    }

    /** Puts a ticked item back, if [tick] is still waiting. */
    fun undoComplete(itemId: String, tick: Long) {
        if (finishing[itemId]?.tick != tick) {
            return
        }

        finishing.remove(itemId)?.job?.cancel()
        reload()
    }

    /** Completes a ticked item now, as the sheet's Complete does; a
     * [tick] already settled (or a later tick of the item) is left
     * alone. Null settles whichever tick is waiting. */
    fun completeNow(itemId: String, tick: Long? = null) {
        val waiting = finishing[itemId] ?: return
        if (tick != null && waiting.tick != tick) {
            return
        }

        val pending = finishing.remove(itemId) ?: return
        pending.job.cancel()
        val app = getApplication<Application>()
        if (!Alarms.completeItem(app, itemId, pending.occurrence)) {
            Toast.makeText(
                app,
                "Could not complete it. Open it again.",
                Toast.LENGTH_LONG,
            ).show()
        }
        reload()
    }

    /** Completes every ticked item: the screen is going away, and
     * its Undo with it. */
    fun completeAll() {
        finishing.keys.toList().forEach { completeNow(it) }
    }

    override fun onCleared() {
        completeAll()
        super.onCleared()
    }

    /** Looks for a newer build; quietly does nothing offline. */
    fun checkForUpdate() {
        val app = getApplication<Application>()
        val installed = PackageInfoCompat.getLongVersionCode(
            app.packageManager.getPackageInfo(app.packageName, 0),
        )
        viewModelScope.launch {
            update = Updates().newerThan(installed.toInt())
            reload()
        }
    }

    /** Downloads and installs the newer build. The app closes when
     * Android replaces it, so ticks still waiting are completed. */
    fun installUpdate() {
        if (updating?.isActive == true) {
            return
        }

        completeAll()
        updating = viewModelScope.launch {
            AppUpdate.run(getApplication())
        }
    }

    fun cancelUpdate() {
        updating?.cancel()
    }

    /**
     * Starts a Google sign-in with [serverUrl]: keeps a new verifier
     * and returns the page to open in the browser, or null (with the
     * reason on the status line) if the address will not do.
     */
    fun startGoogleSignIn(serverUrl: String): String? {
        val verifier = PhoneSignIn.newVerifier()
        return try {
            val page = NudgeClient(serverUrl, "")
                .signInPage(PhoneSignIn.challengeOf(verifier))
            settings.signInVerifier = verifier
            settings.signInServer = serverUrl.trim()
            page
        } catch (e: SyncFailure) {
            settings.lastError = e.message ?: "The server address will not do."
            reload()
            null
        }
    }

    /** The page sent back a code: trade it for a token, keep both
     * and sync. A code for another sign-in than the one under way
     * (an earlier tab, or none) is ignored. */
    fun finishGoogleSignIn(code: String, challenge: String) {
        val verifier = settings.signInVerifier
        val server = settings.signInServer
        if (verifier.isEmpty()
            || server.isEmpty()
            || PhoneSignIn.challengeOf(verifier) != challenge
        ) {
            return
        }

        // One try per verifier, whatever comes of it.
        settings.signInVerifier = ""
        // Ticks are for the server they were made on.
        completeAll()
        _state.value = read(syncing = true)
        viewModelScope.launch {
            try {
                // Sent only to the server it was made for, compared
                // as NudgeClient reads an address.
                val earlier = settings.token.takeIf {
                    settings.serverUrl.trim().trimEnd('/') ==
                        server.trim().trimEnd('/')
                }
                val token = NudgeClient(server, "").signIn(
                    code,
                    verifier,
                    device = Build.MODEL,
                    replaces = earlier,
                )
                Syncer.changeServer(getApplication(), server, token)
                Syncer.run(getApplication())
            } catch (e: SyncFailure) {
                settings.lastError = e.message ?: "The sign-in did not work."
            } catch (e: IOException) {
                // Signed in, and kept; the next sync tries again.
                settings.lastError =
                    "The phone could not save its reminders (${e.message})."
            } finally {
                _state.value = read(syncing = false)
            }
        }
    }

    /** A new server or token starts the copy over, then syncs. */
    fun saveSettings(serverUrl: String, token: String) {
        // Ticks are for the server they were made on.
        completeAll()
        _state.value = read(syncing = true)
        viewModelScope.launch {
            try {
                Syncer.changeServer(getApplication(), serverUrl, token)
                Syncer.run(getApplication())
            } finally {
                _state.value = read(syncing = false)
            }
        }
    }

    private fun read(syncing: Boolean): MainState {
        val shown = shownCopy()
        return MainState(
            copy = shown?.copy,
            serverUrl = settings.serverUrl,
            hasToken = settings.token.isNotBlank(),
            lastSyncAt = settings.lastSyncAt,
            lastError = settings.lastError,
            syncing = syncing,
            completing = shown?.hidden.orEmpty(),
            exactAlarms = Alarms.canScheduleExact(getApplication()),
            notifications = Alarms.notificationsEnabled(getApplication()),
            update = update,
            firings = shownFirings(),
            finishing = finishing.keys.toSet(),
            refused = Refusals(getApplication()).load(),
            onIcon = Shortcuts.projects(getApplication()),
        )
    }

    /** A file the phone cannot read shows no Missed rows rather
     * than stopping the screen. */
    private fun shownFirings(): FiringBook =
        try {
            Alarms.firings(getApplication()).load()
        } catch (e: IOException) {
            FiringBook()
        }

    /**
     * The copy to show, with the changes made here on top. A copy
     * the phone cannot read shows nothing rather than stopping the
     * screen; the next sync reports why.
     */
    private fun shownCopy(): Overlaid? =
        try {
            Alarms.overlaid(getApplication())
        } catch (e: IOException) {
            null
        }

    private class Finishing(
        val occurrence: String?,
        val job: Job,
        val tick: Long,
    )

    private companion object {
        /** Longer than the Undo bar shows, which completes it on
         * going; this only covers a bar that never went. */
        const val UNDO_MS = 10_000L
        const val SAVE_FAILED = "The phone could not save the new item."
    }
}
