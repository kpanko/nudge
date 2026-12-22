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

    /** [Push.connectionKey] of the server and token whose push
     * settings were last read; empty if none. For the Health page. */
    var pushCheckedFor: String
        get() = prefs.getString(KEY_PUSH_CHECKED_FOR, "") ?: ""
        set(value) = prefs.edit().putString(KEY_PUSH_CHECKED_FOR, value).apply()

    /** The newest push token Firebase handed out; empty if none
     * yet. The Health page checks [pushRegistered] against it. */
    var pushToken: String
        get() = synchronized(PUSH_TOKEN_LOCK) {
            prefs.getString(KEY_PUSH_TOKEN, "") ?: ""
        }
        set(value) = synchronized(PUSH_TOKEN_LOCK) {
            prefs.edit().putString(KEY_PUSH_TOKEN, value).apply()
        }

    /** Saves [token] as the push token unless it changed from
     * [known] meanwhile, as one step against [pushToken]'s setter. */
    fun replacePushToken(known: String, token: String) =
        synchronized(PUSH_TOKEN_LOCK) {
            if ((prefs.getString(KEY_PUSH_TOKEN, "") ?: "") == known) {
                prefs.edit().putString(KEY_PUSH_TOKEN, token).apply()
            }
        }

    /** When a push last arrived, and an alarm last went off, in
     * epoch milliseconds; 0 if never. For the Health page. */
    var lastPushAt: Long
        get() = prefs.getLong(KEY_LAST_PUSH, 0)
        set(value) = prefs.edit().putLong(KEY_LAST_PUSH, value).apply()

    var lastFiredAt: Long
        get() = prefs.getLong(KEY_LAST_FIRED, 0)
        set(value) = prefs.edit().putLong(KEY_LAST_FIRED, value).apply()

    /** The Health page's test alarm: when it was set for, and when
     * it went off; 0 if not. */
    var testAlarmFor: Long
        get() = prefs.getLong(KEY_TEST_FOR, 0)
        set(value) = prefs.edit().putLong(KEY_TEST_FOR, value).apply()

    var testAlarmFiredAt: Long
        get() = prefs.getLong(KEY_TEST_FIRED, 0)
        set(value) = prefs.edit().putLong(KEY_TEST_FIRED, value).apply()

    /** The owner's day of the last full sync answer, "2026-12-19";
     * empty if none yet. */
    var lastFullSyncDay: String
        get() = prefs.getString(KEY_LAST_FULL_DAY, "") ?: ""
        set(value) = prefs.edit().putString(KEY_LAST_FULL_DAY, value).apply()

    /** The app's version code at the last full sync answer; 0 if
     * none yet. */
    var lastFullSyncBuild: Long
        get() = prefs.getLong(KEY_LAST_FULL_BUILD, 0)
        set(value) = prefs.edit().putLong(KEY_LAST_FULL_BUILD, value).apply()

    /** The install session of an update handed to Android and not
     * refused; 0 if none. The new version clears it. Written at
     * once, as the update ends this process. */
    var updateSession: Int
        get() = prefs.getInt(KEY_UPDATE_SESSION, 0)
        set(value) {
            prefs.edit().putInt(KEY_UPDATE_SESSION, value).commit()
        }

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
        private const val KEY_LAST_PUSH = "last_push_at"
        private const val KEY_PUSH_CHECKED_FOR = "push_checked_for"
        private const val KEY_PUSH_TOKEN = "push_token"
        private val PUSH_TOKEN_LOCK = Any()
        private const val KEY_LAST_FIRED = "last_fired_at"
        private const val KEY_LAST_FULL_DAY = "last_full_sync_day"
        private const val KEY_LAST_FULL_BUILD = "last_full_sync_build"
        private const val KEY_UPDATE_SESSION = "update_session"
        private const val KEY_TEST_FOR = "test_alarm_for"
        private const val KEY_TEST_FIRED = "test_alarm_fired_at"
    }
}
