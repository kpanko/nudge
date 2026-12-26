package nudge.android

import android.content.Context
import android.os.SystemClock
import java.io.IOException
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow

/** Something done that the lists offer to undo, in their bar. */
data class UndoOffer(
    val text: String,
    /** One of the change's keys in the queue. */
    val key: String,
    /** When the bar goes, by [SystemClock.elapsedRealtime]: kept
     * here, so that turning the phone does not start it again. */
    val untilMs: Long,
)

/** What there was of an item before a change to it. */
class Before(
    val itemId: String,
    val rows: List<ChangeRow>,
    val firings: List<Firing>,
)

/**
 * Undo for what is done on a reminder, in an item's menu and in the
 * editor. The change is queued and shown at once as ever, but
 * [CompleteWorker] holds it back for [HOLD_MS], or until the offer to
 * undo it goes. Undo then takes it off the queue, and the server
 * never hears of it, so it works with no signal and cannot be
 * refused. The holds are kept in memory: if the process dies the
 * change and its delivery entries, both saved, are simply sent.
 */
object Undo {
    /** How long a change waits for its Undo. The bar and the
     * notification that offer it go before this. */
    const val HOLD_MS = 12_000L

    /** How much sooner the lists' bar goes than the hold. */
    private const val MARGIN_MS = 2_000L

    /** One change that can still be undone. */
    class Step(
        val before: Before,
        /** The item's rows in the queue once it was made. */
        val after: Set<String>,
        /** The ids of its entries in the delivery queue, which
         * wait there until it can no longer be undone. */
        val entries: Set<String>,
        @Volatile var untilMs: Long,
        /** The server it was made for. */
        val server: String = "",
    ) {
        /** Firings snoozed or swiped since: an answer of its own,
         * which Undo leaves as it is. */
        val answered = mutableSetOf<String>()

        /** The rows it added. */
        val keys: Set<String> = after - before.rows.map { it.key }.toSet()

        /** The rows it took the place of. */
        val replaced: List<ChangeRow> = before.rows.filter { it.key !in after }

        /** Whether the item has been changed again since, by its
         * rows in the queue [now]. */
        fun changedSince(now: Set<String>): Boolean = (now - after).isNotEmpty()
    }

    // Only the latest change of an item can be undone. Guarded by
    // [Alarms.lock].
    private val steps = mutableMapOf<String, Step>()

    /** What the lists are to offer next. */
    val offer = MutableStateFlow<UndoOffer?>(null)

    /** The item as it is, before a change; under [Alarms.lock]. */
    @Throws(IOException::class)
    fun before(context: Context, itemId: String) = Before(
        itemId,
        Alarms.changes(context).rowsOf(itemId),
        Alarms.firings(context).load().firings.filter { it.itemId == itemId },
    )

    /** Holds the change just queued; under [Alarms.lock]. */
    fun hold(context: Context, before: Before, entries: List<DeliveryEntry> = emptyList()) {
        steps.remove(before.itemId)?.let { release(context, it) }
        val server = Settings(context).serverUrl
        val after = try {
            Alarms.changes(context, server).rowsOf(before.itemId).map { it.key }.toSet()
        } catch (e: IOException) {
            // It is queued, but cannot be undone.
            Alarms.report(context, entries)
            return
        }
        // Saved now, for the server it was done on; [DeliveryWorker]
        // leaves them until the hold ends.
        val saved = try {
            Alarms.deliveries(context, server).add(entries)
            entries.map { it.id }.toSet()
        } catch (e: IOException) {
            emptySet()
        }
        steps[before.itemId] = Step(
            before,
            after,
            saved,
            SystemClock.elapsedRealtime() + HOLD_MS,
            server,
        )
    }

    /** The key to undo the latest change of [itemId] by. */
    fun keyOf(itemId: String): String? = synchronized(Alarms.lock) {
        steps[itemId]?.keys?.firstOrNull()
    }

    /** Offers in the lists to undo the latest change of [itemId];
     * false if it can't be. An offer it takes the place of is gone. */
    fun offerNext(text: String, itemId: String): Boolean = synchronized(Alarms.lock) {
        val step = steps[itemId]
        val key = step?.keys?.firstOrNull() ?: return false
        offer.value?.let { if (it.key != key) settle(it.key) }
        offer.value = UndoOffer(text, key, step.untilMs - MARGIN_MS)
        true
    }

    /** The reminder [firing] was snoozed or swiped; under
     * [Alarms.lock]. */
    fun answered(firing: Firing) {
        steps[firing.itemId]?.answered?.add(firing.key)
    }

    /** The delivery entries that may yet be undone; under
     * [Alarms.lock]. */
    fun heldEntries(): Set<String> {
        val now = SystemClock.elapsedRealtime()
        return steps.values.filter { it.untilMs > now }.flatMap { it.entries }.toSet()
    }

    /** [step], taken off, stands: its entries can be sent. */
    fun release(context: Context, step: Step) {
        if (step.entries.isNotEmpty()) {
            DeliveryWorker.sendSoon(context)
        }
    }

    /** The step that added [key], taken off; under [Alarms.lock]. */
    fun take(key: String): Step? {
        val step = steps.values.find { key in it.keys } ?: return null
        steps.remove(step.before.itemId)
        return step
    }

    /** The offer to undo it is gone: it may be sent now. */
    fun settle(key: String) = synchronized(Alarms.lock) {
        steps.values.find { key in it.keys }?.untilMs = 0
    }

    /** Every offer is gone with the screen. */
    fun settleOffer() {
        offer.value?.let { settle(it.key) }
        offer.value = null
    }

    /**
     * Waits until the item's latest change can no longer be undone:
     * undoing it may bring back an earlier one, to be sent before
     * [change]. False if [change] is not to be sent now: it was
     * undone, or one before it came back, which [Alarms.undo] sends.
     */
    suspend fun claim(context: Context, server: String, change: PendingChange): Boolean {
        while (true) {
            val left = synchronized(Alarms.lock) {
                val step = steps[change.itemId]?.takeIf { it.server == server }
                val left = step
                    ?.let { it.untilMs - SystemClock.elapsedRealtime() }
                    ?: 0
                if (left <= 0) {
                    if (step != null) {
                        steps.remove(change.itemId)
                        release(context, step)
                    }
                    return Alarms.changes(context, server).isNext(change)
                }
                left
            }
            // A short nap: it may be settled or undone meanwhile.
            delay(minOf(left, NAP_MS))
        }
    }

    private const val NAP_MS = 250L
}
