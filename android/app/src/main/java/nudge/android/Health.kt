package nudge.android

import android.app.ActivityManager
import android.app.AlarmManager
import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.PowerManager
import android.provider.Settings as SystemSettings
import androidx.core.content.pm.PackageInfoCompat
import java.io.IOException
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.util.Locale

/** What the phone can say about itself, read at one moment. */
data class HealthFacts(
    val nowMs: Long,
    val version: String,
    val notifications: Boolean,
    /** The reminders channel is turned off on its own. */
    val channelBlocked: Boolean,
    val exactAlarms: Boolean,
    /** Battery optimization does not apply to the app. */
    val batteryUnrestricted: Boolean,
    /** "Restricted" background use (Android 9+). */
    val backgroundRestricted: Boolean,
    val lastSyncAt: Long,
    val lastError: String,
    /** The server was asked for its push settings under the current
     * sign-in; until then whether push is on is not known. */
    val pushKnown: Boolean,
    val pushOn: Boolean,
    /** The push token was left with the server under the current
     * sign-in. */
    val pushRegistered: Boolean,
    val lastPushAt: Long,
    /** Null where the phone could not read its own file. */
    val pendingAlarms: Int?,
    val nextAlarmAt: Long?,
    val lastFiredAt: Long,
    val testAlarmFor: Long,
    val testAlarmFiredAt: Long,
    /** The change queue, with those sent but not yet synced back. */
    val changes: List<PendingChange>?,
    val waitingDeliveries: Int?,
)

/** A setting the owner can open from a row to put it right. */
enum class HealthFix { Notifications, ExactAlarms, Battery, Background }

/** One line of the Health page. */
data class HealthRow(
    val title: String,
    val detail: String,
    val ok: Boolean,
    val fix: HealthFix? = null,
)

/**
 * The Health page (M5): whether this phone can be trusted with
 * reminders, and what to change if not. The rows are worked out
 * here from [HealthFacts] alone, so they can be tested off a phone.
 */
object Health {
    const val ACTION_TEST_ALARM = "nudge.android.TEST_ALARM"
    const val TEST_ALARM_MS = 60L * 1000
    private const val TEST_CODE = Int.MAX_VALUE - 1

    /** A sync older than this is flagged: the background sync runs
     * every hour while there is a network. */
    const val SYNC_STALE_MS = 3L * 60 * 60 * 1000

