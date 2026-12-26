package nudge.android

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import java.io.IOException

/** The alarm, and the notification's actions and swipe. Not
 * exported: only this app's own pending intents reach it. */
class AlarmReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == Health.ACTION_TEST_ALARM) {
            Health.testAlarmWentOff(context)
            return
        }

        val key = intent.getStringExtra(Alarms.EXTRA_KEY) ?: return
        try {
            when (val action = intent.action) {
                Alarms.ACTION_FIRE -> Alarms.fire(context, key)
                Alarms.ACTION_UNDO -> if (!Alarms.undo(context, key)) {
                    Feedback.say(context, Feedback.TOO_LATE)
                }
                null -> Unit
                else -> Alarms.answer(context, action, key)
            }
        } catch (e: IOException) {
            Settings(context).lastError =
                "The phone could not save its reminders (${e.message})."
        }
    }
}

/** Sets the alarms again after a reboot or an update of the app. */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) {
            AppUpdate.replaced(context)
        }

        when (intent.action) {
            Intent.ACTION_BOOT_COMPLETED,
            Intent.ACTION_MY_PACKAGE_REPLACED,
            "android.intent.action.QUICKBOOT_POWERON",
            -> try {
                Alarms.refresh(context)
            } catch (e: IOException) {
                Settings(context).lastError =
                    "The phone could not save its reminders (${e.message})."
            }
        }
    }
}
