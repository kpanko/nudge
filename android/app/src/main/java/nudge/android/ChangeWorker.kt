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
import java.time.LocalDate
import java.time.ZoneId
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update

/**
 * Sends the changes made on the phone, in the order made, as soon as
 * there is a network, then syncs. One that fails for now waits for
 * the next try, with those after it; one the server refuses for good
 * is dropped and listed in [Refusals], with a notification, and the
 * sync then shows what the server has. One the
 * server takes stays in the queue, marked sent, until the sync after
 * it is saved (see [Syncer]), so the copy never shows the item as it
 * was in between.
 */
class ChangeWorker(
    context: Context,
    params: WorkerParameters,
) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val settings = Settings(applicationContext)
        if (!settings.isSetUp) {
            return Result.failure()
        }

        // One reading of server and token for both, so a server
        // changed meanwhile never gets another server's changes.
        val signIn = Syncer.signIn(applicationContext)
        val queue = Alarms.changes(applicationContext, signIn.serverUrl)
        val client = NudgeClient(signIn.serverUrl, signIn.token)
        // The server places a completion or skip by its day, in the
        // owner's zone; the copy keeps the zone.
        val zone = runCatching { Syncer.store(applicationContext).load()?.timeZone }
            .getOrNull()
            ?.let { zoneOf(it) }
            ?: ZoneId.systemDefault()
        val titles = titles()
        // One word per item: changes after a refused one for the
        // same item are mostly refused for the same reason.
        val refusedItems = mutableSetOf<String>()
        val waiting = queue.load().filter { !it.sent }
        val dropped = mutableSetOf<String>()
        for (pending in waiting) {
            if (pending.key in dropped) {
                continue
            }

            // One just made waits here for its Undo to go.
            if (!Undo.claim(applicationContext, signIn.serverUrl, pending)) {
                continue
            }

            try {
                val outcome = send(client, pending)
                answered(pending.key, outcome)
                if (outcome == ChangeOutcome.Done) {
                    // Read as the answer comes, so a send just after
                    // midnight keeps the day the server took it.
                    queue.markSent(pending.key, LocalDate.now(zone))
                    continue
                }

                if (outcome is ChangeOutcome.Refused
                    && refusedItems.add(pending.itemId)
                ) {
                    tell(pending, outcome, titles)
                }
                val resting = Edits.restingOn(pending, waiting)
                resting.firstOrNull()?.let { tell(it, NOT_SENT, titles) }
                dropped += resting.map { it.key }
                queue.remove(listOf(pending.key) + resting.map { it.key })
                // A move refused for good (e.g. no later occurrence):
                // the reminder is listed as missed rather than vanishing.
                if (pending.kind in MOVES) {
                    Alarms.rescheduleRefused(applicationContext, pending.itemId)
                }
                // The alarms were set as if it had been taken; the
                // sync below may fail.
                try {
                    Alarms.refresh(applicationContext)
                } catch (e: IOException) {
                    // The next refresh sets them.
                }
            } catch (e: SyncFailure) {
                settings.lastError = "Change not sent yet: ${e.message}"
                return Result.retry()
            }
        }

        return if (Syncer.run(applicationContext)) Result.success() else Result.retry()
    }

    private suspend fun send(
        client: NudgeClient,
        pending: PendingChange,
    ): ChangeOutcome = when (pending.kind) {
        ChangeRow.COMPLETE -> client.complete(
            PendingComplete(pending.itemId, pending.occurrence, pending.key),
        )

        ChangeRow.CREATE -> pending.json
            ?.let { client.createItem(it, pending.key) }
            ?: UNREADABLE

        ChangeRow.SKIP -> client.reschedule(
            PendingReschedule(pending.itemId, skip = pending.occurrence, key = pending.key),
        )

        ChangeRow.DUE -> client.reschedule(
            PendingReschedule(
                pending.itemId,
                date = pending.date,
                time = pending.time,
                key = pending.key,
                occurrence = pending.occurrence,
            ),
        )

        ChangeRow.EDIT -> pending.json
            ?.let { client.write("PATCH", item(pending), it, pending.key) }
            ?: UNREADABLE

        ChangeRow.CLEAR_DUE ->
            client.write("DELETE", item(pending) + "due", null, pending.key)

        ChangeRow.ADD_CONTEXT, ChangeRow.REMOVE_CONTEXT -> pending.json
            ?.let {
                client.write(
                    if (pending.kind == ChangeRow.ADD_CONTEXT) "PUT" else "DELETE",
                    item(pending) + listOf("contexts", it),
                    null,
                    pending.key,
                )
            }
            ?: UNREADABLE

        ChangeRow.REPEAT -> pending.json
            ?.let { client.write("PUT", item(pending) + "repeat", it, pending.key) }
            ?: UNREADABLE

        ChangeRow.STOP_REPEAT ->
            client.write("DELETE", item(pending) + "repeat", null, pending.key)

        ChangeRow.ADD_REMINDER -> pending.json
            ?.let { client.write("POST", item(pending) + "reminders", it, pending.key) }
            ?: UNREADABLE

        ChangeRow.REMOVE_REMINDER -> pending.json
            ?.let {
                client.write(
                    "DELETE",
                    item(pending) + listOf("reminders", it),
                    null,
                    pending.key,
                )
            }
            ?: UNREADABLE

        ChangeRow.DELETE -> client.write("DELETE", item(pending), null, pending.key)

        ChangeRow.CHECKLIST -> pending.json
            ?.let {
                client.write(
                    "PATCH",
                    listOf("api", "projects", pending.itemId),
                    it,
                    pending.key,
                )
            }
            ?: UNREADABLE

        // A kind from a newer version of the app, after a downgrade.
        else -> ChangeOutcome.Refused(
            "This version of the app does not know this change.",
        )
    }

    private fun item(pending: PendingChange) = listOf("api", "items", pending.itemId)

    /** Every item's title and project's name the phone knows, the server's copy and the
     * changes made here on top; empty if neither can be read. */
    private fun titles(): Map<String, String> {
        val read = { copy: LocalCopy? ->
            copy?.items.orEmpty().associate { it.id to it.title } +
                copy?.projects.orEmpty().associate { it.id to it.name }
        }
        val synced = runCatching { read(Syncer.store(applicationContext).load()) }
        val shown = runCatching { read(Alarms.overlaid(applicationContext)?.copy) }
        return synced.getOrDefault(emptyMap()) + shown.getOrDefault(emptyMap())
    }

    /** Keeps the refusal for the main screen and puts up a
     * notification; a failure to do either does not stop the
     * queue. */
    private fun tell(
        pending: PendingChange,
        outcome: ChangeOutcome.Refused,
        titles: Map<String, String>,
    ) {
        val refusal = Refusal(
            title = Refusals.titleOf(pending, titles),
            what = Refusals.what(pending),
            reason = outcome.reason,
            atMs = System.currentTimeMillis(),
        )
        try {
            val refusals = Refusals(applicationContext)
            refusals.add(refusal)
            Refusals.notify(applicationContext, refusal, refusals.load().size)
        } catch (e: RuntimeException) {
            // Nothing more to do: the sync still shows the server's
            // state.
        }
    }

    companion object {
        /** Changes that move the item's date: one refused for good
         * lists its reminders as missed again. */
        private val MOVES = setOf(ChangeRow.DUE, ChangeRow.SKIP, ChangeRow.CLEAR_DUE)

        /** How many answers [outcomes] keeps. */
        private const val OUTCOMES = 20

        private val _outcomes = MutableStateFlow<Map<String, ChangeOutcome>>(emptyMap())

        /** The server's last answers by change key, for a sheet still
         * open on a change it made; gone with the process. */
        val outcomes: StateFlow<Map<String, ChangeOutcome>> = _outcomes

        private fun answered(key: String, outcome: ChangeOutcome) =
            _outcomes.update { before ->
                (before.toList() + (key to outcome)).takeLast(OUTCOMES).toMap()
            }

        // Not "send-completes", which older versions used:
        // WorkManager keeps the class name with the work, so what they
        // left waiting names a class that is gone, and it fails. Work
        // added under the same name would fail with it.
        private const val NAME = "send-changes"

        private val UNREADABLE =
            ChangeOutcome.Refused("The phone could not read this change.")

        private val NOT_SENT = ChangeOutcome.Refused(
            "Not sent, because the new date it starts from was refused.",
        )

        fun sendSoon(context: Context) {
            val request = OneTimeWorkRequestBuilder<ChangeWorker>()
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
