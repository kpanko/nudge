package nudge.android

import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerializationException
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.OkHttpClient
import okhttp3.Request

/** Why a sync did not happen, in words for the status line. */
class SyncFailure(message: String) : Exception(message)

/** Talks to the Nudge server with an API token. */
class NudgeClient(
    private val serverUrl: String,
    private val token: String,
    private val http: OkHttpClient = defaultHttp,
) {
    /** GET /api/sync, everything if [after] is null. */
    suspend fun sync(after: Long?): SyncView = withContext(Dispatchers.IO) {
        val base = serverUrl.trimEnd('/').toHttpUrlOrNull()
            ?: throw SyncFailure("The server address is not a web address.")
        val url = base.newBuilder()
            .addPathSegments("api/sync")
            .apply { if (after != null) addQueryParameter("after", "$after") }
            .build()
        val request = Request.Builder()
            .url(url)
            .header("Authorization", "Bearer $token")
            .header("Accept", "application/json")
            .build()
        try {
            http.newCall(request).execute().use { response ->
                when {
                    response.code == 401 -> throw SyncFailure(
                        "The server refused the API token.",
                    )

                    !response.isSuccessful -> throw SyncFailure(
                        "The server answered ${response.code}.",
                    )
                }

                val body = response.body?.string()
                    ?: throw SyncFailure("The server sent nothing.")
                NudgeJson.decodeFromString(SyncView.serializer(), body)
            }
        } catch (e: IOException) {
            throw SyncFailure("No connection to the server (${e.message}).")
        } catch (e: SerializationException) {
            throw SyncFailure("The server's answer could not be read.")
        }
    }

    companion object {
        val defaultHttp: OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(20, TimeUnit.SECONDS)
            .readTimeout(60, TimeUnit.SECONDS)
            .build()
    }
}
