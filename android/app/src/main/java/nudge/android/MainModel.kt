package nudge.android

import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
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
)

class MainModel(app: Application) : AndroidViewModel(app) {
    private val settings = Settings(app)
    private val store = Syncer.store(app)
    private val _state = MutableStateFlow(read(syncing = false))
    val state: StateFlow<MainState> = _state

    fun syncNow() {
        if (_state.value.syncing) {
            return
        }

        _state.value = read(syncing = true)
        viewModelScope.launch {
            Syncer.run(getApplication())
            _state.value = read(syncing = false)
        }
    }

    /** A new server or token starts the copy over. */
    fun saveSettings(serverUrl: String, token: String) {
        val changed = serverUrl.trim() != settings.serverUrl
            || (token.isNotBlank() && token.trim() != settings.token)
        settings.serverUrl = serverUrl
        if (token.isNotBlank()) {
            settings.token = token
        }

        if (changed) {
            store.clear()
            settings.lastSyncAt = 0
        }

        syncNow()
    }

    private fun read(syncing: Boolean): MainState = MainState(
        copy = store.load(),
        serverUrl = settings.serverUrl,
        hasToken = settings.token.isNotBlank(),
        lastSyncAt = settings.lastSyncAt,
        lastError = settings.lastError,
        syncing = syncing,
    )
}
