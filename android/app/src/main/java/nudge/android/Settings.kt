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

    /** The verifier of a Google sign-in under way, and the server
     * it is with; empty when none is. */
    var signInVerifier: String
        get() = prefs.getString(KEY_SIGN_IN_VERIFIER, "") ?: ""
        set(value) = prefs.edit().putString(KEY_SIGN_IN_VERIFIER, value).apply()

    var signInServer: String
        get() = prefs.getString(KEY_SIGN_IN_SERVER, "") ?: ""
        set(value) = prefs.edit().putString(KEY_SIGN_IN_SERVER, value).apply()

    /** The server's push settings as JSON (see [Push]); empty if
     * it sends none or has not been asked. */
    var pushConfig: String
        get() = prefs.getString(KEY_PUSH_CONFIG, "") ?: ""
        set(value) = prefs.edit().putString(KEY_PUSH_CONFIG, value).apply()

    /** [Push.registrationKey] of the push token last left with the
     * server; empty if none. */
    var pushRegistered: String
        get() = prefs.getString(KEY_PUSH_REGISTERED, "") ?: ""
        set(value) = prefs.edit().putString(KEY_PUSH_REGISTERED, value).apply()

    val isSetUp: Boolean
        get() = serverUrl.isNotBlank() && token.isNotBlank()

    companion object {
        const val DEFAULT_SERVER = "https://nudge-gtd.fly.dev"
        private const val KEY_SERVER = "server_url"
        private const val KEY_TOKEN = "api_token"
        private const val KEY_LAST_SYNC = "last_sync_at"
        private const val KEY_LAST_ERROR = "last_error"
        private const val KEY_SIGN_IN_VERIFIER = "sign_in_verifier"
        private const val KEY_SIGN_IN_SERVER = "sign_in_server"
        private const val KEY_PUSH_CONFIG = "push_config"
        private const val KEY_PUSH_REGISTERED = "push_registered"
    }
}
