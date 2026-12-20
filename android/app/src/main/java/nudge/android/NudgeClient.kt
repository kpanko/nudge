package nudge.android

import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response

/** What POST /phone/token answers. */
@kotlinx.serialization.Serializable
data class SignedIn(val token: String, val name: String)

/** Why a sync did not happen, in words for the status line. */
class SyncFailure(message: String) : Exception(message)

/** What the server made of a change sent from the phone. */
sealed interface CompleteOutcome {
    /** Done, now or by an earlier send of the same key. */
    data object Done : CompleteOutcome

    /** Refused for good (already completed, deleted, not the
     * current occurrence): the server's state stands. [reason] is
     * the server's own words, or its status code. */
    data class Refused(val reason: String) : CompleteOutcome
}

/**
 * The server's answer when an idempotency key was used before with
 * another body. It keeps a key only for a write it made, so the
 * change was made: by this app before an update changed how it
 * words that change.
 */
private const val KEY_USED = 422

/** Talks to the Nudge server with an API token. */
class NudgeClient(
    private val serverUrl: String,
    private val token: String,
    private val http: OkHttpClient = defaultHttp,
) {
    /** GET /api/sync, everything if [after] is null. */
    suspend fun sync(
        after: Long?,
        check: Long? = null,
    ): SyncView = withContext(Dispatchers.IO) {
        val url = base().newBuilder()
            .addPathSegments("api/sync")
            .apply { if (after != null) addQueryParameter("after", "$after") }
            .apply {
                if (after != null && check != null) {
                    addQueryParameter("check", "$check")
                }
            }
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
                .header("Authorization", "Bearer ${checkedToken()}")
                .header("Idempotency-Key", pending.key)
                .post(body.toRequestBody("application/json".toMediaType()))
                .build()
            try {
                http.newCall(request).execute().use { response ->
                    when (response.code) {
                        in 200..299, KEY_USED -> CompleteOutcome.Done
                        401 -> throw SyncFailure(
                            "The server refused the API token.",
                        )

                        408, 429 -> throw SyncFailure(
                            "The server answered ${response.code}.",
                        )

                        in 400..499 -> refused(response)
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

    /**
     * PUT /api/items/{id}/due, or POST /api/items/{id}/skip for the
     * next occurrence, with an idempotency key: moves the item,
     * keeping a repeating item's rule. Answers as [complete] does.
     */
    suspend fun reschedule(pending: PendingReschedule): CompleteOutcome =
        withContext(Dispatchers.IO) {
            val skip = pending.skip
            val url = base().newBuilder()
                .addPathSegments("api/items")
                .addPathSegment(pending.itemId)
                .addPathSegment(if (skip != null) "skip" else "due")
                .build()
            val body = buildJsonObject {
                if (skip != null) {
                    put("occurrence", JsonPrimitive(skip))
                } else {
                    put("date", JsonPrimitive(pending.date))
                    if (pending.time != null) {
                        put("time", JsonPrimitive(pending.time))
                    }
                    // The occurrence moved, so a move made for one
                    // completed elsewhere meanwhile is refused.
                    if (pending.occurrence != null) {
                        put("occurrence", JsonPrimitive(pending.occurrence))
                    }
                }
            }.toString()
            val json = body.toRequestBody("application/json".toMediaType())
            val request = Request.Builder()
                .url(url)
                .header("Authorization", "Bearer ${checkedToken()}")
                .header("Idempotency-Key", pending.key)
                .method(if (skip != null) "POST" else "PUT", json)
                .build()
            try {
                http.newCall(request).execute().use { response ->
                    when (response.code) {
                        in 200..299, KEY_USED -> CompleteOutcome.Done
                        401, 408, 429 -> throw SyncFailure(
                            "The server answered ${response.code}.",
                        )

                        in 400..499 -> refused(response)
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

    /**
     * POST /api/items with [json], a new item that names its own id,
     * with an idempotency key. Answers as [complete] does; a 409 (an
     * item has that id) is a refusal for good.
     */
    suspend fun createItem(json: String, key: String): CompleteOutcome =
        write("POST", listOf("api", "items"), json, key)

    /**
     * Any write the change queue sends: [method] on [path] (its
     * segments), with [json] as the body if given and an idempotency
     * key. Answers as [complete] does.
     */
    suspend fun write(
        method: String,
        path: List<String>,
        json: String?,
        key: String,
    ): CompleteOutcome = withContext(Dispatchers.IO) {
        val url = base().newBuilder()
            .apply { path.forEach { addPathSegment(it) } }
            .build()
        // OkHttp wants a body for PUT, POST and PATCH: an empty one.
        val body = json?.toRequestBody("application/json".toMediaType())
            ?: if (method == "DELETE") null else ByteArray(0).toRequestBody()
        val request = Request.Builder()
            .url(url)
            .header("Authorization", "Bearer ${checkedToken()}")
            .header("Idempotency-Key", key)
            .method(method, body)
            .build()
        try {
            http.newCall(request).execute().use { response ->
                when (response.code) {
                    in 200..299, KEY_USED -> CompleteOutcome.Done
                    401, 408, 429 -> throw SyncFailure(
                        "The server answered ${response.code}.",
                    )

                    in 400..499 -> refused(response)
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

    /** A refusal for good, with the reason the server gave: its
     * problem's detail, else its first field error, else its
     * title. */
    private fun refused(response: Response): CompleteOutcome.Refused {
        val problem = try {
            response.body?.string()
                ?.let { NudgeJson.parseToJsonElement(it) as? JsonObject }
        } catch (e: IOException) {
            null
        } catch (e: SerializationException) {
            null
        }
        val firstError = (problem?.get("errors") as? JsonObject)
            ?.values
            ?.firstNotNullOfOrNull { (it as? JsonArray)?.firstOrNull() }
        val said = listOf(problem?.get("detail"), firstError, problem?.get("title"))
            .firstNotNullOfOrNull {
                (it as? JsonPrimitive)?.contentOrNull?.takeIf(String::isNotBlank)
            }
        return CompleteOutcome.Refused(
            said ?: "The server answered ${response.code}.",
        )
    }

    /**
     * POST /api/deliveries: entries of the delivery log. One the
     * server refuses for good is taken as sent, so the queue moves
     * on; one that may pass later throws [SyncFailure].
     */
    suspend fun deliveries(entries: List<DeliveryEntry>): Unit =
        withContext(Dispatchers.IO) {
            val url = base().newBuilder()
                .addPathSegments("api/deliveries")
                .build()
            val body = buildJsonObject {
                put(
                    "deliveries",
                    JsonArray(
                        entries.map { entry ->
                            buildJsonObject {
                                put("id", JsonPrimitive(entry.id))
                                put("itemId", JsonPrimitive(entry.itemId))
                                put("reminderId", JsonPrimitive(entry.reminderId))
                                put("fireAt", JsonPrimitive(entry.fireAt))
                                put("kind", JsonPrimitive(entry.kind))
                                put("at", JsonPrimitive(entry.at))
                                if (entry.until != null) {
                                    put("until", JsonPrimitive(entry.until))
                                }
                            }
                        },
                    ),
                )
            }.toString()
            val request = Request.Builder()
                .url(url)
                .header("Authorization", "Bearer ${checkedToken()}")
                .post(body.toRequestBody("application/json".toMediaType()))
                .build()
            try {
                http.newCall(request).execute().use { response ->
                    when (response.code) {
                        in 200..299 -> Unit
                        401, 408, 429 -> throw SyncFailure(
                            "The server answered ${response.code}.",
                        )

                        in 400..499 -> Unit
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

    /**
     * GET /api/push/config: the values to start Firebase with, or
     * null if the server does not send pushes (404).
     */
    suspend fun pushConfig(): PushConfig? = withContext(Dispatchers.IO) {
        val request = Request.Builder()
            .url(base().newBuilder().addPathSegments("api/push/config").build())
            .header("Authorization", "Bearer ${checkedToken()}")
            .header("Accept", "application/json")
            .build()
        try {
            http.newCall(request).execute().use { response ->
                when {
                    response.code == 404 -> null
                    !response.isSuccessful -> throw SyncFailure(
                        "The server answered ${response.code}.",
                    )

                    else -> NudgeJson.decodeFromString(
                        PushConfig.serializer(),
                        response.body?.string()
                            ?: throw SyncFailure("The server sent nothing."),
                    )
                }
            }
        } catch (e: IOException) {
            throw SyncFailure("No connection to the server (${e.message}).")
        } catch (e: SerializationException) {
            throw SyncFailure("The server's answer could not be read.")
        }
    }

    /** POST /api/push/devices: leaves this phone's push token. */
    suspend fun registerPush(pushToken: String): Unit =
        withContext(Dispatchers.IO) {
            val body = buildJsonObject {
                put("token", JsonPrimitive(pushToken))
            }.toString()
            val request = Request.Builder()
                .url(base().newBuilder().addPathSegments("api/push/devices").build())
                .header("Authorization", "Bearer ${checkedToken()}")
                .post(body.toRequestBody("application/json".toMediaType()))
                .build()
            try {
                http.newCall(request).execute().use { response ->
                    if (!response.isSuccessful) {
                        throw SyncFailure(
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

    /**
     * Trades the one-time code from the server's sign-in page, and
     * the verifier behind its challenge, for an API token of this
     * phone's own (POST /phone/token). Needs no token. [device] names
     * the phone on the server's Phones page; [replaces] is the token
     * this phone signed in with before, if any, which the server signs
     * out, so that other phones stay signed in and this one keeps one.
     */
    suspend fun signIn(
        code: String,
        verifier: String,
        device: String? = null,
        replaces: String? = null,
    ): String =
        withContext(Dispatchers.IO) {
            val url = base().newBuilder()
                .addPathSegments("phone/token")
                .build()
            val body = buildJsonObject {
                put("code", JsonPrimitive(code))
                put("verifier", JsonPrimitive(verifier))
                if (!device.isNullOrBlank()) {
                    put("device", JsonPrimitive(device))
                }
                if (!replaces.isNullOrBlank()) {
                    put("replaces", JsonPrimitive(replaces))
                }
            }.toString()
            val request = Request.Builder()
                .url(url)
                .header("Accept", "application/json")
                .post(body.toRequestBody("application/json".toMediaType()))
                .build()
            try {
                http.newCall(request).execute().use { response ->
                    if (!response.isSuccessful) {
                        throw SyncFailure(
                            "The sign-in did not work. Try again.",
                        )
                    }

                    val text = response.body?.string()
                        ?: throw SyncFailure("The server sent nothing.")
                    NudgeJson.decodeFromString(SignedIn.serializer(), text)
                        .token
                }
            } catch (e: IOException) {
                throw SyncFailure("No connection to the server (${e.message}).")
            } catch (e: SerializationException) {
                throw SyncFailure("The server's answer could not be read.")
            }
        }

    /** The page that signs this phone in with Google, for a
     * challenge from [PhoneSignIn.challengeOf]. */
    fun signInPage(challenge: String): String =
        base().newBuilder()
            .addPathSegments("phone/signin")
            .addQueryParameter("challenge", challenge)
            .build()
            .toString()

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
