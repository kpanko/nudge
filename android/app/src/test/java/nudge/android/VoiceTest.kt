package nudge.android

import android.speech.SpeechRecognizer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** What the microphone button makes of what it hears. */
class VoiceTest {
    @Test
    fun words_StayWhole_WithACapital() {
        assertEquals("Milk", Voice.title(" milk "))
        assertEquals("Sunday roast", Voice.title("sunday roast"))
        assertEquals("Mac and cheese", Voice.title("mac and cheese"))
    }

    @Test
    fun nothingHeard_IsNoItem() {
        assertNull(Voice.title(null))
        assertNull(Voice.title("  "))
    }

    @Test
    fun anItem_IsANextActionInTheProject_WithNoDate() {
        val item = Voice.newItem("Milk", "g")

        assertEquals("nextAction", item.list)
        assertEquals("g", item.projectId)
        assertNull(item.due)
    }

    @Test
    fun silence_IsNotAFailure() {
        assertEquals(
            "Tap the microphone to say more.",
            Voice.ended(SpeechRecognizer.ERROR_SPEECH_TIMEOUT),
        )
    }
}
