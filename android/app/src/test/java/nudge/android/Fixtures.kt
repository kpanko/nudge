package nudge.android

/** Invented answers in the shape GET /api/sync sends. */
object Fixtures {
    const val FULL = """
    {
      "cursor": 12,
      "cursorCheck": 638700000000000000,
      "full": true,
      "timeZone": "America/New_York",
      "items": [
        {
          "id": "0199a000-0000-7000-8000-000000000001",
          "title": "Water the plants",
          "notes": "",
          "list": "nextAction",
          "priority": "none",
          "projectId": "0199a000-0000-7000-8000-0000000000a1",
          "contextIds": [],
          "deferUntil": null,
          "doNotAutoReschedule": false,
          "duration": null,
          "deadline": null,
          "due": { "date": "2026-11-20", "time": "14:30:00" },
          "repeat": {
            "rule": "FREQ=WEEKLY;BYDAY=FR",
            "mode": "fixedSchedule",
            "start": "2026-11-20",
            "occurrence": "2026-11-20"
          },
          "reminders": [
            { "id": "0199a000-0000-7000-8000-0000000000r1",
              "at": null, "offsetMinutes": -30 }
          ],
          "completedAt": null
        },
        {
          "id": "0199a000-0000-7000-8000-000000000002",
          "title": "Buy compost",
          "notes": "The peat-free one",
          "list": "inbox",
          "priority": "high",
          "projectId": null,
          "contextIds": ["0199a000-0000-7000-8000-0000000000c1"],
          "deferUntil": null,
          "doNotAutoReschedule": false,
          "duration": 30,
          "deadline": "2026-11-30",
          "due": null,
          "repeat": null,
          "reminders": [],
          "completedAt": null
        }
      ],
      "reminderTimes": [
        { "itemId": "0199a000-0000-7000-8000-000000000001",
          "reminderId": "0199a000-0000-7000-8000-0000000000r1",
          "fireAt": "2026-11-20T19:00:00Z" }
      ],
      "projects": [
        { "id": "0199a000-0000-7000-8000-0000000000a1",
          "name": "Garden", "parentId": null }
      ],
      "contexts": [
        { "id": "0199a000-0000-7000-8000-0000000000c1", "name": "errands" }
      ],
      "itemsGone": [],
      "projectsGone": [],
      "contextsGone": []
    }
    """

    fun full(): SyncView = NudgeJson.decodeFromString(SyncView.serializer(), FULL)

    fun item(
        id: String,
        title: String,
        list: String = "nextAction",
        due: String? = null,
        time: String? = null,
        deferUntil: String? = null,
    ) = ItemView(
        id = id,
        title = title,
        list = list,
        due = due?.let { DueView(it, time) },
        deferUntil = deferUntil,
    )

    fun delta(
        cursor: Long,
        cursorCheck: Long? = null,
        items: List<ItemView> = emptyList(),
        reminderTimes: List<ReminderTime> = emptyList(),
        itemsGone: List<String> = emptyList(),
        projects: List<ProjectView> = emptyList(),
        projectsGone: List<String> = emptyList(),
    ) = SyncView(
        cursor = cursor,
        cursorCheck = cursorCheck,
        full = false,
        timeZone = "America/New_York",
        items = items,
        reminderTimes = reminderTimes,
        projects = projects,
        contexts = emptyList(),
        itemsGone = itemsGone,
        projectsGone = projectsGone,
        contextsGone = emptyList(),
    )
}