    fun rows(facts: HealthFacts, zone: ZoneId): List<HealthRow> {
        val now = facts.nowMs
        val rows = mutableListOf<HealthRow>()
        rows += when {
            !facts.notifications -> HealthRow(
                "Notifications",
                "Off for Nudge: reminders will not show.",
                ok = false,
                fix = HealthFix.Notifications,
            )

            facts.channelBlocked -> HealthRow(
                "Notifications",
                "The Reminders channel is turned off.",
                ok = false,
                fix = HealthFix.Notifications,
            )

            else -> HealthRow("Notifications", "Allowed.", ok = true)
        }
        rows += if (facts.exactAlarms) {
            HealthRow("Exact alarms", "Allowed.", ok = true)
        } else {
            HealthRow(
                "Exact alarms",
                "Not allowed: reminders will not fire on time.",
                ok = false,
                fix = HealthFix.ExactAlarms,
            )
        }
        rows += if (facts.batteryUnrestricted) {
            HealthRow("Battery", "Not optimized: Nudge can wake up.", ok = true)
        } else {
            HealthRow(
                "Battery",
                "Optimized: syncs and pushes may wait until the phone wakes." +
                    " Alarms still fire.",
                ok = false,
                fix = HealthFix.Battery,
            )
        }
        if (facts.backgroundRestricted) {
            rows += HealthRow(
                "Background use",
                "Restricted: Nudge cannot sync in the background.",
                ok = false,
                fix = HealthFix.Background,
            )
        }

        rows += when {
            facts.lastSyncAt == 0L -> HealthRow(
                "Last sync",
                "Never." + error(facts),
                ok = false,
            )

            now - facts.lastSyncAt > SYNC_STALE_MS || facts.lastError.isNotEmpty() ->
                HealthRow(
                    "Last sync",
                    ago(facts.lastSyncAt, now) + "." + error(facts),
                    ok = false,
                )

            else -> HealthRow("Last sync", ago(facts.lastSyncAt, now) + ".", ok = true)
        }
        rows += when {
            !facts.pushKnown -> HealthRow(
                "Push",
                "Not checked with the server yet; it tries again when there" +
                    " is a network.",
                ok = false,
            )

            !facts.pushOn -> HealthRow(
                "Push",
                "The server sends none; the phone syncs every hour.",
                ok = true,
            )

            !facts.pushRegistered -> HealthRow(
                "Push",
                "Not registered with the server yet.",
                ok = false,
            )

            facts.lastPushAt == 0L -> HealthRow(
                "Push",
                "Registered; none received yet.",
                ok = true,
            )

            else -> HealthRow(
                "Push",
                "Last received ${ago(facts.lastPushAt, now)}.",
                ok = true,
            )
        }
        val next = facts.nextAlarmAt?.let { " Next at ${at(it, now, zone)}." } ?: ""
        val fired = if (facts.lastFiredAt == 0L) {
            " None has gone off yet."
        } else {
            " Last went off ${ago(facts.lastFiredAt, now)}."
        }
        rows += if (facts.pendingAlarms == null) {
            HealthRow(
                "Reminder alarms",
                "The phone could not read its reminders file.",
                ok = false,
            )
        } else {
            HealthRow(
                "Reminder alarms",
                "${facts.pendingAlarms} set.$next$fired",
                ok = true,
            )
        }
        rows += testRow(facts, zone)

        val unread = listOfNotNull(
            "changes".takeIf { facts.changes == null },
            "delivery log entries".takeIf { facts.waitingDeliveries == null },
        )
        val waiting = (
            unsent(facts.changes.orEmpty()) +
                ((facts.waitingDeliveries ?: 0) to "delivery log entry")
            ).filter { it.first > 0 }
        rows += if (unread.isNotEmpty()) {
            HealthRow(
                "Waiting to send",
                "The phone could not read its queue of " +
                    unread.joinToString(" or ") + ".",
                ok = false,
            )
        } else if (waiting.isEmpty()) {
            HealthRow("Waiting to send", "Nothing.", ok = true)
        } else {
            HealthRow(
                "Waiting to send",
                waiting.joinToString(", ") { (n, what) -> plural(n, what) } +
                    ". Sent when there is a network.",
                ok = true,
            )
        }
        rows += HealthRow("App version", facts.version, ok = true)
        return rows
    }

    /**
     * How many of each sort of change the server has yet to take.
     * Saving the editor once can queue several changes to an item,
     * so edits are counted by item, and a project's by project.
     */
    private fun unsent(changes: List<PendingChange>): List<Pair<Int, String>> {
        val sorts = changes.filter { !it.sent }.groupBy {
            when (it.kind) {
                ChangeRow.COMPLETE -> "completion"
                ChangeRow.DUE, ChangeRow.SKIP -> "reschedule"
                ChangeRow.CREATE -> "new item"
                ChangeRow.DELETE -> "deleted item"
                ChangeRow.CHECKLIST -> "edited project"
                else -> "edited item"
            }
        }
        return listOf(
            "completion",
            "reschedule",
            "new item",
            "edited item",
            "deleted item",
            "edited project",
        ).map { sort ->
            val of = sorts[sort].orEmpty()
            val n = if (sort.startsWith("edited")) {
                of.distinctBy { it.itemId }.size
            } else {
                of.size
            }
            n to sort
        }
    }

