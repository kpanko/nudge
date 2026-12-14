package nudge.android

import java.io.File
import java.io.IOException
import java.time.Instant
import java.util.UUID
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException

/** What happened to one firing on this phone, as the server's
 * delivery log names it. */
enum class DeliveryKind(val wire: String) {
    Scheduled("scheduled"),
    Fired("fired"),
    Shown("shown"),
    Blocked("blocked"),
    Completed("completed"),
    Snoozed("snoozed"),
    Swiped("swiped"),
    Rescheduled("rescheduled"),
}

/**
 * One entry of the delivery log, waiting to reach the server
 * (POST /api/deliveries). The id is made here, so an entry sent
 * twice is kept once.
 */
@Serializable
data class DeliveryEntry(
    val id: String,
    val itemId: String,
    val reminderId: String,
    val fireAt: String,
    val kind: String,
    val at: String,
    val until: String? = null,
    /** The server address it was made for; another server never
     * gets it. */
    val server: String = "",
) {
    companion object {
        fun of(
            firing: Firing,
            kind: DeliveryKind,
            atMs: Long,
            untilMs: Long? = null,
        ) = DeliveryEntry(
            id = UUID.randomUUID().toString(),
            itemId = firing.itemId,
            reminderId = firing.reminderId,
            fireAt = firing.fireAt
                ?: Instant.ofEpochMilli(firing.fireAtMs).toString(),
            kind = kind.wire,
            at = Instant.ofEpochMilli(atMs).toString(),
            until = untilMs?.let { Instant.ofEpochMilli(it).toString() },
        )
    }
}

@Serializable
private data class Entries(val deliveries: List<DeliveryEntry> = emptyList())

/**
 * The delivery log entries waiting to be sent, in one file, kept
 * per server as [CompleteQueue] keeps completions. At most [MAX]
 * are kept; past that the oldest go, so a phone that never reaches
 * the server cannot fill its storage.
 */
class DeliveryQueue(private val file: File, private val server: String) {
    /** This server's entries, oldest first. */
    fun load(): List<DeliveryEntry> =
        synchronized(lock) { all().filter { it.server == server } }

    fun add(entries: List<DeliveryEntry>) = synchronized(lock) {
        if (entries.isNotEmpty()) {
            save((all() + entries.map { it.copy(server = server) }).takeLast(MAX))
        }
    }

    fun remove(ids: Set<String>) = synchronized(lock) {
        save(all().filter { it.id !in ids })
    }

    private fun all(): List<DeliveryEntry> {
        if (!file.exists()) {
            return emptyList()
        }

        return try {
            NudgeJson.decodeFromString(Entries.serializer(), file.readText())
                .deliveries
        } catch (e: SerializationException) {
            emptyList()
        } catch (e: IllegalArgumentException) {
            emptyList()
        }
    }

    private fun save(entries: List<DeliveryEntry>) {
        val temp = File(file.parentFile, file.name + ".new")
        temp.writeText(NudgeJson.encodeToString(Entries.serializer(), Entries(entries)))
        if (!temp.renameTo(file)) {
            temp.delete()
            throw IOException("Could not replace ${file.name}")
        }
    }

    companion object {
        /** The most entries kept waiting. */
        const val MAX = 2000

        /** The most sent in one request, as the server allows. */
        const val BATCH = 500

        private val lock = Any()
    }
}
