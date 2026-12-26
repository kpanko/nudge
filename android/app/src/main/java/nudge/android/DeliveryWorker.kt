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
import java.io.IOException
import java.util.concurrent.TimeUnit

/**
 * Sends the delivery log entries made on the phone, in batches, as
 * soon as there is a network. A batch the server refuses for good
 * is dropped, so one bad entry cannot hold the rest back. Those of
 * a change that can still be undone wait (see [Undo]).
 */
class DeliveryWorker(
    context: Context,
    params: WorkerParameters,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val settings = Settings(applicationContext)
        if (!settings.isSetUp) {
            return Result.failure()
        }

        val signIn = Syncer.signIn(applicationContext)
        val queue = Alarms.deliveries(applicationContext, signIn.serverUrl)
        val client = NudgeClient(signIn.serverUrl, signIn.token)
        // A batch sent but not taken off the queue is sent again,
        // which the server stores once.
        try {
            while (true) {
                val batch = synchronized(Alarms.lock) {
                    val held = Undo.heldEntries()
                    queue.load().filter { it.id !in held }
                }.take(DeliveryQueue.BATCH)
                if (batch.isEmpty()) {
                    return Result.success()
                }

                client.deliveries(batch)
                queue.remove(batch.map { it.id }.toSet())
            }
        } catch (e: SyncFailure) {
            return Result.retry()
        } catch (e: IOException) {
            return Result.retry()
        }
    }

    companion object {
        private const val NAME = "send-deliveries"

        fun sendSoon(context: Context) {
            val request = OneTimeWorkRequestBuilder<DeliveryWorker>()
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
