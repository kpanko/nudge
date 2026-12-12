package nudge.android

import java.io.File
import java.io.IOException
import java.util.UUID
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException

/**
 * A completion made on the phone, waiting to reach the server. The
 * key goes as the Idempotency-Key, so sending it twice completes the
 * item once. [occurrence] is the occurrence of a repeating item the
 * notification was for, so that a late send cannot complete the next.
 */
@Serializable
data class PendingComplete(
    val itemId: String,
    val occurrence: String?,
    val key: String = UUID.randomUUID().toString(),
    /** The server address it was made for; another server never
     * gets it. */
    val server: String = "",
)

@Serializable
private data class Queue(val completes: List<PendingComplete> = emptyList())

/**
 * The completions waiting to be sent, in one file. A queue is for
 * one [server]: it adds for that server and reads only its entries,
 * and keeps those of any other server untouched. Every change reads
 * and writes the file under one lock, whichever queue makes it.
 */
class CompleteQueue(private val file: File, private val server: String) {
    /** This server's completions, oldest first. */
    fun load(): List<PendingComplete> =
        synchronized(lock) { all().filter { it.server == server } }

    fun add(complete: PendingComplete) = synchronized(lock) {
        val all = all()
        val mine = all.filter { it.server == server }
        if (mine.none { it.itemId == complete.itemId }) {
            save(all + complete.copy(server = server))
        }
    }

    fun remove(key: String) = synchronized(lock) {
        save(all().filter { it.key != key })
    }

    fun itemIds(): Set<String> = load().map { it.itemId }.toSet()

    private fun all(): List<PendingComplete> {
        if (!file.exists()) {
            return emptyList()
        }

        return try {
            NudgeJson.decodeFromString(Queue.serializer(), file.readText())
                .completes
        } catch (e: SerializationException) {
            emptyList()
        } catch (e: IllegalArgumentException) {
            emptyList()
        }
    }

    private fun save(completes: List<PendingComplete>) {
        val temp = File(file.parentFile, file.name + ".new")
        temp.writeText(NudgeJson.encodeToString(Queue.serializer(), Queue(completes)))
        if (!temp.renameTo(file)) {
            temp.delete()
            throw IOException("Could not replace ${file.name}")
        }
    }

    private companion object {
        val lock = Any()
    }
}
