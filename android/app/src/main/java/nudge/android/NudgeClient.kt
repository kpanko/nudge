package nudge.android

import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerializationException
import okhttp3.HttpUrl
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
        val url = base().newBuilder()
            .addPathSegments("api/sync")
            .apply { if (after != null) addQueryParameter("after", "$after") }
            .build()
        val request = Request.Builder()
            .url(url)
            .header("Authorization", "Bearer ${checkedToken()}")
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

    /**
     * The server address. Only https carries the token, except to this
     * device itself, which the tests use.
     */
    private fun base(): HttpUrl {
        val base = serverUrl.trim().trimEnd('/').toHttpUrlOrNull()
            ?: throw SyncFailure("The server address is not a web address.")
        if (!base.isHttps && base.host !in loopback) {
            throw SyncFailure("The server address must start with https://.")
        }

        return base
    }

    /** The token, if it can go in a header; OkHttp throws otherwise. */
    private fun checkedToken(): String {
        if (token.any { it < '\u0021' || it > '\u007e' }) {
            throw SyncFailure(
                "The API token has characters a token cannot have.",
            )
        }

        return token
    }

    companion object {
        private val loopback = setOf("localhost", "127.0.0.1", "::1")

        val defaultHttp: OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(20, TimeUnit.SECONDS)
            .readTimeout(60, TimeUnit.SECONDS)
            .build()
    }
}
