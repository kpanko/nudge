package nudge.android

import java.io.File
import java.io.IOException
import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException

/**
 * The JSON files that versions before the database kept in the app's
 * files folder. [takeIn] moves what they hold into the database and
 * deletes them, so a completion or reschedule still waiting when the
 * app updates is sent all the same.
 */
object LegacyFiles {
    @Serializable
    private data class Completes(val completes: List<PendingComplete> = emptyList())

    @Serializable
    private data class Reschedules(
        val reschedules: List<PendingReschedule> = emptyList(),
    )

    @Serializable
    private data class Deliveries(val deliveries: List<DeliveryEntry> = emptyList())

    /**
     * Takes in each file that is there, then deletes it. A file is
     * deleted only after the database has its contents; taking the
     * same file in twice (a crash between the two) adds nothing,
     * as the queues leave out or replace what they already have
     * and the copy and the firings are replaced whole. A file that
     * cannot be read is deleted, as the old app would have read it
     * as empty. Throws IOException if a file cannot be read or
     * deleted.
     */
    fun takeIn(dir: File, db: NudgeDb) {
        take(dir, "copy.json", LocalCopy.serializer()) {
            CopyStore(db).save(it)
        }
        take(dir, "firings.json", FiringBook.serializer()) {
            FiringStore(db).save(it)
        }
        take(dir, "completes.json", Completes.serializer()) { file ->
            file.completes.forEach {
                CompleteQueue(db, it.server).add(it)
            }
        }
        take(dir, "reschedules.json", Reschedules.serializer()) { file ->
            io {
                db.runInTransaction {
                    // Those a crash left are taken off first, so that
                    // the file goes in whole and in its order.
                    file.reschedules.map { it.key }.chunked(500).forEach {
                        db.queues().removeChanges(it)
                    }
                    file.reschedules.forEach {
                        RescheduleQueue(db, it.server).add(it)
                    }
                }
            }
        }
        take(dir, "deliveries.json", Deliveries.serializer()) { file ->
            // In the file's order, each with its own server, so the
            // oldest go first if there are more than the queue keeps.
            io {
                db.queues().addDeliveries(
                    file.deliveries.map { DeliveryQueue.row(it, it.server) },
                    DeliveryQueue.MAX,
                )
            }
        }
    }

    private fun <T> take(
        dir: File,
        name: String,
        serializer: KSerializer<T>,
        save: (T) -> Unit,
    ) {
        val file = File(dir, name)
        if (file.exists()) {
            val value = try {
                NudgeJson.decodeFromString(serializer, file.readText())
            } catch (e: SerializationException) {
                null
            } catch (e: IllegalArgumentException) {
                null
            }
            if (value != null) {
                save(value)
            }
            // A file left behind would be taken in again over newer
            // data, so the database is not used until it is gone.
            if (!file.delete()) {
                throw IOException("Could not delete $name")
            }
        }
        File(dir, "$name.new").delete()
    }
}