    private fun testRow(facts: HealthFacts, zone: ZoneId): HealthRow {
        val now = facts.nowMs
        val set = facts.testAlarmFor
        val fired = facts.testAlarmFiredAt
        return when {
            set == 0L -> HealthRow(
                "Test alarm",
                "Not tried. It goes off a minute after you tap Test.",
                ok = true,
            )

            fired != 0L -> HealthRow(
                "Test alarm",
                "Set for ${at(set, now, zone)}, went off at" +
                    " ${at(fired, now, zone)} (${late(fired - set)}).",
                ok = fired - set < 60_000,
            )

            now < set + 60_000 -> HealthRow(
                "Test alarm",
                "Set for ${at(set, now, zone)}.",
                ok = true,
            )

            else -> HealthRow(
                "Test alarm",
                "Set for ${at(set, now, zone)} and has not gone off.",
                ok = false,
            )
        }
    }

    private fun error(facts: HealthFacts): String =
        if (facts.lastError.isEmpty()) "" else " ${facts.lastError}"

    private fun late(ms: Long): String {
        val seconds = ms / 1000
        return when {
            seconds <= 1 -> "on time"
            seconds < 120 -> "$seconds seconds late"
            else -> "${seconds / 60} minutes late"
        }
    }

    private fun plural(n: Int, what: String) = when {
        n == 1 -> "1 $what"
        what.endsWith("ry") -> "$n ${what.dropLast(1)}ies"
        else -> "$n ${what}s"
    }

    /** "just now", "5 minutes ago", "3 hours ago", "2 days ago". */
    fun ago(thenMs: Long, nowMs: Long): String {
        val minutes = (nowMs - thenMs) / 60_000
        return when {
            minutes < 1 -> "just now"
            minutes < 60 -> plural(minutes.toInt(), "minute") + " ago"
            minutes < 48 * 60 -> plural((minutes / 60).toInt(), "hour") + " ago"
            else -> plural((minutes / (24 * 60)).toInt(), "day") + " ago"
        }
    }

