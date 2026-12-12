package nudge.android

import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody

/** Why a sync did not happen, in words for the status line. */
class SyncFailure(message: String) : Exception(message)

/** What the server made of a completion sent from the phone. */
enum class CompleteOutcome {
    /** Completed, now or by an earlier send of the same key. */
    Done,

    /** Refused for good (already completed, deleted, not the
     * current occurrence): the server's state stands. */
    Refused,
}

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

    /**
     * POST /api/items/{id}/complete with an idempotency key. A
     * refusal the server will repeat is [CompleteOutcome.Refused];
     * one that may pass later (no connection, token refused, a
     * server error) throws [SyncFailure].
     */
    suspend fun complete(pending: PendingComplete): CompleteOutcome =
        withContext(Dispatchers.IO) {
            val url = base().newBuilder()
                .addPathSegments("api/items")
                .addPathSegment(pending.itemId)
                .addPathSegment("complete")
                .build()
            val body = buildJsonObject {
                if (pending.occurrence != null) {
                    put("occurrence", JsonPrimitive(pending.occurrence))
                }
            }.toString()
            val request = Request.Builder()
                .url(url)
                .header("Authorization", "Bearer $token")
                .header("Idempotency-Key", pending.key)
                .post(body.toRequestBody("application/json".toMediaType()))
                .build()
            try {
                http.newCall(request).execute().use { response ->
                    when (response.code) {
                        in 200..299 -> CompleteOutcome.Done
                        401 -> throw SyncFailure(
                            "The server refused the API token.",
                        )

                        408, 429 -> throw SyncFailure(
                            "The server answered ${response.code}.",
                        )

                        in 400..499 -> CompleteOutcome.Refused
                        else -> throw SyncFailure(
                            "The server answered ${response.code}.",
                        )
                    }
                }
            } catch (e: IOException) {
                throw SyncFailure(
                    "No connection to the server (${e.message}).",
                )
            }
        }

    private fun base(): HttpUrl = serverUrl.trimEnd('/').toHttpUrlOrNull()
        ?: throw SyncFailure("The server address is not a web address.")

    companion object {
        val defaultHttp: OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(20, TimeUnit.SECONDS)
            .readTimeout(60, TimeUnit.SECONDS)
            .build()
    }
}
