package nudge.android

import java.io.File
import java.time.LocalDate
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/**
 * The quick add reads a line as the server does: every case in
 * testdata/capture-cases.json, which the server's tests run too.
 */
class CaptureTextTest {
    private val root: JsonObject = NudgeJson.parseToJsonElement(
        listOf("../../testdata", "../testdata", "testdata")
            .map { File(it, "capture-cases.json") }
            .first { it.exists() }
            .readText(),
    ).jsonObject

    private fun names(key: String) = root.getValue(key).jsonArray.mapIndexed { i, e ->
        CaptureName("$key-$i", e.jsonPrimitive.content)
    }

    private val projects = names("projects")
    private val contexts = names("contexts")
    private val today = LocalDate.parse(root.getValue("today").jsonPrimitive.content)

    @Test
    fun sharedCases_AreReadAsTheServerReadsThem() {
        for ((index, element) in root.getValue("cases").jsonArray.withIndex()) {
            val c = element.jsonObject
            fun text(key: String) = c[key]?.jsonPrimitive?.content
            fun day(key: String) = text(key)?.let(LocalDate::parse)
            val typed = text("text")!!
            val at = "case $index ($typed)"

            val read = CaptureText.read(typed, today, projects, contexts, text("dismissed"))

            assertEquals("$at: title", text("title"), read.title)
            assertEquals("$at: due", day("due"), read.due)
            assertEquals("$at: repeat", text("repeat"), read.repeatRule)
            assertEquals("$at: repeat start", day("repeatStart"), read.repeatStart)
            assertEquals("$at: project", text("project"), read.project?.name)
            assertEquals(
                "$at: contexts",
                c["contexts"]?.jsonArray?.map { it.jsonPrimitive.content } ?: emptyList<String>(),
                read.contexts.map { it.name },
            )
            assertEquals(
                "$at: priority",
                when (text("priority")) {
                    null -> null
                    "p1" -> "high"
                    "p2" -> "medium"
                    "p3" -> "low"
                    else -> "none"
                },
                read.priority,
            )
            assertEquals("$at: deadline", day("deadline"), read.deadline)
        }
    }

    @Test
    fun marks_AreInTheLineAsTyped() {
        val typed = "  call mom #Home tomorrow p1"

        val marks = CaptureText.read(typed, today, projects, contexts).marks

        assertEquals(
            listOf("#Home", "tomorrow", "p1"),
            marks.map { typed.substring(it.start, it.end) },
        )
        assertEquals(
            listOf(
                CaptureMark.Kind.PROJECT,
                CaptureMark.Kind.DATE,
                CaptureMark.Kind.PRIORITY,
            ),
            marks.map { it.kind },
        )
    }

    @Test
    fun typedName_OffersTheNamesThatFit() {
        val typed = "fix #home"

        val name = CaptureText.typedName(typed, typed.length, projects, contexts)!!

        assertEquals('#', name.mark)
        assertEquals(4, name.start)
        assertEquals(listOf("Home", "Home Repairs"), name.fits.map { it.name })
    }

    @Test
    fun typedName_NoneOnceTheNameIsWhole() {
        val typed = "call @phone"

        assertNull(CaptureText.typedName(typed, typed.length, projects, contexts))
        assertNull(CaptureText.typedName("email bob@ph", 12, projects, contexts))
    }

    @Test
    fun typedName_InsideAWord_ReplacesToItsEnd() {
        val name = CaptureText.typedName("call #Hme now", 7, projects, contexts)!!

        assertEquals(5, name.start)
        assertEquals(9, name.end)
    }

    @Test
    fun stillDismissed_EndsWhenTheWordsChange() {
        assertEquals(
            true,
            CaptureText.stillDismissed("tomorrow call mom #Home", "tomorrow", projects, contexts),
        )
        assertEquals(
            false,
            CaptureText.stillDismissed("today call mom", "tomorrow", projects, contexts),
        )
        assertEquals(false, CaptureText.stillDismissed("call mom", null, projects, contexts))
    }

    @Test
    fun typedName_InsideAWrittenName_ReplacesAllOfIt() {
        val names = listOf(
            CaptureName("r", "Home Repairs"),
            CaptureName("o", "Home Office"),
        )

        val typed = CaptureText.typedName("call #Home Repairs now", 7, names, emptyList())!!

        assertEquals(5, typed.start)
        assertEquals(18, typed.end)
    }
}
