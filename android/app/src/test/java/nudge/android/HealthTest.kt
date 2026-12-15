package nudge.android

import java.time.ZoneId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class HealthTest {
    private val zone = ZoneId.of("America/New_York")
    private val now = 1_800_000_000_000L
    private val minute = 60_000L

    private val healthy = HealthFacts(
        nowMs = now,
        version = "0.1.50 (50)",
        notifications = true,
        channelBlocked = false,
        exactAlarms = true,
        batteryUnrestricted = true,
        backgroundRestricted = false,
        lastSyncAt = now - 5 * minute,
        lastError = "",
        pushKnown = true,
        pushOn = true,
        pushRegistered = true,
        lastPushAt = now - 2 * minute,
        pendingAlarms = 3,
        nextAlarmAt = now + 30 * minute,
        lastFiredAt = now - 120 * minute,
        testAlarmFor = 0,
        testAlarmFiredAt = 0,
        waitingCompletes = 0,
        waitingReschedules = 0,
        waitingDeliveries = 0,
    )

    private fun row(facts: HealthFacts, title: String) =
        Health.rows(facts, zone).single { it.title == title }

    @Test
    fun aHealthyPhone_HasNoProblems() {
        val rows = Health.rows(healthy, zone)

        assertTrue(rows.all { it.ok })
        assertTrue(rows.none { it.title == "Background use" })
        assertEquals("5 minutes ago.", row(healthy, "Last sync").detail)
    }

    @Test
    fun eachPermissionProblem_OffersItsFix() {
        val sick = healthy.copy(
            notifications = false,
            exactAlarms = false,
            batteryUnrestricted = false,
            backgroundRestricted = true,
        )

        val fixes = Health.rows(sick, zone).mapNotNull { it.fix }

        assertEquals(
            listOf(
                HealthFix.Notifications,
                HealthFix.ExactAlarms,
                HealthFix.Battery,
                HealthFix.Background,
            ),
            fixes,
        )
    }

    @Test
    fun aBlockedChannel_IsANotificationsProblem() {
        val facts = healthy.copy(channelBlocked = true)

        assertFalse(row(facts, "Notifications").ok)
    }

    @Test
    fun anOldSyncOrAnError_IsFlagged() {
        val old = healthy.copy(lastSyncAt = now - 2 * 60 * minute)
        val failed = healthy.copy(lastError = "No connection to the server.")

        assertFalse(row(old, "Last sync").ok)
        assertEquals("2 hours ago.", row(old, "Last sync").detail)
        assertFalse(row(failed, "Last sync").ok)
        assertTrue(row(failed, "Last sync").detail.contains("No connection"))
    }

    @Test
    fun push_NotRegistered_IsFlagged_ButOffIsFine() {
        assertFalse(row(healthy.copy(pushRegistered = false), "Push").ok)
        assertTrue(row(healthy.copy(pushOn = false), "Push").ok)
    }

    @Test
    fun push_NotYetCheckedUnderThisSignIn_IsFlagged() {
        val unknown = healthy.copy(pushKnown = false, pushOn = false)

        assertFalse(row(unknown, "Push").ok)
    }

    @Test
    fun anUnreadableFile_IsFlagged_NotShownAsEmpty() {
        val facts = healthy.copy(pendingAlarms = null, waitingReschedules = null)

        assertFalse(row(facts, "Reminder alarms").ok)
        assertFalse(row(facts, "Waiting to send").ok)
        assertTrue(row(facts, "Waiting to send").detail.contains("reschedules"))
    }

    @Test
    fun testAlarm_ThatWentOff_SaysHowLate() {
        val set = healthy.copy(
            testAlarmFor = now - 5 * minute,
            testAlarmFiredAt = now - 5 * minute + 3_000,
        )

        val test = row(set, "Test alarm")

        assertTrue(test.ok)
        assertTrue(test.detail, test.detail.contains("3 seconds late"))
    }

    @Test
    fun testAlarm_ThatNeverWentOff_IsFlagged_OnceItIsDue() {
        val waiting = healthy.copy(testAlarmFor = now + 30_000)
        val missed = healthy.copy(testAlarmFor = now - 5 * minute)

        assertTrue(row(waiting, "Test alarm").ok)
        assertFalse(row(missed, "Test alarm").ok)
    }

    @Test
    fun waiting_CountsWhatIsQueued() {
        val facts = healthy.copy(waitingCompletes = 1, waitingDeliveries = 4)

        assertEquals(
            "1 completion, 4 delivery log entries. Sent when there is a network.",
            row(facts, "Waiting to send").detail,
        )
    }

    @Test
    fun ago_ReadsNaturally() {
        assertEquals("just now", Health.ago(now - 10_000, now))
        assertEquals("1 minute ago", Health.ago(now - minute, now))
        assertEquals("3 days ago", Health.ago(now - 3 * 24 * 60 * minute, now))
    }
}
