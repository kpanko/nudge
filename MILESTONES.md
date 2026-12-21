# Milestones

Each milestone is sized to fit roughly one working session and ends
deployed and tested. Status values: planned | in-progress | done

## M0: Foundation — `done`
**Goal:** An empty but real app: builds, tests, runs in CI, deploys.

**Acceptance criteria:**
- [x] `dotnet test` passes locally and in GitHub Actions
- [x] A health endpoint responds from the deployed Fly.io app
- [x] SQLite lives on a Fly volume with Litestream backup running

**Tasks:**
- [x] Solution with `Nudge.Core`, `Nudge.Web`, `Nudge.Core.Tests`
- [x] Health endpoint and a test for it
- [x] CI workflow: build and test
- [x] Dockerfile
- [x] GitHub repository and first push
- [x] `fly.toml`, volume, Litestream backup, first manual deploy
- [x] Deploy job in CI with an approval gate

---

## M1: Core, recurrence, REST API — `done`
**Goal:** The domain is correct and reachable over HTTP.

**Acceptance criteria:**
- [x] Completing a repeating item once advances it exactly once
- [x] Setting a due date never removes the repeat rule
- [x] Rescheduling one occurrence leaves rule and reminders intact
- [x] Property-based recurrence tests pass across DST changes,
      month ends and leap years
- [x] Every write is in the change log and can be undone

**Tasks:**
- [x] Entities: item, project (nested), context, reminder
- [x] Recurrence engine: fixed-schedule and after-completion modes
- [x] EF Core + SQLite persistence and migrations
- [x] Change log, soft delete, undo
- [x] REST endpoints with OpenAPI; dry-run and idempotency keys
- [x] API-token auth

---

## M2: Alarm spike — `done`
**Goal:** Prove a Kotlin app can deliver reliable exact alarms on
the owner's phone before building the real app.

**Acceptance criteria:**
- [ ] A hard-coded alarm fires on time in Doze, in airplane mode,
      and after a reboot
- [ ] Notification shows Complete, Schedule, Snooze actions
- [ ] Swipe-away is detected
- [x] Decision recorded: MAUI or Kotlin for the Android app
      (Kotlin, 2026-11-15)

**Outcome (2026-12-12):** the owner sideloaded the spike and
reported that it works on the phone. The owner chose to skip the
long Doze, airplane-mode and reboot checks as more effort than they
are worth; those criteria stay unticked and are left to the M5
one-week soak.

