# Status

**Last updated:** 2026-12-28

One page on where things stand. Keep it short: replace what is out
of date rather than adding to it. Lasting how-to notes are in
`docs/DEV-NOTES.md`; decisions and reasons in `DECISIONS.md`
(search it, don't read it whole); the old long STATUS.md is in git
history.

## Where things stand
- **Web app** (M0, M1, M3 done; M3.5 in daily use): deployed on
  Fly.io as `nudge-gtd`, one machine in Virginia (512 MB, paused when
  idle), SQLite on a volume, Litestream backup to Tigris. Every push to main that changes more than
  Markdown deploys once tests pass. `/healthz` shows the version.
- **Todoist import** (M4): done on production 2026-12-11 (live
  state, then the export's history). Reruns change nothing. M4's
  acceptance boxes in MILESTONES.md are not yet ticked.
- **planning-agent** (M6): switched to Nudge on 2026-12-11 (REST
  `/api/items` for its snapshot, `/mcp` for chat tools, every write
  confirmed). Its nightly replan is off by the owner's choice. Left
  for M6: tick the switch task (#55), a full planning session
  against Nudge, and cancelling Todoist.
- **Android app** (M5): syncs, lists, sets exact alarms with
  Complete, Snooze and Reschedule, gets push, has a Health page and
  a Room database. Since 2026-12-20 the server sends each repeating
  item's next dates (PR #90), and every change made on the phone
  (complete, move, quick add, edit, delete) goes into one queue,
  shows at once and is sent in order when there is a signal (PRs
  #91-#93). Repeat rules and reminders too since PR #104.
  Since PR #94 (APK 0.1.94) a change the server refuses is listed
  at the top of the main screen with its reason, with a
  notification, until dismissed; a move names the occurrence it
  was made for, and `PUT /api/items/{id}/due` refuses (409) one that
  is no longer current. Needs a real phone: complete or move an
  item, quick add and edit in airplane mode, then reconnect and
  check the web; and see a refusal listed.
  Since PR #99 several phones can be signed in at once: signing in
  again replaces only that phone's token, and the web's Menu >
  Phones lists signed-in phones with Sign out. Every phone rings
  for each reminder. Needs a real second phone: sign in on both,
  check both are listed and both sync.
  Since PR #115 (2026-12-23) the app is `io.github.kpanko.nudge`,
  registered with Google by the owner, published on the
  `android-app` release. Each phone has to move by hand: check on
  the web that the old app's last changes arrived, install and sign
  in to the new one, uninstall the old one (both ring until then)
  and sign its entry out on the web's Phones page. Not yet seen on a
  phone: that move, and a push reaching the new app. Do not delete
  the old Firebase app before the move.

## In progress
- Nothing from the architecture review. Done 2026-12-14: PR #80
  (sync check against restores; a phone sign-in revoked the other
  `phone-*` tokens, replaced by per-phone sign-in in PR #99) and PR #81 (the "Backup restore drill"
  workflow, run by hand from the Actions tab). First drill run
  2026-12-14: integrity ok, the restored copy matched the live
  file's size and its newest change was the live one.
- Done 2026-12-14: PR #83, deferred items ("Defer until") show
  dimmed in Today's "Next seven days" with "from <day>" and no
  complete button; still left out of Overdue, Today and the count.
- Done 2026-12-21: PR #100, date pickers start the week on Sunday
  (web calendar, Home/End keys, Android date dialogs). "Next week"
  still means the coming Monday. Android dialogs not yet seen on a
  phone.
- Done 2026-12-21: PRs #101 (web) and #102 (Android), the capture
  box and the phone's + sheet read Todoist's Quick Add words:
  `#project` (files it as a next action there), `@context`,
  `p1`-`p4`, `{deadline}`, with names suggested after # and @.
  Unknown names stay in the title. Shared cases in
  `testdata/capture-cases.json`. Needs a real phone: the + sheet
  with the keyboard (coloured words, name chips, "Date as text").
- Done 2026-12-21: PR #103 (APK 0.1.118), the phone's lists show
  an item's deadline after its due date, red once it has passed.
  The app also asks for the whole copy once after each update.
  Since PR #105 (2026-12-22) the phone's editor sets and clears the
  deadline too, signal or not. Neither yet seen on a phone.
- Done 2026-12-22: PR #104, the phone's editor changes the repeat
  rule (the web's choices, or every N days, weeks on chosen days,
  months, years) and reminders, signal or not. Rules such as "the
  last day of the month" are still set on the web. Needs a real
  phone: the menus and the time picker, and a new reminder ringing.
- Done 2026-12-22: PR #107 (APK 0.1.130), the phone's Update button
  updates the app in place instead of through the browser; a one-time
  "Allow from this source" switch for Nudge, then no Android question
  (seen on Android 12 and 15 emulators). Needs a real phone: whether
  Play Protect still warns. The first update to this version still
  goes through the browser.
- Done 2026-12-22: PR #106 (APK 0.1.133), "Put on app icon" on a
  project's page in the phone app: a long press on the Nudge icon
  lists up to four projects, and a tap opens one with the add sheet
  up and no date. The + on a project's page adds to that project.
  The owner has it working on his phone (2026-12-22). Not checked:
  that the shortcuts stay after an app update and a restart (an
  emulator run never got as far as adding one).
- Done 2026-12-22: PR #108 (APK 0.1.137), the phone's reschedule
  menus offer Today above Tomorrow, unless the item is due today.
  Not yet seen on a real phone.
- Done 2026-12-22: PR #109 (APK 0.1.138), "Put on app icon" moved
  into a menu behind a gear on the project's page. Not yet seen on
  a real phone.
- Done 2026-12-25: PR #118 (APK 0.1.151), tapping a phone reminder
  opens the item's editor; closing it leaves the app open. Android 15
  and older no longer bundle several reminders, as a tap on the
  bundle only opened the app. Android 16 always bundles them: open
  the bundle with its arrow, then tap one. Seen on Android 12, 15
  and 16 emulators, not yet on a real phone. To do by hand: delete
  the test branch `claude/notification-tap-check`.
- Done 2026-12-25: PR #119 (APK 0.1.155), a project can be a
  checklist: tick "Checklist" in its Edit dialog on the web. Its items
  stay out of Next and the counts, on the web and the phone. Since
  PR #122 (APK 0.1.161) the phone sets it too, under the gear on the
  project's page. To do by the owner: set it for a shopping list project.
  Needs a real phone: that menu item, that the project's items then
  leave Next, and that adding from the app icon still works.
- Done 2026-12-25: PR #121, the phone's Health page counts every kind
  of unsent change. PR #120, a home screen button that added by voice,
  was taken out again the same day, as the owner did not find it useful
  (DECISIONS.md, "Adding by voice"). To do by hand: delete the test
  branch `claude/voice-check`.
- Done 2026-12-26: PR #124 (APK 0.1.170), a reminder's Reschedule
  says the new date and whether it has synced, or why the item was
  not moved; "Next time it repeats" names its day in the menu.
  Seen on Android 12 and 15 emulators, not yet on a real phone. To do
  by hand: delete the test branch `claude/reschedule-notice-check`.
- Done 2026-12-26: PR #125 (APK 0.1.175), every action says what it
  did, on the phone and the web (DECISIONS.md, same day). Snooze says
  until when; Complete on a reminder shows "Completed" and the next
  date for six seconds. Seen on Android 12 and 15 emulators, not yet
  on a real phone. To do by hand: delete the test branches
  `claude/feedback-check`, `claude/lists-check` and
  `claude/answers-check`.
- The same audit found seven UX problems; the owner asked for all to
  be fixed. Done 2026-12-26: PR #126 (APK 0.1.179), Undo on the phone
  for Complete, Reschedule, Save and Delete; the editor asks before it
  drops typed edits; a swiped reminder says why it returned. Seen on
  Android 12 and 15 emulators, not yet on a real phone.
- Done 2026-12-26: PR #127 (APK 0.1.186), due time and priority in the
  phone's editor; search, Waiting for, Someday/maybe and Weekly review
  on the phone; a swiped reminder returns after one minute, every time,
  and none goes by itself after a day (DECISIONS.md, same day). Seen on
  emulators, not yet on a real phone.
- Done 2026-12-26: PR #128 (APK 0.1.190, web 0.1.469), the last of the
  UX audit: Snooze and Dismiss on the web quiet the phone, and Undo
  there rings it again; the web header fits a half-width window; the
  help on Today and Missed is folded. Checked on emulators and in a
  browser, not with a real phone or a real push. Branches to delete by
  hand: `claude/feedback-check`, `claude/lists-check`,
  `claude/answers-check`.
- Done 2026-12-26: PR #129 (web 0.1.471), the web shows priorities in
  the phone's colours: on a row's round button, and as a small ring by
  the priority's name in the review, on the item's page and in its
  editor. The orange is under 3:1 contrast on white, kept to match
  the phone.
- Done 2026-12-26: PR #130, no click on a row's complete button on
  the web is dropped (just after another completion, before the page
  is live, or as the connection drops), and its ring fills at once
  (DECISIONS.md, same day). Which of the three the owner hit is not
  known.
- Done 2026-12-27: PR #131 (web 0.1.478), open web pages show
  changes made on a phone or in another tab, without a reload: every
  list, the item editor and the weekly review (DECISIONS.md,
  2026-12-26). Tested in a browser with changes sent through the API,
  not yet with a real phone.
- Done 2026-12-27: PR #132, Nudge publishes two planning skills to
  Claude over `/mcp` (`plan-my-week`, `replan-today`), plus the
  `get_planning_guide` tool for chats that do not load skills. They
  are generic; the owner's own notes stay in planning-agent, which
  gets its own `/mcp` (its PR #113). `reschedule_tasks` takes 8 tasks
  at most. Not yet checked: Claude listing the skills, and a first
  planning session in Claude. The planner app stays until then.
- Done 2026-12-27: PR #133, a key used twice in the phone's change
  queue now fails, and the app says it could not save, where before
  the change was silently lost. The delivery log and the version 1
  to 2 migration still ignore conflicts, on purpose (see the PR).
  Unit tests only, not run on a real phone.
- Done 2026-12-28: PR #134 (web 0.1.490), Menu > API keys (`/keys`)
  makes, lists and revokes keys for programs, so the `token` command
  line is no longer needed for that. It also fixes the Phones and
  Delivery log tables on a phone, and a reminder test that could
  outrun the page. Not yet checked: the page signed in on the
  deployed app.
- Done 2026-12-28: PR #137 (APK 0.1.199), the phone's Missed tab is
  now Notifications: Active, Snoozed (until when) and Missed. Snoozes
  survive an app update: seen on Android 12 and 15 emulators, with the
  screen, not yet on a real phone.
- Done 2026-12-28: PR #138, the web's Missed page is Notifications too
  (`/notifications`; `/missed` leads there), with the same groups. Seen
  in Chromium on invented data; not with a real phone's snooze.
  To do by hand: delete the test branch `claude/notifications-check`.
- Done 2026-12-24: PR #116 (APK 0.1.147), phone reminders show a
  check mark instead of an alarm clock. Not yet seen on a real
  phone. Android may also show its own alarm symbol while a
  reminder waits (`setAlarmClock`), but many phones only do so in
  Quick Settings; the owner sees none on the status bar.

- Done 2026-12-22: PRs #110-#114, to bring the Fly bill well under
  $5: moved from Chicago to Virginia, paused after a few idle
  minutes (wakes in 0.8 s, measured live; 256 MB meant 14-16 s, so
  the owner went back to 512 MB), phones sync hourly (needs the
  phone app from that day or later). The "Machine report" workflow shows memory,
  sleeps and out-of-memory kills. Checked 2026-12-29: still pausing, no
  out-of-memory kill in its recent events, and the backup drill
  passed with changes made after the pausing began. The old
  Chicago volume was deleted the same day, with the owner's OK, by
  the "Delete old volume" workflow (PR #139). To do: read the real
  December bill. Not checked: the hourly sync on a real phone.

## Next up (M5)
1. Phone trial (step 6), with APK 0.1.94 or later and Todoist's
   reminders still on. No fixed length: the owner tests for as long
   as he feels he needs to (his choice, 2026-12-21). He answers
   reminders from the phone as usual and says if Todoist reminded
   him of something Nudge did not. The top line of `/deliveries`
   (PR #95) counts reminders shown within 2 minutes, late, or not
   shown. When he is satisfied, cancel Todoist.

## Blockers / open questions
- Play Protect flags app updates as harmful (sideloaded, own key);
  the owner installs anyway. Android developer verification for
  sideloaded apps may need a verified developer account (reported
  for 2027, unconfirmed).
- The app's signing key and password are in the project files
  (`android-signing/`). Keep a second copy offline: without the key
  the app can't be updated in place.
- Browser tests on CI flake now and then; rerun once before
  investigating.
