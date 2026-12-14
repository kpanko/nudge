package nudge.android

import android.app.Application
import java.io.IOException

class NudgeApp : Application() {
    override fun onCreate() {
        super.onCreate()
        SyncWorker.schedule(this)
        try {
            Alarms.refresh(this)
            if (Alarms.completes(this).load().isNotEmpty()) {
                CompleteWorker.sendSoon(this)
            }
            if (Alarms.deliveries(this).load().isNotEmpty()) {
                DeliveryWorker.sendSoon(this)
            }
        } catch (e: IOException) {
            // The app still opens; the status line says why.
            Settings(this).lastError =
                "The phone could not save its reminders (${e.message})."
        }
    }
}
