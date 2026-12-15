package nudge.android

import android.content.Context
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import okhttp3.OkHttpClient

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
        CopyStore { NudgeDb.get(context) }

    /** True if the copy is now up to date. With [deadlineMs] (epoch
     * milliseconds), a sync that would end after it is not tried or
     * is cut short, waiting for another sync counting too. */
    suspend fun run(
        context: Context,
        deadlineMs: Long? = null,
    ): Boolean = lock.withLock {
        try {
            runLocked(context, deadlineMs)
        } finally {
            _finished.value += 1
        }
    }

    /**
     * Runs [send] with no sync running, so a sync's answer is either
     * from before all of it or after all of it: what was sent before
     * a sync began is in its answer, and nothing is sent while one
     * runs. The clock plays no part.
     */
    suspend fun <T> whileNoSync(send: suspend () -> T): T =
        lock.withLock { send() }

    /** Margin left after a cut-short call, for what follows it. */
    const val DEADLINE_MARGIN_MS = 1_000L

    /**
     * A client whose calls end by [deadlineMs], connect to last byte,
     * or null if too little time is left. OkHttp's call timeout
     * cancels the call, which a coroutine timeout cannot.
     */
    fun httpUntil(deadlineMs: Long, nowMs: Long): OkHttpClient? {
        val left = deadlineMs - nowMs - DEADLINE_MARGIN_MS
        if (left < DEADLINE_MARGIN_MS) {
            return null
        }

        return NudgeClient.defaultHttp.newBuilder()
            .callTimeout(left, TimeUnit.MILLISECONDS)
            .build()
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

    private suspend fun runLocked(
        context: Context,
        deadlineMs: Long?,
    ): Boolean {
        val settings = Settings(context)
        if (!settings.isSetUp) {
            settings.lastError = "Set the server and API token first."
            return false
        }

        val store = store(context)
        // Sent before this began (see whileNoSync), so in the answer.
        val completes = Alarms.completes(context)
        val reschedules = Alarms.reschedules(context)
        return try {
            val sent = completes.sentKeys() to reschedules.sentKeys()
            val copy = store.load()
            // Worked out just before the call, after everything else.
            val http = if (deadlineMs == null) {
                NudgeClient.defaultHttp
            } else {
                httpUntil(deadlineMs, System.currentTimeMillis())
                    ?: return false
            }
            val answer = NudgeClient(settings.serverUrl, settings.token, http)
                .sync(copy?.cursor, copy?.cursorCheck)
            // Together, so the saved copy is never seen with sends it
            // already shows still laid over it.
            io {
                NudgeDb.get(context).runInTransaction {
                    store.save(copy?.apply(answer) ?: LocalCopy.of(answer))
                    sent.first.forEach { completes.remove(it) }
                    sent.second.forEach { reschedules.remove(it) }
                }
            }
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
