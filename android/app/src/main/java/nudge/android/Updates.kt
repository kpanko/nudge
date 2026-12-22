package nudge.android

import java.io.IOException
import java.io.OutputStream
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import okhttp3.OkHttpClient
import okhttp3.Request

/** What the latest build from main says about itself. */
@Serializable
data class LatestBuild(
    val versionCode: Int,
    val versionName: String,
)

/**
 * Finds out whether a newer build of the app is published. Each
 * signed build from main replaces the files of one GitHub release,
 * so the addresses below never change.
 */
class Updates(
    private val latestUrl: String = LATEST_URL,
    private val http: OkHttpClient = NudgeClient.defaultHttp,
    private val apkUrl: String = APK_URL,
) {
    /** The newer build, or null if there is none or it cannot be
     * found out now. */
    suspend fun newerThan(versionCode: Int): LatestBuild? =
        withContext(Dispatchers.IO) {
            val request = Request.Builder()
                .url(latestUrl)
                .header("Accept", "application/json")
                .build()
            try {
                http.newCall(request).execute().use { response ->
                    val body = response.body?.string()
                    if (!response.isSuccessful || body == null) {
                        return@withContext null
                    }

                    newer(
                        NudgeJson.decodeFromString(LatestBuild.serializer(), body),
                        versionCode,
                    )
                }
            } catch (e: IOException) {
                null
            } catch (e: SerializationException) {
                null
            } catch (e: IllegalArgumentException) {
                null
            }
        }

    /**
     * Writes the newest build to [out], telling [progress] the bytes
     * so far and in all (-1 if the server does not say). Stops at
     * once when cancelled.
     */
    suspend fun download(
        out: OutputStream,
        progress: (Long, Long) -> Unit,
    ) = withContext(Dispatchers.IO) {
        val call = http.newCall(Request.Builder().url(apkUrl).build())
        // A read waiting on the network ends only when the call does.
        // Unconfined: it waits at once, and is not held up by a busy
        // dispatcher.
        val stop = launch(Dispatchers.Unconfined) {
            try {
                awaitCancellation()
            } finally {
                call.cancel()
            }
        }
        try {
            // Cancelled before the watcher began, it never will.
            ensureActive()
            call.execute().use { response ->
                val body = response.body
                if (!response.isSuccessful || body == null) {
                    throw IOException("the server answered ${response.code}")
                }

                val total = body.contentLength()
                val from = body.byteStream()
                val buffer = ByteArray(BUFFER)
                var done = 0L
                while (true) {
                    val read = from.read(buffer)
                    if (read < 0) {
                        break
                    }

                    out.write(buffer, 0, read)
                    done += read
                    ensureActive()
                    progress(done, total)
                }
            }
        } catch (e: IOException) {
            // Cancelled, rather than failed.
            ensureActive()
            throw e
        } finally {
            stop.cancel()
        }
    }

    companion object {
        private const val BUFFER = 64 * 1024

        private const val RELEASE =
            "https://github.com/kpanko/nudge/releases/download/android-latest"

        const val LATEST_URL = "$RELEASE/latest.json"

        /** Installed from inside the app ([AppUpdate]), or opened in
         * the browser if that fails. */
        const val APK_URL = "$RELEASE/nudge.apk"

        fun newer(latest: LatestBuild, versionCode: Int): LatestBuild? =
            latest.takeIf { it.versionCode > versionCode }
    }
}
