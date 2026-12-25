package nudge.android

import android.content.Intent
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.speech.RecognitionService
import android.speech.SpeechRecognizer

/** Test only: hears scripted words. */
class FakeEars : RecognitionService() {
    private val main = Handler(Looper.getMainLooper())

    override fun onStartListening(intent: Intent, listener: Callback) {
        val word = SCRIPT.getOrNull(turn++ % SCRIPT.size)
        android.util.Log.i("FakeEars", "start $word")
        listener.readyForSpeech(Bundle())
        main.postDelayed({
            if (word == null) {
                listener.error(SpeechRecognizer.ERROR_SPEECH_TIMEOUT)
            } else {
                listener.results(Bundle().apply {
                    putStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION, arrayListOf(word))
                })
            }
        }, 1500)
    }

    override fun onCancel(listener: Callback) = main.removeCallbacksAndMessages(null)

    override fun onStopListening(listener: Callback) = Unit

    private companion object {
        val SCRIPT = listOf("milk", "sunday roast", null)
        var turn = 0
    }
}
