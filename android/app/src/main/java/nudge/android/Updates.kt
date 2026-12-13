package nudge.android

import java.io.IOException
import kotlinx.coroutines.Dispatchers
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

    companion object {
        private const val RELEASE =
            "https://github.com/kpanko/nudge/releases/download/android-latest"

        const val LATEST_URL = "$RELEASE/latest.json"

        /** Opened in the browser, which downloads it; tapping the
         * download installs it over this one. */
        const val APK_URL = "$RELEASE/nudge.apk"

        fun newer(latest: LatestBuild, versionCode: Int): LatestBuild? =
            latest.takeIf { it.versionCode > versionCode }
    }
}
