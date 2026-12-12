package nudge.android

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/** The alarm, and the notification's actions and swipe. Not
 * exported: only this app's own pending intents reach it. */
class AlarmReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val key = intent.getStringExtra(Alarms.EXTRA_KEY) ?: return
        when (val action = intent.action) {
            Alarms.ACTION_FIRE -> Alarms.fire(context, key)
            null -> Unit
            else -> Alarms.answer(context, action, key)
        }
    }
}

/** Sets the alarms again after a reboot or an update of the app. */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (intent.action) {
            Intent.ACTION_BOOT_COMPLETED,
            Intent.ACTION_MY_PACKAGE_REPLACED,
            "android.intent.action.QUICKBOOT_POWERON",
            -> Alarms.refresh(context)
        }
    }
}