    private fun at(ms: Long, nowMs: Long, zone: ZoneId): String {
        val time = Instant.ofEpochMilli(ms).atZone(zone)
        val today = Instant.ofEpochMilli(nowMs).atZone(zone).toLocalDate()
        val clock = time.format(
            DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT)
                .withLocale(Locale.getDefault()),
        )
        return if (time.toLocalDate() == today) {
            clock
        } else {
            time.format(DateTimeFormatter.ofPattern("EEE MMM d", Locale.getDefault())) +
                " $clock"
        }
    }

    /** Reads the facts from the phone; a file it cannot read is
     * null, so the page says so. */
    fun facts(context: Context): HealthFacts {
        val settings = Settings(context)
        val now = System.currentTimeMillis()
        val signIn = SignIn(settings.serverUrl, settings.token)
        val connection = Push.connectionKey(signIn)
        val pushToken = settings.pushToken
        val book = orNull { Alarms.firings(context).load() }
        val pending = book?.firings?.filter {
            it.state == FiringState.Pending && it.alarmAtMs > now
        }
        val notifications = context.getSystemService(NotificationManager::class.java)
        val channel = notifications.getNotificationChannel(Alarms.CHANNEL_ID)
        val power = context.getSystemService(PowerManager::class.java)
        val activity = context.getSystemService(ActivityManager::class.java)
        val info = context.packageManager.getPackageInfo(context.packageName, 0)
        return HealthFacts(
            nowMs = now,
            version = "${info.versionName} (${PackageInfoCompat.getLongVersionCode(info)})",
            notifications = Alarms.notificationsEnabled(context),
            channelBlocked = channel?.importance == NotificationManager.IMPORTANCE_NONE,
            exactAlarms = Alarms.canScheduleExact(context),
            batteryUnrestricted = power.isIgnoringBatteryOptimizations(context.packageName),
            backgroundRestricted = Build.VERSION.SDK_INT >= Build.VERSION_CODES.P &&
                activity.isBackgroundRestricted,
            lastSyncAt = settings.lastSyncAt,
            lastError = settings.lastError,
            pushKnown = settings.pushCheckedFor == connection,
            pushOn = settings.pushConfig.isNotEmpty(),
            pushRegistered = pushToken.isNotEmpty() &&
                settings.pushRegistered == Push.registrationKey(signIn, pushToken),
            lastPushAt = settings.lastPushAt,
            pendingAlarms = pending?.size,
            nextAlarmAt = pending?.minOfOrNull { it.alarmAtMs },
            lastFiredAt = settings.lastFiredAt,
            testAlarmFor = settings.testAlarmFor,
            testAlarmFiredAt = settings.testAlarmFiredAt,
            changes = orNull { Alarms.changes(context).load() },
            waitingDeliveries = orNull { Alarms.deliveries(context).load().size },
        )
    }

    private fun <T> orNull(read: () -> T): T? =
        try {
            read()
        } catch (e: IOException) {
            null
        }

    /** The system screen that puts [fix] right. */
    fun intentFor(context: Context, fix: HealthFix): Intent {
        val pkg = Uri.parse("package:${context.packageName}")
        return when (fix) {
            HealthFix.Notifications ->
                Intent(SystemSettings.ACTION_APP_NOTIFICATION_SETTINGS)
                    .putExtra(SystemSettings.EXTRA_APP_PACKAGE, context.packageName)

            HealthFix.ExactAlarms -> if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                Intent(SystemSettings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM, pkg)
            } else {
                Intent(SystemSettings.ACTION_APPLICATION_DETAILS_SETTINGS, pkg)
            }

            HealthFix.Battery ->
                Intent(SystemSettings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, pkg)

            HealthFix.Background ->
                Intent(SystemSettings.ACTION_APPLICATION_DETAILS_SETTINGS, pkg)
        }
    }

    /**
     * Sets the test alarm a minute from now, the same way reminders
     * are set (an alarm clock alarm), without touching any reminder.
     * False if exact alarms are not allowed.
     */
    fun setTestAlarm(context: Context): Boolean {
        if (!Alarms.canScheduleExact(context)) {
            return false
        }

        val at = System.currentTimeMillis() + TEST_ALARM_MS
        val manager = context.getSystemService(AlarmManager::class.java)
        val open = PendingIntent.getActivity(
            context,
            TEST_CODE,
            Intent(context, MainActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        return try {
            manager.setAlarmClock(AlarmManager.AlarmClockInfo(at, open), fire(context))
            Settings(context).apply {
                testAlarmFor = at
                testAlarmFiredAt = 0
            }
            true
        } catch (e: SecurityException) {
            false
        }
    }

    /** The test alarm went off: note when and show a notification
     * on the reminders channel. */
    fun testAlarmWentOff(context: Context) {
        val now = System.currentTimeMillis()
        val settings = Settings(context)
        // A test alarm from before the latest Test tap.
        if (now < settings.testAlarmFor) {
            return
        }

        settings.testAlarmFiredAt = now
        val notifications = context.getSystemService(NotificationManager::class.java)
        Alarms.ensureChannel(notifications)
        val zone = ZoneId.systemDefault()
        val text = "Set for ${at(settings.testAlarmFor, now, zone)}, went off at " +
            "${at(now, now, zone)}."
        val notification = Notification.Builder(context, Alarms.CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle("Nudge test alarm")
            .setContentText(text)
            .setCategory(Notification.CATEGORY_REMINDER)
            .setAutoCancel(true)
            .setTimeoutAfter(10L * 60 * 1000)
            .build()
        notifications.notify(TEST_CODE, notification)
    }

    private fun fire(context: Context): PendingIntent =
        PendingIntent.getBroadcast(
            context,
            TEST_CODE,
            Intent(context, AlarmReceiver::class.java).setAction(ACTION_TEST_ALARM),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
}
