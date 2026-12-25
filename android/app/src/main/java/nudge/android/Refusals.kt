package nudge.android

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import java.time.LocalDate
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.builtins.ListSerializer

/** A change made on the phone that the server refused for good. */
@Serializable
data class Refusal(
    /** The item's title, or empty if the phone no longer knew it. */
    val title: String,
    /** What the change was, as "Move to Mon 22 Dec". */
    val what: String,
    /** Why, in the server's words. */
    val reason: String,
    val atMs: Long,
)

/**
 * The changes the server refused, kept until the owner dismisses
 * them, so that none is dropped without a word. The newest
 * [MAX] are kept.
 */
class Refusals(context: Context) {
    private val prefs = context.getSharedPreferences(
        "nudge",
        Context.MODE_PRIVATE,
    )

    fun load(): List<Refusal> = synchronized(LOCK) { read() }

    fun add(refusal: Refusal) = synchronized(LOCK) {
        write((read() + refusal).takeLast(MAX))
    }

    /** Takes off the refusals the owner was shown, keeping any that
     * came since. */
    fun remove(shown: Collection<Refusal>) = synchronized(LOCK) {
        write(read() - shown.toSet())
    }

    /** Forgets them all: a new server or token starts over. */
    fun clear() = synchronized(LOCK) { write(emptyList()) }

    private fun write(all: List<Refusal>) {
        prefs.edit()
            .putString(KEY, NudgeJson.encodeToString(LIST, all))
            .commit()
        _changed.value += 1
    }

    private fun read(): List<Refusal> {
        val text = prefs.getString(KEY, "").orEmpty()
        if (text.isEmpty()) {
            return emptyList()
        }

        return try {
            NudgeJson.decodeFromString(LIST, text)
        } catch (e: SerializationException) {
            emptyList()
        } catch (e: IllegalArgumentException) {
            emptyList()
        }
    }

    companion object {
        const val MAX = 20
        private const val KEY = "refused_changes"
        private val LIST = ListSerializer(Refusal.serializer())
        private val LOCK = Any()
        private val _changed = MutableStateFlow(0L)

        /** Counts changes to the list, so an open screen shows a
         * refusal at once, whether or not a sync follows. */
        val changed: StateFlow<Long> = _changed

        private const val CHANNEL_ID = "refused"
        private const val NOTIFICATION_ID = 0x5eed

        /** What [change] was, in words for the owner. */
        fun what(change: PendingChange): String = when (change.kind) {
            ChangeRow.COMPLETE -> "Complete"
            ChangeRow.SKIP -> "Skip to the next date"
            ChangeRow.DUE -> change.date
                ?.let { runCatching { LocalDate.parse(it) }.getOrNull() }
                ?.let { "Move to " + Words.day(it) }
                ?: "Move"
            ChangeRow.CLEAR_DUE -> "Remove the date"
            ChangeRow.CREATE -> "Add"
            ChangeRow.EDIT -> "Edit"
            ChangeRow.ADD_CONTEXT -> "Add a context"
            ChangeRow.REMOVE_CONTEXT -> "Remove a context"
            ChangeRow.REPEAT -> "Change how it repeats"
            ChangeRow.STOP_REPEAT -> "Stop repeating"
            ChangeRow.ADD_REMINDER -> "Add a reminder"
            ChangeRow.REMOVE_REMINDER -> "Remove a reminder"
            ChangeRow.DELETE -> "Delete"
            ChangeRow.CHECKLIST -> "Change the checklist setting"
            else -> "Change"
        }

        /** The title of the item [change] is for: from [titles], or
         * for a new item from its own body. */
        fun titleOf(change: PendingChange, titles: Map<String, String>): String =
            titles[change.itemId]
                ?: change.json
                    ?.takeIf { change.kind == ChangeRow.CREATE }
                    ?.let {
                        runCatching {
                            NudgeJson.decodeFromString(NewItem.serializer(), it).title
                        }.getOrNull()
                    }
                ?: ""

        /** Puts up one notification for the newest refusal; tapping
         * it opens the app, where the list shows. */
        fun notify(context: Context, refusal: Refusal, count: Int) {
            val notifications = context.getSystemService(NotificationManager::class.java)
            if (notifications.getNotificationChannel(CHANNEL_ID) == null) {
                val channel = NotificationChannel(
                    CHANNEL_ID,
                    "Changes not saved",
                    NotificationManager.IMPORTANCE_DEFAULT,
                )
                channel.description =
                    "Changes made on the phone that the server refused"
                notifications.createNotificationChannel(channel)
            }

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
            val title = if (count > 1) {
                "$count changes not saved"
            } else {
                "Change not saved"
            }
            // On a locked screen, only that a change was not saved.
            val public = Notification.Builder(context, CHANNEL_ID)
                .setSmallIcon(android.R.drawable.stat_notify_error)
                .setContentTitle(title)
                .build()
            val notification = Notification.Builder(context, CHANNEL_ID)
                .setSmallIcon(android.R.drawable.stat_notify_error)
                .setContentTitle(title)
                .setContentText(line(refusal))
                .setStyle(Notification.BigTextStyle().bigText(line(refusal)))
                .setVisibility(Notification.VISIBILITY_PRIVATE)
                .setPublicVersion(public)
                .setAutoCancel(true)
                .setContentIntent(open)
                .build()
            notifications.notify(NOTIFICATION_ID, notification)
        }

        fun cancelNotification(context: Context) {
            context.getSystemService(NotificationManager::class.java)
                .cancel(NOTIFICATION_ID)
        }

        /** One line for [refusal]: "Put out the bins: Complete. Why." */
        fun line(refusal: Refusal): String {
            val head = if (refusal.title.isEmpty()) {
                refusal.what
            } else {
                "${refusal.title}: ${refusal.what}"
            }
            return "$head. ${refusal.reason}"
        }
    }
}
