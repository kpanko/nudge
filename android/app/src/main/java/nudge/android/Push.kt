package nudge.android

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.google.android.gms.tasks.Tasks
import com.google.firebase.FirebaseApp
import com.google.firebase.FirebaseOptions
import com.google.firebase.messaging.FirebaseMessaging
import com.google.firebase.messaging.FirebaseMessagingService
import com.google.firebase.messaging.RemoteMessage
import java.security.MessageDigest
import java.util.concurrent.ExecutionException
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.serialization.SerializationException
import kotlinx.serialization.Serializable

/** What GET /api/push/config answers: the values of the Firebase
 * project's google-services.json that start Firebase on the phone.
 * They come from the server so the public repository holds none. */
@Serializable
data class PushConfig(
    val projectId: String,
    val applicationId: String,
    val apiKey: String,
    val senderId: String,
)

/**
 * Pushes from the server through Firebase Cloud Messaging. The
 * server sends a data push after every change ("sync") and when a
 * reminder is 5 minutes overdue with nothing heard from the phone
 * ("remind"); either way the phone syncs, which sets the alarms
 * again and shows whatever is due. Without a push setup on the
 * server, nothing here runs and the phone syncs every 15 minutes
 * as before.
 */
object Push {
    /** Starts Firebase with the saved settings, if there are any
     * and it is not started yet. Settings that change while it runs
     * apply from the next start of the app. */
    fun start(context: Context) {
        val config = saved(context) ?: return
        if (FirebaseApp.getApps(context).isNotEmpty()) {
            return
        }

        FirebaseApp.initializeApp(
            context,
            FirebaseOptions.Builder()
                .setProjectId(config.projectId)
                .setApplicationId(config.applicationId)
                .setApiKey(config.apiKey)
                .setGcmSenderId(config.senderId)
                .build(),
        )
    }

    fun saved(context: Context): PushConfig? {
        val text = Settings(context).pushConfig
        if (text.isBlank()) {
            return null
        }

        return try {
            NudgeJson.decodeFromString(PushConfig.serializer(), text)
        } catch (e: SerializationException) {
            null
        } catch (e: IllegalArgumentException) {
            null
        }
    }

    fun save(context: Context, config: PushConfig?) {
        Settings(context).pushConfig = if (config == null) {
            ""
        } else {
            NudgeJson.encodeToString(PushConfig.serializer(), config)
        }
    }

    /** Names one server and API token, without keeping the token. */
    fun connectionKey(signIn: SignIn): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(
            "${signIn.serverUrl}\n${signIn.token}".toByteArray(),
        )
        return digest.joinToString("") { "%02x".format(it) }
    }

    /** Names a push token left with one server under one API
     * token, so it is sent again when any of the three changes. */
    fun registrationKey(signIn: SignIn, pushToken: String): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(
            "${signIn.serverUrl}\n${signIn.token}\n$pushToken".toByteArray(),
        )
        return digest.joinToString("") { "%02x".format(it) }
    }
}

/**
 * Asks the server for its push settings, starts Firebase with them,
 * and leaves the phone's push token with the server when it is new.
 * Runs when the app starts, after a new sign-in, and when Firebase
 * hands out a new token.
 */
class PushWorker(
    context: Context,
    params: WorkerParameters,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val context = applicationContext
        val settings = Settings(context)
        if (!settings.isSetUp) {
            return Result.success()
        }

        val signIn = Syncer.signIn(context)
        val client = NudgeClient(signIn.serverUrl, signIn.token)
        return try {
            val config = client.pushConfig()
            Push.save(context, config)
            val connection = Push.connectionKey(signIn)
            settings.pushCheckedFor = connection
            if (config == null) {
                return Result.success()
            }

            Push.start(context)
            val known = settings.pushToken
            val token = Tasks.await(
                FirebaseMessaging.getInstance().token,
                30,
                TimeUnit.SECONDS,
            )
            // Unless onNewToken saved a newer one meanwhile.
            if (settings.pushToken == known) {
                settings.pushToken = token
            }
            val key = Push.registrationKey(signIn, token)
            if (settings.pushRegistered != key) {
                client.registerPush(token)
                settings.pushRegistered = key
            }
            Result.success()
        } catch (e: SyncFailure) {
            Result.retry()
        } catch (e: ExecutionException) {
            Result.retry()
        } catch (e: TimeoutException) {
            Result.retry()
        } catch (e: IllegalStateException) {
            // Firebase not started: settings it cannot use.
            Result.retry()
        }
    }

    companion object {
        private const val NAME = "push-setup"

        /** At the start of the app: unless a setup is waiting. */
        fun setUpOnce(context: Context) = enqueue(context, ExistingWorkPolicy.KEEP)

        /** After a new sign-in or push token: after any setup
         * running now. */
        fun setUpAgain(context: Context) =
            enqueue(context, ExistingWorkPolicy.APPEND_OR_REPLACE)

        private fun enqueue(context: Context, policy: ExistingWorkPolicy) {
            val request = OneTimeWorkRequestBuilder<PushWorker>()
                .setConstraints(
                    Constraints.Builder()
                        .setRequiredNetworkType(NetworkType.CONNECTED)
                        .build(),
                )
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 1, TimeUnit.MINUTES)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(NAME, policy, request)
        }
    }
}

/**
 * Takes the server's pushes. A push is high priority, which lets
 * the app run for a few seconds even in Doze: it syncs right here,
 * and if that does not finish in time, leaves the sync to
 * WorkManager and sets the alarms from the copy it has, which
 * shows a reminder that is due.
 */
class NudgeMessagingService : FirebaseMessagingService() {
    override fun onMessageReceived(message: RemoteMessage) {
        val context = applicationContext
        Settings(context).lastPushAt = System.currentTimeMillis()
        // The coroutine timeout ends a wait for another sync; the
        // deadline cuts the server's call short, which a coroutine
        // timeout cannot, counting the time spent waiting.
        val deadline = System.currentTimeMillis() + SYNC_WITHIN_MS
        val synced = runBlocking {
            withTimeoutOrNull(SYNC_WITHIN_MS) { Syncer.run(context, deadline) }
        }
        if (synced != true) {
            SyncWorker.syncSoon(context)
            try {
                Alarms.refresh(context)
            } catch (e: java.io.IOException) {
                // The next sync tries again.
            }
        }
    }

    override fun onNewToken(token: String) {
        // Health shows push unregistered until this one is sent.
        Settings(applicationContext).pushToken = token
        PushWorker.setUpAgain(applicationContext)
    }

    companion object {
        /** Android gives a high-priority push about 20 seconds. */
        const val SYNC_WITHIN_MS = 15_000L
    }
}
