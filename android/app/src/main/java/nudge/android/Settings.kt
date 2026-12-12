package nudge.android

import android.content.Context

/**
 * The server and API token the app signs in with, and what the last
 * sync came to. Kept in the app's private preferences; the token is
 * one the owner made for this phone and can revoke on the server.
 */
class Settings(context: Context) {
    private val prefs = context.getSharedPreferences(
        "nudge",
        Context.MODE_PRIVATE,
    )

    var serverUrl: String
        get() = prefs.getString(KEY_SERVER, DEFAULT_SERVER) ?: DEFAULT_SERVER
        set(value) = prefs.edit().putString(KEY_SERVER, value.trim()).apply()

    var token: String
        get() = prefs.getString(KEY_TOKEN, "") ?: ""
        set(value) = prefs.edit().putString(KEY_TOKEN, value.trim()).apply()

    /** When the last sync succeeded, in epoch milliseconds; 0 if never. */
    var lastSyncAt: Long
        get() = prefs.getLong(KEY_LAST_SYNC, 0)
        set(value) = prefs.edit().putLong(KEY_LAST_SYNC, value).apply()

    /** Why the last sync failed; empty if it did not. */
    var lastError: String
        get() = prefs.getString(KEY_LAST_ERROR, "") ?: ""
        set(value) = prefs.edit().putString(KEY_LAST_ERROR, value).apply()

    val isSetUp: Boolean
        get() = serverUrl.isNotBlank() && token.isNotBlank()

    companion object {
        const val DEFAULT_SERVER = "https://nudge-gtd.fly.dev"
        private const val KEY_SERVER = "server_url"
        private const val KEY_TOKEN = "api_token"
        private const val KEY_LAST_SYNC = "last_sync_at"
        private const val KEY_LAST_ERROR = "last_error"
    }
}