**Tasks:**
- [x] Bare Kotlin Android app with `setAlarmClock` and boot receiver
      (PR #8)
- [x] Sideload and try it on the phone (owner, 2026-12-12)

---

## M3: Web UI — `done`
**Goal:** Daily use from a browser.

**Acceptance criteria:**
- [x] Sign in with Google; any other account is rejected (checked
      on the deployed app, 2026-11-22, by setting another owner
      address and being refused)
- [x] Capture to inbox, process, complete, defer, edit recurrence
- [x] Views: inbox, next actions by context, projects, waiting,
      someday/maybe, weekly review, missed reminders (missed is
      provisional until M5 records acknowledgements)
- [x] Playwright smoke test passes in CI (Chromium, sign-in through
      a fake Google)

**Tasks:**
- [x] Razor components for the web UI
- [x] Google OIDC with allowlist (tested against a fake Google and
      with real Google on the deployed app)
- [x] Views listed above

---

## M3.5: Interactive web UI — `in-progress`
**Goal:** The web UI feels like an app; refined from daily use.

**Acceptance criteria:**
- [ ] Inbox and next actions update in place: complete, organize
      and capture without a page load, with an Undo bar
- [ ] Every write still goes through `WebWrites` (change log,
      `web` source, undo, idempotency); existing tests kept or
      replaced, none weakened
- [ ] The owner uses it daily; further items are added here from
      that use

**Tasks:**
- [x] Turn on Interactive Server and a reconnect state
- [x] Inbox and next actions interactive, with an Undo bar
- [x] Item details edited in place (no per-section Save buttons)
- [x] Quick add with date words (supersedes PR #19's script)
- [x] Completion history (PR #25): an append-only `Completion` row (item,
      occurrence date, completed at) written in the same change as
      every `Complete`, so repeating items keep a record of what
      was done; later backs undo-last-completion and simple stats
- [x] Plain Undo and Changes text: say what happened to which
      item, no change number in the bar (#28, item 7)
- [x] Date words at the end of a capture as well as the start
      (#28, item 6)
- [x] Lighter list rows: a round complete checkbox, one line of
      metadata, and a quick date control (Today, Tomorrow, This
      weekend, Next week, Pick a date) (#28, items 2 and 3)
- [x] Today view: overdue, today and the next seven days, every
      row actionable (#28, item 1)
- [x] Fuller Organize: context and due date while processing the
      inbox (#28, item 4). Dropped, not built: the row's date menu
      and the item dialog cover it (DECISIONS.md, 2026-12-07)
- [x] Item editor in a side panel (desktop) or sheet (phone) over
      the lists, common fields first, the rest folded (#28, item 5):
      a dialog over Inbox, Next actions and Today, full screen on a
      phone, with previous and next arrows
- [x] Live counts in the navigation: Inbox, Today (overdue plus
      today) and Missed, highlighted when not zero; they update as
      items change (#28, item 8)
- [x] Lighter navigation: Changes and Sign out in a small menu, a
      bottom bar on a phone, and the landing page decided (#28,
      item 8)
- [x] Project pages in place: live rows and the item dialog, a
      capture box that files into the project, no repeated project
      chip (#28, item 9)
- [x] Rename, move and delete a project from its page (#28, item 9)
- [x] Search items by title and notes from the navigation (#28,
      item 10)
- [x] Keyboard shortcuts: capture, search, and move between,
      complete, date and open rows (#28, item 10)
- [x] Reminders alert on any open page: shown at the top, and as a
      browser notification if allowed, with Complete, Snooze and
      Dismiss (DECISIONS.md, 2026-12-08)
- [x] Date and time pickers after Todoist's scheduler in place of
      the browser's date and time fields: typed words, quick
      choices, a month calendar, times every 15 minutes (#59;
      DECISIONS.md, 2026-12-09)

---

## M4: Todoist import — `in-progress`
**Goal:** Real data in Nudge, running beside Todoist.

**Acceptance criteria:**
- [ ] Projects (with nesting), labels, priorities, due dates,
      recurrence and reminders are imported
- [ ] Import is repeatable without creating duplicates
- [ ] Items whose recurrence cannot be parsed are listed, not dropped
- [ ] Past completions from the owner's Todoist export (16 Nov
      2026) are in the completion history, once each, tied to the
      imported item where it still exists

**Tasks:**
- [x] Recurrence strings translated to Nudge rules (#45)
- [x] One-way importer and a report of what was skipped: current
      state from the live account through the Todoist API (#46)
- [x] One-time history import from the export zip: completed items
      and the activity log's completions into `Completion` rows,
      matched by Todoist id; tests use invented files of the same
      shape (#47)
- [x] Completions made in Todoist since the export (#48)

(DECISIONS.md, 2026-12-07, "Todoist import: live account for state,
export for history" and "Todoist importer design".)

---

## M5: Android app — `in-progress`
**Goal:** Reminders that cannot be lost.

**Acceptance criteria:**
- [ ] Sync, lists, quick add, complete, schedule, snooze
- [ ] All of those work with no signal, repeating items included,
      and sync in the background when the signal returns
- [ ] Swiped reminders re-notify and appear in Missed reminders
- [ ] Delivery log: scheduled, fired, shown, acknowledged
- [ ] Server backup push when a due reminder is unconfirmed
- [ ] Health page: last sync, alarm, notification and battery
      permissions
- [ ] Phone trial with no missed reminder, for as long as the owner
      wants (no fixed length; his choice, 2026-12-21)

**First release: reminders (owner's choice, 2026-12-12).** Enough
for the phone to take over reminders from Todoist, before offline
editing: it reads everything from the server, shows the lists, fires
every reminder as a local exact alarm, and offers Complete and
Snooze on the notification. A Complete made with no signal is queued
and sent with an idempotency key when the signal returns.

**Tasks, first release:**
- [x] Server: an endpoint for what changed since the last sync
- [x] Recurrence test cases as a data file, run by the C# engine
- [x] Kotlin and Compose app with a local copy (a JSON file),
      signed in with a Nudge API token (PR #73), then with Google
      through the server (PR #78; works on the phone)
- [x] Read-only lists from the synced copy, background sync (PR #73)
- [x] Local alarm scheduling, boot receiver, notification actions
      (Complete, Snooze), swipe re-notify (PR #75; unverified on the
      phone)
- [x] Queued Complete, replayed with idempotency keys (PR #75)
- [x] APK built by GitHub Actions, signed with one key so updates
      install over each other (PR #73; needs the signing secrets)

**Tasks, after the first release (order agreed 2026-12-14):**
- [x] Delivery log and the server's Missed reminders from it (PR #79)
- [x] Push for re-sync and backup delivery (Firebase Cloud Messaging)
      (PR #82; arriving on the phone unverified)
- [x] Reschedule (next occurrence, a day, a picked date) and snooze
      to a picked time from the notification (owner's ask,
      2026-12-14)
- [x] Health page (phone): permissions, battery, last sync, push,
      alarms, a one-minute test alarm, queues, version
- [x] Local database on the phone (Room) in place of the JSON files
- [x] Server sends each repeating item's next date in the sync, in
      place of a recurrence engine in Kotlin (PR #90)
- [x] Quick add, schedule and other edits offline, in a change queue
      (PRs #91, #92, #93; unverified on the phone)

---

## M6: MCP server and cutover — `in-progress`
**Goal:** planning-agent uses Nudge; Todoist is cancelled.

**Acceptance criteria:**
- [ ] MCP tools match the names planning-agent already calls
- [ ] planning-agent runs a full planning session against Nudge
- [ ] Final import done; Todoist subscription cancelled

**Tasks:**
- [x] MCP server over the REST API (#54): at `/mcp` in the web
      app, planning-agent's nine tool names (DECISIONS.md,
      2026-12-08 "MCP server design")
- [ ] Switch planning-agent configuration (#55): a code change in
      planning-agent, which calls Todoist in process today, not
      through MCP
- [x] Import Todoist's `no_reschedule` label as
      `doNotAutoReschedule` (#56), before the final import
