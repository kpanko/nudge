package nudge.android

import android.app.Application

class NudgeApp : Application() {
    override fun onCreate() {
        super.onCreate()
        SyncWorker.schedule(this)
        Alarms.refresh(this)
        if (Alarms.completes(this).load().isNotEmpty()) {
            CompleteWorker.sendSoon(this)
        }
    }
}
