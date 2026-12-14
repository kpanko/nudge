# Status

**Last updated:** 2026-12-14

One page on where things stand. Keep it short: replace what is out
of date rather than adding to it. Lasting how-to notes are in
`docs/DEV-NOTES.md`; decisions and reasons in `DECISIONS.md`
(search it, don't read it whole); the old long STATUS.md is in git
history.

## Where things stand
- **Web app** (M0, M1, M3 done; M3.5 in daily use): deployed on
  Fly.io as `nudge-gtd`, one machine, SQLite on a volume, Litestream
  backup to Tigris. Every push to main that changes more than
  Markdown deploys once tests pass. `/healthz` shows the version.
- **Todoist import** (M4): done on production 2026-12-11 (live
  state, then the export's history). Reruns change nothing. M4's
  acceptance boxes in MILESTONES.md are not yet ticked.
- **planning-agent** (M6): switched to Nudge on 2026-12-11 (REST
  `/api/items` for its snapshot, `/mcp` for chat tools, every write
  confirmed). Its nightly replan is off by the owner's choice. Left
  for M6: tick the switch task (#55), a full planning session
  against Nudge, and cancelling Todoist.
- **Android app** (M5): first release out. It syncs, lists, sets
  exact alarms with Complete and Snooze, queues offline completions,
  signs in with Google through the server, and updates from the
  `android-latest` release. Delivery log and Missed reminders from
  it merged (PR #79). Alarm firing on the owner's phone is not yet
  confirmed.

## In progress
- Nothing from the architecture review. Done 2026-12-14: PR #80
  (sync check against restores; a new phone sign-in revokes the
  earlier `phone-*` tokens) and PR #81 (the "Backup restore drill"
  workflow, run by hand from the Actions tab). First drill run
  2026-12-14: integrity ok, the restored copy matched the live
  file's size and its newest change was the live one.
- PR #83: deferred items in Today's "Next seven days" are shown
  dimmed, "from <day>", no complete button; still left out of
  Overdue, Today and the count. Waiting for CodeRabbit and the
  owner's go-ahead to merge.

## Next up (M5, order agreed 2026-12-14)
1. Push (Firebase Cloud Messaging) for "sync now" and backup
   delivery. Until it exists, a reminder added on the web reaches
   the phone only at its next background sync (15 minutes or more),
   so keep Todoist reminders on.
2. Health page.
3. Room on the phone in place of the JSON files.
4. The server sends each repeating item's next date in the sync,
   instead of a recurrence engine in Kotlin.
5. Offline edits (quick add, schedule, editor) in one change queue.
6. One-week soak with no missed reminder, then cancel Todoist.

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
