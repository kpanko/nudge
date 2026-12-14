package nudge.android

import android.app.Application
import androidx.core.content.pm.PackageInfoCompat
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import java.io.IOException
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
)

class MainModel(app: Application) : AndroidViewModel(app) {
    private val settings = Settings(app)
    private val store = Syncer.store(app)
    private var update: LatestBuild? = null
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
    }

    /** Reads the files again, for example after a notification
     * action changed them. */
    fun reload() {
        _state.value = read(syncing = _state.value.syncing)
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
        _state.value = read(syncing = true)
        viewModelScope.launch {
            try {
                val token = NudgeClient(server, "").signIn(code, verifier)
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

    private fun read(syncing: Boolean): MainState = MainState(
        copy = shownCopy(),
        serverUrl = settings.serverUrl,
        hasToken = settings.token.isNotBlank(),
        lastSyncAt = settings.lastSyncAt,
        lastError = settings.lastError,
        syncing = syncing,
        completing = completing(),
        exactAlarms = Alarms.canScheduleExact(getApplication()),
        notifications = Alarms.notificationsEnabled(getApplication()),
        update = update,
        firings = shownFirings(),
    )

    /** A file the phone cannot read shows no Missed rows rather
     * than stopping the screen. */
    private fun shownFirings(): FiringBook =
        try {
            Alarms.firings(getApplication()).load()
        } catch (e: IOException) {
            FiringBook()
        }

    /**
     * The copy to show. A file the phone cannot read shows nothing
     * rather than stopping the screen; the next sync reports why.
     */
    private fun shownCopy(): LocalCopy? =
        try {
            store.load()
        } catch (e: IOException) {
            null
        }

    private fun completing(): Set<String> =
        try {
            Alarms.completes(getApplication()).itemIds()
        } catch (e: IOException) {
            emptySet()
        }
}
