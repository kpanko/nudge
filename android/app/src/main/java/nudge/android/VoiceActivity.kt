package nudge.android

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import java.io.IOException
import java.util.Locale
import java.util.UUID

/** What the microphone button makes of what it hears. */
object Voice {
    /** The title for [heard], or null if nothing was. The words are
     * taken as they are: no dates or #names are read in them, so
     * "Sunday roast" stays whole. */
    fun title(heard: String?): String? =
        heard?.trim()
            ?.takeIf { it.isNotEmpty() }
            ?.replaceFirstChar { it.titlecase(Locale.getDefault()) }

    /** A next action in the project, as its page's + makes. */
    fun newItem(title: String, projectId: String) = NewItem(
        id = UUID.randomUUID().toString(),
        title = title,
        list = "nextAction",
        projectId = projectId,
    )

    /** What to say when listening ended with [error]. */
    fun ended(error: Int): String = when (error) {
        // Nothing said for a while: how a list normally ends.
        SpeechRecognizer.ERROR_NO_MATCH,
        SpeechRecognizer.ERROR_SPEECH_TIMEOUT,
        -> "Tap the microphone to say more."
        SpeechRecognizer.ERROR_NETWORK,
        SpeechRecognizer.ERROR_NETWORK_TIMEOUT,
        SpeechRecognizer.ERROR_SERVER,
        -> "Speech needs a connection. Tap the microphone to try again."
        SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS -> NO_PERMISSION
        else -> "Could not listen. Tap the microphone to try again."
    }

    const val NO_PERMISSION =
        "Nudge may not use the microphone. Allow it in Android's settings for the app."
}

/**
 * Adds to one project by voice, from a microphone button on the home
 * screen (Shortcuts.pinMicrophone). It listens as soon as it opens;
 * each thing said is one item, saved at once, and then it listens for
 * the next until nothing is said. What was added is listed, and can
 * be taken back if it was misheard.
 */
class VoiceActivity : ComponentActivity() {
    private class Added(val id: String, val title: String)

    private lateinit var project: ProjectView
    private var recognizer: SpeechRecognizer? = null
    private val main = Handler(Looper.getMainLooper())
    private val next = Runnable { listen() }

    /** Listen at the next resume: Android lets an app use the
     * microphone only once it is in front. */
    private var listenOnResume = false

    private var listening by mutableStateOf(false)
    private var hearing by mutableStateOf("")
    private var note by mutableStateOf("")
    private val added = mutableStateListOf<Added>()

    private val askMicrophone = registerForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { allowed ->
        // The answer comes just before the resume.
        if (allowed) {
            listenOnResume = true
        } else {
            note = Voice.NO_PERMISSION
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val id = intent.getStringExtra(EXTRA_PROJECT)
        val copy = try {
            Alarms.overlaid(this)?.copy
        } catch (e: IOException) {
            null
        }
        val found = copy?.projects?.find { it.id == id }
        if (found == null) {
            leave(
                if (copy == null) {
                    "Open Nudge and let it sync first."
                } else {
                    "That project is no longer in Nudge."
                },
            )
            return
        }

        project = found
        if (!SpeechRecognizer.isRecognitionAvailable(this)) {
            leave("This phone has no speech recognition.")
            return
        }

        recognizer = SpeechRecognizer.createSpeechRecognizer(this).also {
            it.setRecognitionListener(Ears())
        }
        listenOnResume = savedInstanceState == null
        if (!listenOnResume) {
            note = Voice.ended(SpeechRecognizer.ERROR_SPEECH_TIMEOUT)
        }
        setContent {
            NudgeTheme {
                Dialog(onDismissRequest = { finish() }) {
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        tonalElevation = 6.dp,
                    ) {
                        Sheet()
                    }
                }
            }
        }
    }

    override fun onResume() {
        super.onResume()
        if (listenOnResume) {
            listenOnResume = false
            start()
        }
    }

    override fun onStop() {
        // Never listens from behind another screen, and does not stay
        // open there: the button's next tap would only bring this one
        // back, not listening.
        stop()
        if (!isChangingConfigurations) {
            finish()
        }
        super.onStop()
    }

    override fun onDestroy() {
        main.removeCallbacks(next)
        recognizer?.destroy()
        super.onDestroy()
    }

    private fun leave(why: String) {
        Toast.makeText(applicationContext, why, Toast.LENGTH_LONG).show()
        finish()
    }

