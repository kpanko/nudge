package nudge.android

import android.app.Application

class NudgeApp : Application() {
    override fun onCreate() {
        super.onCreate()
        SyncWorker.schedule(this)
    }
}
