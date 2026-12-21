package nudge.android

import java.time.LocalDate
import java.time.LocalTime
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class RepeatsTest {
    // A Friday.
    private val friday = LocalDate.parse("2026-11-20")

    @Test
    fun presets_AreTheWebAppsInItsWords() {
        assertEquals(
            listOf(
                "Every day",
                "Every weekday",
                "Every week on Friday",
                "Every 2 weeks on Friday",
                "Every month",
                "Every 3 months",
                "Every 6 months",
                "Every year",
            ),
            Repeats.presets(friday).map { Repeats.words(it) },
        )
    }

    @Test
    fun words_OfRulesMadeElsewhere() {
        val said = mapOf(
            "FREQ=WEEKLY;BYDAY=TH,MO,TU" to "Every week on Monday, Tuesday and Thursday",
            "FREQ=MONTHLY;BYMONTHDAY=-1" to "Every month on the last day",
            "FREQ=MONTHLY;BYMONTHDAY=22" to "Every month on the 22nd",
            "FREQ=MONTHLY;BYMONTHDAY=31" to
                "Every month on the 31st (or the last day of a shorter month)",
            "FREQ=MONTHLY;INTERVAL=2;BYDAY=-1FR" to "Every 2 months on the last Friday",
            "FREQ=YEARLY;BYMONTH=11;BYMONTHDAY=5" to "Every year on 5 November",
            "FREQ=DAILY;UNTIL=20270131" to "Every day through 31 Jan 2027",
        )
        for ((rule, words) in said) {
            assertEquals(words, Repeats.words(rule))
        }
    }

    @Test
    fun words_ThatWouldMisdescribe_AreTheRule() {
        val rules = listOf(
            "FREQ=WEEKLY;INTERVAL=2;BYDAY=FR;WKST=SU",
            "FREQ=DAILY;BYDAY=MO,WE",
            "FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=29",
            "FREQ=YEARLY;BYMONTH=11;BYDAY=4TH",
            "FREQ=MONTHLY;BYDAY=MO",
            "FREQ=HOURLY",
            "nonsense",
        )
        for (rule in rules) {
            assertEquals(rule, Repeats.words(rule))
        }
    }

    @Test
    fun custom_IsSpelledAsTheServerSpellsIt_AndReadBack() {
        val rules = mapOf(
            CustomRepeat(1, "DAILY") to "FREQ=DAILY",
            CustomRepeat(3, "WEEKLY", setOf("FR", "MO")) to "FREQ=WEEKLY;INTERVAL=3;BYDAY=MO,FR",
            CustomRepeat(2, "YEARLY") to "FREQ=YEARLY;INTERVAL=2",
        )
        for ((custom, rule) in rules) {
            assertEquals(rule, Repeats.ruleOf(custom))
            assertEquals(custom, Repeats.customOf(rule))
        }
        assertNull(Repeats.customOf("FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR"))
        assertNull(Repeats.customOf("FREQ=DAILY;UNTIL=20270131"))
    }

    @Test
    fun firstDay_IsTheFirstTheRuleAllows() {
        fun first(rule: String, start: String, mode: String = Repeats.FIXED) =
            Repeats.firstDay(RepeatDraft(rule, mode), LocalDate.parse(start))?.toString()

        assertEquals("2026-11-20", first("FREQ=WEEKLY;BYDAY=FR", "2026-11-20"))
        assertEquals("2026-11-23", first("FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR", "2026-11-21"))
        assertEquals("2026-11-21", first("FREQ=MONTHLY", "2026-11-21"))
        // Weeks count from the Monday of the start's week, so every
        // second week skips the Wednesday right after a Friday.
        assertEquals("2026-12-02", first("FREQ=WEEKLY;INTERVAL=2;BYDAY=WE", "2026-11-20"))
        assertEquals("2026-11-22", first("FREQ=WEEKLY;INTERVAL=2;BYDAY=WE,SU", "2026-11-20"))
        // After completion, the start itself.
        assertEquals("2026-11-21", first("FREQ=WEEKLY;BYDAY=FR", "2026-11-21", Repeats.AFTER))
        assertNull(first("FREQ=MONTHLY;BYMONTHDAY=-1", "2026-11-20"))
    }

    @Test
    fun reminderChoices_WithNoDueTime_AreByTheClock() {
        assertEquals(
            listOf(
                540 to "09:00 on the due day",
                -360 to "18:00 the day before",
                -900 to "09:00 the day before",
                -9540 to "09:00 7 days before",
            ),
            ReminderPresets.offsets(null).map { it to ReminderPresets.choice(it, null) },
        )
    }

    @Test
    fun reminderChoices_WithADueTime_CountFromItToo() {
        val due = LocalTime.of(14, 30)

        assertEquals(
            listOf(
                0 to "At the due time",
                -15 to "15 minutes before the due time",
                -30 to "30 minutes before the due time",
                -60 to "1 hour before the due time",
                -1440 to "1 day before the due time",
                -330 to "09:00 on the due day",
                -1230 to "18:00 the day before",
                -1770 to "09:00 the day before",
                -10410 to "09:00 7 days before",
            ),
            ReminderPresets.offsets(due).map { it to ReminderPresets.choice(it, due) },
        )
        assertEquals("5 hours 30 minutes before the due time", ReminderPresets.words(-330, due))
        // Offsets are whole minutes: no clock time from 14:30:20.
        assertEquals(
            listOf(0, -15, -30, -60, -1440),
            ReminderPresets.offsets(LocalTime.of(14, 30, 20)),
        )
    }
}
