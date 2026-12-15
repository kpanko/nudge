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
 * Sends the completions and reschedules made on the phone in the
 * order they were made, as soon as there is a network, then syncs:
 * a repeating item skipped and then completed for its next
 * occurrence with no signal reaches the server in that order, so the
 * server's occurrence check passes. One that fails for now waits for
 * the next try; one the server refuses for good is dropped, and the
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
        val reschedules = Alarms.reschedules(applicationContext, signIn.serverUrl)
        // With no sync running, so each sync's answer either has a
        // send or comes after it (see Syncer.whileNoSync).
        val failed = Syncer.whileNoSync {
            sendAll(client, queue, reschedules)
        }
        if (failed != null) {
            settings.lastError = failed
            return Result.retry()
        }

        Syncer.run(applicationContext)
        return Result.success()
    }

    /** Sends them in order; on the first that fails for now, stops
     * and says why. */
    private suspend fun sendAll(
        client: NudgeClient,
        queue: CompleteQueue,
        reschedules: RescheduleQueue,
    ): String? {
        for (pending in inOrder(queue.load(), reschedules.load())) {
            try {
                when (pending) {
                    is PendingComplete -> {
                        client.complete(pending)
                        Alarms.sent(queue, pending.key)
                    }

                    is PendingReschedule -> send(client, reschedules, pending)
                }
            } catch (e: SyncFailure) {
                val what = if (pending is PendingComplete) "Completion" else "Reschedule"
                return "$what not sent yet: ${e.message}"
            }
        }
        return null
    }

    private suspend fun send(
        client: NudgeClient,
        reschedules: RescheduleQueue,
        pending: PendingReschedule,
    ) {
        val outcome = client.reschedule(pending)
        // Refused for good (e.g. no later occurrence): the reminder
        // shows in Missed rather than vanishing.
        if (outcome == CompleteOutcome.Refused) {
            reschedules.remove(pending.key)
            Alarms.rescheduleRefused(applicationContext, pending.itemId)
        } else {
            reschedules.markSent(pending.key, System.currentTimeMillis())
        }
    }

    companion object {
        private const val NAME = "send-completes"

        /** Both queues as one, in the order they were made. Stable,
         * so with equal times completions go first, as they did
         * before the times were kept. */
        fun inOrder(
            completes: List<PendingComplete>,
            reschedules: List<PendingReschedule>,
        ): List<Any> = (completes + reschedules).sortedBy {
            when (it) {
                is PendingComplete -> it.queuedAt
                is PendingReschedule -> it.queuedAt
                else -> 0L
            }
        }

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