    /** Listens, asking for the microphone first if need be. */
    private fun start() {
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO)
            == PackageManager.PERMISSION_GRANTED
        ) {
            listen()
        } else {
            askMicrophone.launch(Manifest.permission.RECORD_AUDIO)
        }
    }

    private fun listen() {
        hearing = ""
        note = ""
        listening = true
        recognizer?.startListening(
            Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                .putExtra(
                    RecognizerIntent.EXTRA_LANGUAGE_MODEL,
                    RecognizerIntent.LANGUAGE_MODEL_FREE_FORM,
                )
                .putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
                .putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 1),
        )
    }

    private fun stop() {
        main.removeCallbacks(next)
        recognizer?.cancel()
        if (listening) {
            listening = false
            hearing = ""
            note = Voice.ended(SpeechRecognizer.ERROR_SPEECH_TIMEOUT)
        }
    }

    private fun heard(words: String?) {
        // Cancelled meanwhile: what comes late is not wanted.
        if (!listening) {
            return
        }

        hearing = ""
        val title = Voice.title(words)
        if (title == null) {
            listening = false
            note = Voice.ended(SpeechRecognizer.ERROR_NO_MATCH)
            return
        }

        val id = Alarms.addItem(this, Voice.newItem(title, project.id))
        if (id == null) {
            listening = false
            note = "Could not save \"$title\". Tap the microphone to try again."
            return
        }

        added.add(0, Added(id, title))
        // The recognizer refuses a start from inside its own answer.
        main.postDelayed(next, AGAIN_MS)
    }

    private fun takeBack(item: Added) {
        if (Alarms.deleteItem(this, item.id)) {
            added.remove(item)
        } else {
            note = "Could not remove \"${item.title}\"."
        }
    }

    private inner class Ears : RecognitionListener {
        override fun onResults(results: Bundle?) = heard(words(results))

        override fun onPartialResults(partialResults: Bundle?) {
            if (listening) {
                hearing = words(partialResults).orEmpty()
            }
        }

        override fun onError(error: Int) {
            if (listening) {
                listening = false
                hearing = ""
                note = Voice.ended(error)
            }
        }

        override fun onReadyForSpeech(params: Bundle?) = Unit
        override fun onBeginningOfSpeech() = Unit
        override fun onRmsChanged(rmsdB: Float) = Unit
        override fun onBufferReceived(buffer: ByteArray?) = Unit
        override fun onEndOfSpeech() = Unit
        override fun onEvent(eventType: Int, params: Bundle?) = Unit

        private fun words(results: Bundle?): String? = results
            ?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)
            ?.firstOrNull()
    }

    @Composable
    private fun Sheet() {
        Column(
            Modifier.fillMaxWidth().padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            Text(
                "Add to ${project.name}",
                style = MaterialTheme.typography.titleLarge,
                modifier = Modifier.fillMaxWidth(),
            )
            FilledIconButton(
                onClick = { if (listening) stop() else start() },
                modifier = Modifier.size(72.dp),
                // Solid only while it listens.
                colors = if (listening) {
                    IconButtonDefaults.filledIconButtonColors()
                } else {
                    IconButtonDefaults.filledTonalIconButtonColors()
                },
            ) {
                Icon(
                    painterResource(R.drawable.ic_mic),
                    contentDescription = if (listening) "Stop listening" else "Listen",
                    modifier = Modifier.size(36.dp),
                )
            }
            Text(
                when {
                    !listening -> note
                    hearing.isNotEmpty() -> hearing
                    added.isEmpty() -> "Say one item, like \"milk\""
                    else -> "Say the next item"
                },
                style = MaterialTheme.typography.bodyLarge,
            )
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = 240.dp)) {
                items(added, key = { it.id }) { item ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(item.title, Modifier.weight(1f))
                        IconButton(onClick = { takeBack(item) }) {
                            Icon(
                                Icons.Filled.Close,
                                contentDescription = "Remove ${item.title}",
                            )
                        }
                    }
                }
            }
            TextButton(
                onClick = { finish() },
                modifier = Modifier.align(Alignment.End),
            ) { Text("Done") }
        }
    }

    companion object {
        private const val EXTRA_PROJECT = "project"
        private const val AGAIN_MS = 250L

        /** Opens this ready to add to [projectId]. A shortcut's
         * intent needs an action. */
        fun intent(context: Context, projectId: String): Intent =
            Intent(context, VoiceActivity::class.java)
                .setAction(Intent.ACTION_VIEW)
                .putExtra(EXTRA_PROJECT, projectId)
    }
}
