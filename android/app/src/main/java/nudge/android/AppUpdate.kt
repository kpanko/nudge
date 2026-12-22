package nudge.android

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Build
import androidx.core.content.IntentCompat
import java.io.IOException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.withContext

/** Where an update of the app stands. */
sealed interface UpdateStep {
    /** None is under way. */
    data object Idle : UpdateStep

    /** [percent] is null while the size is not known. */
    data class Downloading(val percent: Int?) : UpdateStep

    /** Handed to Android, which closes the app to replace it. */
    data object Installing : UpdateStep

    /** Android wants the owner's yes; [prompt] opens its question. */
    data class Confirm(val prompt: Intent) : UpdateStep

    data class Failed(val reason: String) : UpdateStep
}

/**
 * Updates the app from inside it: downloads the published build into
 * one of Android's install sessions and commits it. An app updating
 * itself need not ask the owner on Android 12 and later; before that,
 * or when Android wants to ask anyway, its question is shown. Android
 * itself refuses a build signed with another key, or an older one.
 */
object AppUpdate {
    private const val CHANNEL_ID = "updates"
    private const val NOTIFICATION_ID = 0x5eee
    private const val NO_SESSION = 0

    private val _step = MutableStateFlow<UpdateStep>(UpdateStep.Idle)
    val step: StateFlow<UpdateStep> = _step

    /** Whether the owner lets Nudge install apps (a switch in the
     * system settings, asked for once). */
    fun allowed(context: Context): Boolean =
        context.packageManager.canRequestPackageInstalls()

    /** Downloads the newest build and hands it to Android. Returns
     * once it is handed over; [result] says what came of it. */
    suspend fun run(context: Context, updates: Updates = Updates()) {
        val settings = Settings(context)
        settings.updateSession = NO_SESSION
        _step.value = UpdateStep.Downloading(null)
        try {
            withContext(Dispatchers.IO) { install(context, updates) }
        } catch (e: CancellationException) {
            // Once Android has it, it is installed all the same.
            if (settings.updateSession == NO_SESSION) {
                _step.value = UpdateStep.Idle
            }
            throw e
        } catch (e: IOException) {
            _step.value = UpdateStep.Failed(
                "The update could not be downloaded (${e.message}).",
            )
        } catch (e: SecurityException) {
            _step.value = UpdateStep.Failed(
                "Android did not allow the update (${e.message}).",
            )
        } catch (e: IllegalStateException) {
            _step.value = UpdateStep.Failed(
                "Android did not take the update (${e.message}).",
            )
        }
    }

    private suspend fun install(context: Context, updates: Updates) {
        val installer = context.packageManager.packageInstaller
        // Left by an update that was stopped halfway.
        installer.mySessions.forEach {
            try {
                installer.abandonSession(it.sessionId)
            } catch (e: SecurityException) {
                // Gone meanwhile.
            }
        }

        val params = PackageInstaller.SessionParams(
            PackageInstaller.SessionParams.MODE_FULL_INSTALL,
        )
        params.setAppPackageName(context.packageName)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            params.setRequireUserAction(
                PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED,
            )
        }

