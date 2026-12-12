package nudge.android

import android.app.Application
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
)

class MainModel(app: Application) : AndroidViewModel(app) {
    private val settings = Settings(app)
    private val store = Syncer.store(app)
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
    )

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
