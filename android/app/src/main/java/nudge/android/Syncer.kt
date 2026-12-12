package nudge.android

import android.content.Context
import java.io.File
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * One sync: asks the server for what changed since the copy's
 * cursor, or for everything, saves the result and sets the alarms
 * from it. Syncs never overlap.
 */
object Syncer {
    private val lock = Mutex()

    fun store(context: Context): CopyStore =
        CopyStore(File(context.filesDir, "copy.json"))

    /** True if the copy is now up to date. */
    suspend fun run(context: Context): Boolean = lock.withLock {
        val settings = Settings(context)
        if (!settings.isSetUp) {
            settings.lastError = "Set the server and API token first."
            return false
        }

        val store = store(context)
        val copy = store.load()
        return try {
            val answer = NudgeClient(settings.serverUrl, settings.token)
                .sync(copy?.cursor)
            store.save(copy?.apply(answer) ?: LocalCopy.of(answer))
            settings.lastSyncAt = System.currentTimeMillis()
            settings.lastError = ""
            Alarms.refresh(context)
            true
        } catch (e: SyncFailure) {
            settings.lastError = e.message ?: "Sync failed."
            false
        }
    }
}
