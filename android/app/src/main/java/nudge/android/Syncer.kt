package nudge.android

import android.content.Context
import java.io.File
import java.io.IOException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * One sync: asks the server for what changed since the copy's
 * cursor, or for everything, saves the result and sets the alarms
 * from it. Syncs never overlap, and a new server or token waits for
 * a running sync.
 */
data class SignIn(val serverUrl: String, val token: String)

object Syncer {
    private val lock = Mutex()
    private val _finished = MutableStateFlow(0L)

    /** Counts finished syncs, so a screen can show their results. */
    val finished: StateFlow<Long> = _finished

    fun store(context: Context): CopyStore =
        CopyStore(File(context.filesDir, "copy.json"))

    /** True if the copy is now up to date. */
    suspend fun run(context: Context): Boolean = lock.withLock {
        try {
            runLocked(context)
        } finally {
            _finished.value += 1
        }
    }

    /**
     * The server and token, read together while no new ones are
     * being saved, so work that uses both names one server.
     */
    suspend fun signIn(context: Context): SignIn = lock.withLock {
        val settings = Settings(context)
        SignIn(settings.serverUrl, settings.token)
    }

    /**
     * Saves a new server address and token. If either changed, the
     * copy starts over. Waits for a running sync, so its answer from
     * the old server is never kept.
     */
    suspend fun changeServer(
        context: Context,
        serverUrl: String,
        token: String,
    ) = lock.withLock {
        val settings = Settings(context)
        val changed = serverUrl.trim() != settings.serverUrl
            || (token.isNotBlank() && token.trim() != settings.token)
        settings.serverUrl = serverUrl
        if (token.isNotBlank()) {
            settings.token = token
        }

        if (changed) {
            store(context).clear()
            settings.lastSyncAt = 0
            Alarms.refresh(context)
            PushWorker.setUpAgain(context)
        }
    }

    private suspend fun runLocked(context: Context): Boolean {
        val settings = Settings(context)
        if (!settings.isSetUp) {
            settings.lastError = "Set the server and API token first."
            return false
        }

        val store = store(context)
        return try {
            val copy = store.load()
            val answer = NudgeClient(settings.serverUrl, settings.token)
                .sync(copy?.cursor, copy?.cursorCheck)
            store.save(copy?.apply(answer) ?: LocalCopy.of(answer))
            settings.lastSyncAt = System.currentTimeMillis()
            settings.lastError = ""
            Alarms.refresh(context)
            true
        } catch (e: SyncFailure) {
            settings.lastError = e.message ?: "Sync failed."
            false
        } catch (e: IOException) {
            settings.lastError = "The phone could not save the copy " +
                "(${e.message})."
            false
        }
    }
}
