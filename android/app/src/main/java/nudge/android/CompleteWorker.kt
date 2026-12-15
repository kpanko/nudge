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
import java.util.concurrent.TimeUnit

/**
 * Sends the completions, then the reschedules, made on the phone,
 * oldest first, as soon as there is a network, then syncs. One that
 * fails for now waits for the next try; one the server refuses for good is dropped, and the
 * sync then shows what the server has.
 */
class CompleteWorker(
    context: Context,
    params: WorkerParameters,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val settings = Settings(applicationContext)
        if (!settings.isSetUp) {
            return Result.failure()
        }

        // One reading of server and token for both, so a server
        // changed meanwhile never gets another server's completions.
        val signIn = Syncer.signIn(applicationContext)
        val queue = Alarms.completes(applicationContext, signIn.serverUrl)
        val client = NudgeClient(signIn.serverUrl, signIn.token)
        for (pending in queue.load()) {
            try {
                client.complete(pending)
                Alarms.sent(queue, pending.key)
            } catch (e: SyncFailure) {
                settings.lastError = "Completion not sent yet: ${e.message}"
                return Result.retry()
            }
        }

        val reschedules = Alarms.reschedules(applicationContext, signIn.serverUrl)
        for (pending in reschedules.load()) {
            try {
                val outcome = client.reschedule(pending)
                // Refused for good (e.g. no later occurrence): the
                // reminder shows in Missed rather than vanishing.
                if (outcome == CompleteOutcome.Refused) {
                    reschedules.remove(pending.key)
                    Alarms.rescheduleRefused(applicationContext, pending.itemId)
                } else {
                    reschedules.markSent(pending.key, System.currentTimeMillis())
                }
            } catch (e: SyncFailure) {
                settings.lastError = "Reschedule not sent yet: ${e.message}"
                return Result.retry()
            }
        }

        Syncer.run(applicationContext)
        return Result.success()
    }

    companion object {
        private const val NAME = "send-completes"

        fun sendSoon(context: Context) {
            val request = OneTimeWorkRequestBuilder<CompleteWorker>()
                .setConstraints(
                    Constraints.Builder()
                        .setRequiredNetworkType(NetworkType.CONNECTED)
                        .build(),
                )
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(
                NAME,
                ExistingWorkPolicy.APPEND_OR_REPLACE,
                request,
            )
        }
    }
}
