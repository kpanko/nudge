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
)

@Serializable
private data class Queue(val completes: List<PendingComplete> = emptyList())

class CompleteQueue(private val file: File) {
    fun load(): List<PendingComplete> {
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

    fun add(complete: PendingComplete) {
        if (load().none { it.itemId == complete.itemId }) {
            save(load() + complete)
        }
    }

    fun remove(key: String) {
        save(load().filter { it.key != key })
    }

    fun itemIds(): Set<String> = load().map { it.itemId }.toSet()

    private fun save(completes: List<PendingComplete>) {
        val temp = File(file.parentFile, file.name + ".new")
        temp.writeText(NudgeJson.encodeToString(Queue.serializer(), Queue(completes)))
        if (!temp.renameTo(file)) {
            temp.delete()
            throw IOException("Could not replace ${file.name}")
        }
    }
}
