# Status

**Last updated:** 2026-12-20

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
- **Android app** (M5): syncs, lists, sets exact alarms with
  Complete, Snooze and Reschedule, gets push, has a Health page and
  a Room database. Since 2026-12-20 the server sends each repeating
  item's next dates (PR #90), and every change made on the phone
  (complete, move, quick add, edit, delete) goes into one queue,
  shows at once and is sent in order when there is a signal (PRs
  #91-#93). Repeat rules and reminders are still edited on the web.
  Needs a real phone: complete or move an item, quick add and edit
  in airplane mode, then reconnect and check the web.

## In progress
- Nothing from the architecture review. Done 2026-12-14: PR #80
  (sync check against restores; a new phone sign-in revokes the
  earlier `phone-*` tokens) and PR #81 (the "Backup restore drill"
  workflow, run by hand from the Actions tab). First drill run
  2026-12-14: integrity ok, the restored copy matched the live
  file's size and its newest change was the live one.
- Done 2026-12-14: PR #83, deferred items ("Defer until") show
  dimmed in Today's "Next seven days" with "from <day>" and no
  complete button; still left out of Overdue, Today and the count.

## Next up (M5)
1. One-week soak with no missed reminder, then cancel Todoist.
2. Follow-ups from the step-5 reviews: an optional `occurrence` on
   `PUT /api/items/{id}/due` (checked like complete and skip), read
   the item from a write's answer on the phone, and show changes the
   server refused instead of only dropping them.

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