        val id = installer.createSession(params)
        var handedOver = false
        try {
            installer.openSession(id).use { session ->
                session.openWrite("nudge.apk", 0, -1).use { out ->
                    updates.download(out) { done, total ->
                        _step.value =
                            UpdateStep.Downloading(percent(done, total))
                    }
                    session.fsync(out)
                }
                currentCoroutineContext().ensureActive()
                // Before the commit: this process may not outlive it.
                Settings(context).updateSession = id
                _step.value = UpdateStep.Installing
                session.commit(answerTo(context, id).intentSender)
                handedOver = true
            }
        } finally {
            if (!handedOver) {
                Settings(context).updateSession = NO_SESSION
                try {
                    installer.abandonSession(id)
                } catch (e: SecurityException) {
                    // Gone already.
                }
            }
        }
    }

    /** Mutable, as Android writes its answer into the intent; it
     * names this app's own receiver, which is not exported. */
    private fun answerTo(context: Context, id: Int): PendingIntent =
        PendingIntent.getBroadcast(
            context,
            id,
            Intent(context, UpdateReceiver::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                    PendingIntent.FLAG_MUTABLE
                } else {
                    0
                },
        )

    /** Android's answer about the session last committed, maybe by
     * an earlier process; answers about others are old. */
    fun result(context: Context, intent: Intent) {
        val id = intent.getIntExtra(PackageInstaller.EXTRA_SESSION_ID, NO_SESSION)
        val settings = Settings(context)
        if (id == NO_SESSION || id != settings.updateSession) {
            return
        }

        val status = intent.getIntExtra(
            PackageInstaller.EXTRA_STATUS,
            PackageInstaller.STATUS_FAILURE,
        )
        if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            val prompt = IntentCompat.getParcelableExtra(
                intent,
                Intent.EXTRA_INTENT,
                Intent::class.java,
            )
            if (prompt != null) {
                _step.value = UpdateStep.Confirm(prompt)
                return
            }
        }

        if (status == PackageInstaller.STATUS_SUCCESS) {
            // [replaced] clears the session.
            _step.value = UpdateStep.Idle
        } else {
            settings.updateSession = NO_SESSION
            _step.value = UpdateStep.Failed(
                failure(
                    status,
                    intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE),
                ),
            )
        }
    }

    /** Lets the update bar take over again: Android's question is
     * on the screen, or the owner closed the progress. */
    fun settle() {
        _step.value = UpdateStep.Idle
    }

    /** The owner did not let Nudge install apps. */
    fun notAllowed() {
        _step.value = UpdateStep.Failed("Nudge is not allowed to install apps.")
    }

    fun percent(done: Long, total: Long): Int? =
        if (total > 0) (done * 100 / total).toInt().coerceIn(0, 100) else null

    /** Why Android did not install it, for the owner. */
    fun failure(status: Int, message: String?): String = when (status) {
        PackageInstaller.STATUS_FAILURE_ABORTED ->
            "The update was cancelled."
        PackageInstaller.STATUS_FAILURE_BLOCKED ->
            "The phone blocked the update."
        PackageInstaller.STATUS_FAILURE_STORAGE ->
            "There is not enough free space for the update."
        else ->
            "The update did not install" +
                (message?.let { " ($it)" } ?: "") + "."
    }

    /**
     * The new version runs for the first time. Android does not let
     * an app open itself from there, so if the owner started the
     * update in the app, which closed on them, a notification says
     * it is done and opens it.
     */
    fun replaced(context: Context) {
        val settings = Settings(context)
        if (settings.updateSession == NO_SESSION) {
            return
        }

        settings.updateSession = NO_SESSION
        val notifications = context.getSystemService(NotificationManager::class.java)
        val channel = NotificationChannel(
            CHANNEL_ID,
            "App updates",
            NotificationManager.IMPORTANCE_DEFAULT,
        )
        channel.description = "Says when an update of Nudge is installed"
        notifications.createNotificationChannel(channel)

        val version = context.packageManager
            .getPackageInfo(context.packageName, 0).versionName
        val open = PendingIntent.getActivity(
            context,
            NOTIFICATION_ID,
            Intent(context, MainActivity::class.java)
                .addFlags(
                    Intent.FLAG_ACTIVITY_SINGLE_TOP or
                        Intent.FLAG_ACTIVITY_CLEAR_TOP,
                ),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        notifications.notify(
            NOTIFICATION_ID,
            Notification.Builder(context, CHANNEL_ID)
                .setSmallIcon(android.R.drawable.stat_sys_download_done)
                .setContentTitle("Nudge is updated")
                .setContentText("Version $version. Tap to open.")
                .setAutoCancel(true)
                .setContentIntent(open)
                .build(),
        )
    }

    /** The app is open, so it need not say it can be. */
    fun cancelNotification(context: Context) {
        context.getSystemService(NotificationManager::class.java)
            .cancel(NOTIFICATION_ID)
    }
}

/** Android's answers about the update. Not exported: only the
 * pending intent [AppUpdate] gives Android reaches it. */
class UpdateReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        AppUpdate.result(context, intent)
    }
}
