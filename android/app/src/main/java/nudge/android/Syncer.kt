package nudge.android

import android.content.Context
import androidx.core.content.pm.PackageInfoCompat
import java.io.IOException
import java.time.LocalDate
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

    /** Margin left after a cut-short call, for what follows it. */
    const val DEADLINE_MARGIN_MS = 1_000L

    /**
     * Whether to ask for the whole copy again: once a day, and once
     * after each update of the app. An older version drops the
     * fields it does not know when it saves an item, and a delta
     * would leave them missing until the item next changes.
     */
    fun needsWhole(
        lastDay: String,
        today: String?,
        lastBuild: Long,
        build: Long,
    ): Boolean = lastDay != today || lastBuild != build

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
            Refusals(context).clear()
            Refusals.cancelNotification(context)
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
        return try {
            val copy = store.load()
            val changes = Alarms.changes(context, settings.serverUrl)
            // Changes the server took before this call: its answer
            // has them, so they come off once it is saved.
            val sent = changes.load().filter { it.sent }.map { it.key }
            // Once a day the copy comes whole: a delta sends only the
            // items that changed, and the next dates of the others
            // cover only so many days from when they were sent. After
            // an update it does too: see [needsWhole].
            val today = copy?.let { LocalDate.now(zoneOf(it.timeZone)).toString() }
            val build = PackageInfoCompat.getLongVersionCode(
                context.packageManager.getPackageInfo(context.packageName, 0),
            )
            val whole = copy == null || needsWhole(
                settings.lastFullSyncDay,
                today,
                settings.lastFullSyncBuild,
                build,
            )
            // Worked out just before the call, after everything else.
            val http = if (deadlineMs == null) {
                NudgeClient.defaultHttp
            } else {
                httpUntil(deadlineMs, System.currentTimeMillis())
                    ?: return false
            }
            val answer = NudgeClient(settings.serverUrl, settings.token, http)
                .sync(
                    if (whole) null else copy?.cursor,
                    if (whole) null else copy?.cursorCheck,
                )
            // In one transaction, so the copy is never read with
            // the answer but without the changes it has, or the
            // other way round.
            val next = copy?.takeUnless { whole }?.apply(answer) ?: LocalCopy.of(answer)
            val db = io { NudgeDb.get(context) }
            io {
                db.runInTransaction {
                    store.save(next)
                    changes.remove(sent)
                }
            }
            if (answer.full) {
                settings.lastFullSyncDay =
                    LocalDate.now(zoneOf(answer.timeZone)).toString()
                settings.lastFullSyncBuild = build
            }
            settings.lastSyncAt = System.currentTimeMillis()
            settings.lastError = ""
            Alarms.refresh(context, answer.answers)
            Shortcuts.refresh(context, next.projects)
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
