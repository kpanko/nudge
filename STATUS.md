# Status

**Last updated:** 2026-12-12
**Current milestone:** M6 MCP server and cutover (started
2026-12-08); M4 awaits the owner's real imports; M3.5 awaits the
owner's acceptance after daily use; M5 Android app started
2026-12-12 (M2 done)

## In Progress
- M5, the Android app (started 2026-12-12, thread "Start the Nudge
  Android app"). M2 is done: the owner sideloaded the alarm spike,
  reported it works, and skipped the long Doze, airplane and reboot
  checks (MILESTONES.md M2). PR #8 (the spike) was merged on
  2026-12-12 at the owner's choice. A workflow to build
  the spike APK in Actions (PR #68) was closed unmerged once the
  owner had already installed it. First M5 task done:
  `testdata/recurrence-cases.json`, run by
  `SharedRecurrenceCasesTests` (DECISIONS.md, 2026-12-12; PR #69,
  merged). `GET /api/sync` merged in PR #70 (DECISIONS.md, "Sync
  reads the change log"). PR #73 (the app under `android/`:
  sign in, sync, lists, APK workflow) and PR #75 (alarms with
  Complete and Snooze) merged 2026-12-12 at the owner's choice.
  One CodeRabbit finding on #75 was left as is: if the phone fails
  to save its firings and the next sync also fails, a completed
  reminder can show once more. Signing secrets set and Node 24
  actions (PR #76) on 2026-12-13. PR #77 (merged 2026-12-13): signed
  main builds publish to release `android-latest` (fixed link
  `releases/download/android-latest/nudge.apk`), and the app shows
  an Update button when a newer build is out. PR #78 (merged
  2026-12-13): the app signs in with Google through the server
  (`/phone/signin`, PKCE code exchange at `/phone/token`, which
  makes a `phone-...` API token); the API token field stays as a
  fallback (DECISIONS.md, 2026-12-13). The owner updated the app
  and signed in with Google on his phone (2026-12-13). Alarm firing
  is still unverified until a reminder fires on his phone. Plan for
  the rest of M5 drafted 2026-12-13 for the owner's go-ahead: delivery
  log and Missed reminders, health page, Kotlin recurrence engine,
  offline edits (schedule, quick add, editor), FCM push, soak. Play Protect
  called the 0.1.30 update harmful (new key, not from Play); the
  owner installed it anyway. Likely a false alarm; options are
  "send for scan" on the warning or Google's Play Protect appeal.
  Watch Android developer verification for sideloaded apps
  (reported as global in 2027, unconfirmed): may need a verified
  developer account.
- Durations and deadlines (owner's decision, 2026-12-11, before the
  real import): branch `claude/project-thread-npxr4g`, not yet a PR.
  `Item.Duration` (minutes, 1 to 10080) and `Item.Deadline` (a day),
  with a migration, REST, MCP (`duration`, `duration_unit`,
  `deadline_date`), the item page and row facts, and the importer
  bringing Todoist's duration and deadline onto them (and taking
  the old "Deadline in Todoist" notes line out). Design: DECISIONS.md,
  2026-12-11 "Durations and deadlines". A trial import of the
  owner's account on a scratch database (kept outside the repo)
  matched an earlier trial except the 2 durations and 2 deadlines
  now on their fields; reruns changed nothing. Rerunning over a
  database made by the old importer moved the two deadlines out of
  the notes. Not deployed; the real import waits for it.
- Repeat rule shown as Custom (owner's report, 2026-12-09): PR #58,
  branch `claude/repeat-rule-weekday`, no issue. A weekly rule on a
  weekday other than the due date's (or with no due date) matched no
  preset and showed as Custom with its raw RRULE; the rule's own
  "every week" / "every 2 weeks" preset is now offered and selected,
  and the Custom rule field links to the icalendar.org RRULE
  reference and lists the parts Nudge reads (DECISIONS.md,
  2026-12-09). CI passed and CodeRabbit had no actionable comments
  on b7b7d88; main (with #57) was then merged in (71d5c59, the
  DECISIONS.md conflict kept both entries), Core 230 and Web 1438
  passed locally; CI passed on 71d5c59. Merged on 2026-12-09 with a
  merge commit (c7a8576) at the owner's go-ahead. Deployed: on
  2026-12-10 `/healthz` answered 0.1.201, commit d348daa (PR #60),
  which includes c7a8576. Not
  tried on the deployed app.
  https://github.com/kpanko/nudge/pull/58
- Date and time pickers after Todoist's scheduler, merged and
  deployed on 2026-12-10 (0.1.201, d348daa). Typed words, quick
  choices and a Monday-first calendar for dates; typed times and a
  quarter-hour list for times. In every date and time field: the
  rows' date menu, due date and time, Defer until (item page and
  inbox Organize) and repeat Starting. Design: DECISIONS.md,
  2026-12-09. CodeRabbit did not review; merged on CI and own
  review. Not checked: a real phone, Safari or Firefox. Todoist's
  scheduler was read from its help page, not seen live (the
  Todoist session in the browser had expired); look again once
  the owner signs in there.
  https://github.com/kpanko/nudge/pull/60
- M6, MCP server and cutover, started on 2026-12-08. Design:
  DECISIONS.md, 2026-12-08 "MCP server design". A survey found that
  planning-agent does not use MCP: it imports a copy of todoist-mcp's
  functions and calls Todoist in process, and its context snapshot
  and nightly replan call Todoist directly. Issues: #54 (the MCP
  server), #55 (switch planning-agent, a code change in
  kpanko/planning-agent), #56 (import Todoist's `no_reschedule`
  label as `doNotAutoReschedule`, before the owner's real import).
  - #56: PR open (2026-12-11). The state import sets
    `doNotAutoReschedule` from the label and no longer makes it a
    context (DECISIONS.md, 2026-12-11).
  - #54: PR #57 merged on 2026-12-09 with a merge commit (92ff60e);
    #54 closed, its M6 task ticked. Deployed: `/healthz` answered
    0.1.192, commit 92ff60e (no migration); the deployed `/mcp`
    answers 401 without a token. `/mcp` in the web app (official C#
    SDK, Streamable HTTP, stateless), API tokens only,
    planning-agent's nine tool names and text format; writes go
    through `WriteRunner` like the REST API's. An independent review
    found five issues (fixed in 2f8caca); CodeRabbit's five comments
    were fixed in b300dd9, each with a test that fails without the
    fix, threads answered and resolved (DECISIONS.md, 2026-12-09
    "MCP server: answers to CodeRabbit's review (#54)"): refusals
    (finished item, p1 for `reschedule_tasks`) checked again inside
    the write's transaction, one clock reading for `find_tasks`,
    contexts differing only in non-ASCII case told apart, filter
    names keep inner spaces. Locally at b300dd9 Core 230 and Web 1432
    passed; CI passed. Not yet tried with a token on the deployed
    app, nor from planning-agent (#55).
    https://github.com/kpanko/nudge/pull/57
  - Flaky browser test found on PR #57 (also fails on main):
    `ReminderAlertTests.Alert_ComesDueWhileThePageIsOpen`. Its clock
    starts before the host and browser launch and the reminder is due
    3 s later; when setup takes over about 4 s the page sees "next
    due" already passed and waits a minute, past the 15 s wait.
    Fixed in the test only by PR #61 (merge 365f16f, 2026-12-09):
    6 of 6 cold runs passed; CodeRabbit did not review (limit).
    https://github.com/kpanko/nudge/pull/61
- M4, Todoist import, started on 2026-12-07. Issues #45 (recurrence
  translator), #46 (state import from the live account), #47
  (history from the export), #48 (completions since the export),
  built in that order, one PR each. Design: DECISIONS.md,
  2026-12-07 "Todoist importer design". Running the imports on the
  deployed app is the owner's step (Todoist token, uploading the
  zip); the commands do a dry run unless given `--apply`.
  - #46: PR #50 merged on 2026-12-07 with a merge commit (0d88b06);
    #46 closed and ticked. Deployed: `/healthz` answered 0.1.173,
    commit 0d88b06, so the `TodoistLinks` migration ran. CodeRabbit's
    14 comments: 13 fixed in 6890fe2, each with a test, threads
    answered and resolved; one declined (an interval rule Todoist
    moved runs from the new date, as Todoist's help says), its
    thread answered and left open. An independent review of 6890fe2
    found a label bug and a likely one, fixed in 29ae2f6 with tests.
    At 29ae2f6 locally Core 228 and Web 1299 passed (browser tests
    not run); CI passed. Not yet run against the real Todoist API.
    Next, the owner's step: a dry run over `fly ssh console` (steps
    in the PR), read the report, then `--apply`.
    https://github.com/kpanko/nudge/pull/50
  - #47 (history from the export): PR #51 merged on 2026-12-07
    with a merge commit (fb42df6); #47 closed and ticked. Deployed:
    `/healthz` answered 0.1.176, commit fb42df6 (no migration).
    Command `import todoist-history ZIP [--apply]`; refuses until
    the state import has been applied. Choices in DECISIONS.md,
    2026-12-07 "History import details (#47)" (finished items for
    gone tasks, lost all-digit ids grouped by title, one-minute
    same-completion rule). An independent review found two defects:
    UTC due days (fixed) and a possible double completion when the
    state import later finds a history-imported task gone (cannot
    happen with this export; #48 must check). CodeRabbit's two
    comments (a null task id; a repeat after a take-back) fixed in
    2105e33 with tests, threads answered and resolved; CI passed.
    Locally at 2105e33 Core 230 and Web 1324 passed (browser tests
    not run). A dry run on the real export on a scratch database
    (no links) read 7,919 events and would record 7,848 completions
    on 1,432 finished items, in about 12 s. Not yet run on the
    deployed app.
    https://github.com/kpanko/nudge/pull/51
    Owner's step, after the state import's `--apply`: upload the zip
    to `/tmp`, dry run, then `--apply`, then delete the zip.
  - #48 (completions since the export): PR #52 merged on 2026-12-08
    with a merge commit (7538c56); #48 closed and ticked, so every M4
    task is ticked. M4 stays `in-progress`: its acceptance criteria
    need the real imports. Deployed: `/healthz` answered 0.1.188,
    commit 7538c56 (no migration). Every `import todoist` run now
    also reads the activity log (from 15 Nov 2026) and brings its
    completions in, in the same change, after the state import.
    Choices in DECISIONS.md, 2026-12-07 "Completions since the
    export (#48)". Two independent reviews found six defects and
    CodeRabbit three more (a dense hour of the log, a postponed
    occurrence done in both apps, export notes for finished items
    made from the log); all fixed with tests, threads answered and
    resolved. Before merging, main (with PR #53) was merged into the
    branch (abc9b51); the one conflict, in DECISIONS.md, kept both
    entries. Locally at abc9b51 Core 230 and Web 1365 passed
    (browser tests not run). CI on the merge commit first failed in
    an unrelated browser test (`ItemDialogTests.ModifiedClick_
    OpensTheItemsPage`, a 30 s wait for a new page; same tree passed
    on the PR) and passed on a rerun. Not run against the real
    Todoist API: the owner's dry run is the first contact (check the
    "Completions since 15 Nov 2026: events N" line; `events 0` means
    the query form is wrong).
    https://github.com/kpanko/nudge/pull/52
- UX polish from issue #28: done; #28 closed on 2026-12-07 with a
  summary comment. Fuller Organize (item 4) was dropped as covered;
  batch 3 became six M3.5 tasks (DECISIONS.md 2026-12-07), all
  merged: #37, #38, #39, #40, #41 and #43 (keyboard shortcuts,
  merge 6f3864d; CI had not started on its last push, and closing
  and reopening the PR started it).
  - Todoist's shortcuts were observed on 2026-12-07
    (`TODOIST-REFERENCE.md`, Keyboard shortcuts): `q`, `Ctrl K`,
    Up/`k`, Down/`j`, `e`, `t`, Enter and `?` match. Todoist's focus
    wraps at the ends of the list, so PR #44 (merge 9eef1bc) made
    Nudge's wrap too; `t`'s focus and the extra `/` are kept
    (DECISIONS.md, "Keyboard shortcuts checked against Todoist").
    https://github.com/kpanko/nudge/pull/44
    CI passed; CodeRabbit had no actionable comments. Locally: Core
    102, Web 1250, browser 98 passed (run alone; beside the Web
    tests, 4 unrelated browser tests timed out at about 50 s and
    passed on a rerun). Deployed: `/healthz` answered 0.1.168,
    commit 9eef1bc. Not tried on the deployed app.
  - Every M3.5 task is ticked; the acceptance criteria stay the
    owner's to tick after daily use, so M3.5 stays `in-progress`.
- Working mode from 2026-12-05: the owner no longer reviews PRs or
  answers their choices, and merging does not need them. UX calls
  are settled by Todoist's behaviour (`TODOIST-REFERENCE.md`; the
  owner's Todoist session is signed in to in the built-in browser,
  for reading only) and recorded in DECISIONS.md.
- M3.5 "Item details edited in place", PR #26, merged on
  2026-12-05 with a merge commit (5942b99) at the owner's request.
  Before that, main (with #24) was merged into the branch (57b3aab):
  the one conflict, in `App.razor`, kept both `<script>` lines.
  At 57b3aab locally: Core 102, Web 918, browser 47 passed; CI
  passed. Deployed: on 2026-12-05 `/healthz` answered version
  0.1.119, commit 5942b99, and pages load both `ItemLive` and
  `version-check.js`. The item page itself was not tried on the
  deployed app. The CodeRabbit "AI-generated" marker in 7ea1293's message
  stays in history (merge commit chosen). All M3.5 tasks are now
  ticked; the acceptance criteria are the owner's to tick after
  daily use, so M3.5 stays `in-progress`.
  https://github.com/kpanko/nudge/pull/26
  The item page is a static shell around an Interactive Server
  island (`ItemLive`) that saves each field on its own (selects,
  dates and checkbox on change; title on blur or Enter; notes on
  blur), sending only the changed field, through `WebWrites`, with
  one Undo bar entry per save. Saves, buttons and Undo wait in one
  queue. Delete stays a posted form. The PR ticks the task in
  MILESTONES.md, which leaves no open M3.5 task; the acceptance
  criteria are still the owner's to tick after daily use.
  Seven choices to confirm are in the PR and in DECISIONS.md
  (2026-12-03), plus one known exception: changing the repeat Mode
  sends the page's shown rule, so a stale page can put back a rule
  changed elsewhere.
  The posted-form tests of the page were ported to drive the same
  edits; the PR has an old-to-new table. Both named M1 tests keep
  their assertions word for word. An independent review found two
  bugs (a button or Undo click during a save was dropped; a Mode
  change after picking Custom was dropped) and four refusal tests
  that no longer checked the page; all fixed in 99246d1, with a
  browser test for each refusal. Locally 1057 of 1057 passed with
  browser tests (Core 102, Web 913, UiTests 42).
  CodeRabbit then left 10 comments and 5 follow-ups; all are fixed
  (93ea44b, 7d276e4) and the threads answered. CodeRabbit's own
  autofix pushed 7ea1293, merged in 9d16ce4; its commit message
  carries a CodeRabbit "AI-generated" marker that only a force-push
  or a squash merge removes: the owner's call when merging. 7d276e4
  also runs every in-place write (inbox and next actions too) off
  the circuit's thread, because SQLite blocks it and typing made
  during a save was lost; an independent review found that safe
  (each write and read opens its own scope). Locally at 9d16ce4:
  Core 102, Web 917, browser 47 passed (one browser test needed a
  rerun). Not tested: a failed fresh read before a repeat save.
  Not verified: a phone, the deployed app.
- M3.5 "Completion history", PR #25, merged on 2026-12-03 with a
  merge commit (e58d47e) at the owner's request. CI passed on the PR
  and CodeRabbit had no actionable comments. Deployed: on
  2026-12-03 `/healthz` answered version 0.1.109, commit e58d47e,
  so the `CompletionHistory` migration ran on the deployed
  database and the app started. The app itself was not looked at.
  https://github.com/kpanko/nudge/pull/25
  Every `Item.Complete` appends a `Completion` row (item, occurrence
  date, due date, completed at) in the same change; undo removes it
  through the change log. Storage and tests only, no API or UI.
  Core 102 and Web 909 tests passed locally (27 browser tests
  skipped). An independent review found one bug
  (a same-day completion after a reschedule was swallowed), fixed in
  e1f5b25. Choices to confirm are listed in the PR and in
  DECISIONS.md (2026-12-02), above all the extra same-day skip for
  after-completion items. Not verified: the migration on a file
  database or the deployed app.
- PR #26: after the 2026-12-03 status update, fb1ddcc (a browser
  test holds the reminder save while typing) was pushed and one
  more CodeRabbit thread answered (a 500 ms wait kept, no test hook
  in production code).
- M3.5 "Quick add with date words", PR #23, merged on 2026-12-01
  with a merge commit (160eef1) at the owner's request; CI passed at
  9b81a39. Deployed (the 2026-12-03 deploy of e58d47e carries
  it); not yet tried on the deployed app. https://github.com/kpanko/nudge/pull/23
  It supersedes PR #19, closed unmerged on 2026-12-01 with a
  comment pointing to #23: `CapturePhrase` and its tests are carried
  over, `capture.js` is replaced by `CaptureBox.razor` and
  `CaptureBox.razor.js`, used by the inbox (in place) and the
  header's quick-add (still a posted form). Both CodeRabbit findings
  on #19 are fixed and tested (see DECISIONS.md, 2026-12-01). An
  independent review of ffcf263 found four more, all fixed in the
  next commit: the page and server disagreed on some non-ASCII
  input (U+0085, U+FEFF, the Kelvin sign); a refused web write
  logged the change description, which can now name a title; a
  dismissal held as a plain prefix ("every week" covered
  "every weekday"); and a backspace in an IME composition or that
  could not be cancelled was taken as a dismissal. CodeRabbit's one
  comment on #23 (an "every weekday" capture at the weekend started
  the series on a weekend day) is fixed in 9b81a39, answered and
  resolved. The choices to confirm are under "Blockers / Open
  Questions".
  - One local run of Nudge.Web.Tests at 9b81a39 took 28 minutes
    and had 2 failures (names not printed); the rerun passed all
    901 in 5 minutes, and CI passed. Probably timeouts on a slow
    machine, not confirmed.
  - Not verified: a phone keyboard (Gboard and others, IME
    composition), and the deployed app.
- M3.5, PR #20 merged (c79743d) on 2026-12-01 and deployed with
  PR #21: on 2026-12-01 `/healthz` on the deployed app answered
  version 0.1.100, commit 0ef0eac (CI run 100). The in-place lists
  themselves were not looked at on the deployed app. Next the owner uses the
  inbox and next actions for a few days and reports what feels
  wrong; that decides the rest of M3.5. The M3.5 acceptance
  criteria are left for the owner to tick after that use.
  - Not verified: a real phone, the deployed app behind Fly's proxy
    (long-polling fallback, what a deploy restart shows).
- M1. All six tasks are on main: PR #6 was merged on 2026-11-15
  with a merge commit (359a633), which brought #2, #3, #4 and #5
  with it. M1 is `done` as of 2026-11-15: the owner approved the
  deploy, made the first API token on the server, and called the
  deployed API with it (200).
  - CI passed on #6 at 97d9e48 before the merge. Nobody reviewed
    #4, #5 or #6: CodeRabbit skipped them. Its three comments on
    #2 and #3 are fixed in the merge but not answered on GitHub
    (see "Blockers / Open Questions").
- The owner did not follow the work of 2026-11-13, 2026-11-14 and
  2026-11-15 as it was done. Everything needed to review it is in
  this file, in the six pull request descriptions, and in the
  DECISIONS.md entries of those three dates.
- M2, the Kotlin alarm spike: built, PR #8 is open and not merged
  (branch `m2-kotlin-alarm-spike`). On 2026-11-22 main was merged
  into it (b6a2b91). Only DECISIONS.md conflicted, and both sides
  were kept. CI passes at b6a2b91 and the PR merges cleanly. The
  release APK builds from it.
  https://github.com/kpanko/nudge/pull/8
  CodeRabbit left three minor comments, fixed in 017da13 and
  answered on the pull request (see 67 and 68 under "Blockers /
  Open Questions"). One thread is still open: another app could
  send `QUICKBOOT_POWERON` to the exported boot receiver, causing a
  false boot log line and a restore. This was not tested. The owner
  has to accept that for a throwaway spike or ask for a fix. The
  owner said on 2026-11-15 they will review the PR before it is
  merged; it has not been approved yet.
  The first M2 task is ticked in MILESTONES.md on that branch, not
  on main yet. The second task is the owner's: sideload the APK
  and run the checklist in `spikes/AlarmSpikeKotlin/README.md` on
  the phone. Every M2 acceptance criterion is still open until
  then. See "Recently Completed" and "Key Context" for what the
  spike is and what was checked.
- M3, the web UI: built on 2026-11-15 and 2026-11-16 as three
  stacked pull requests, #9, #10 and #11, all merged on 2026-11-22.
  #9 went to `main`, but #10 and #11 went into `m3-ui-shell-auth`,
  so the first deploy had only the sign-in shell. At the owner's
  request that branch was merged directly into `main` (0b0e78c),
  without another pull request. The build was clean and 678 tests
  passed locally on the merge; the browser test runs in CI. The
  repository now deletes branches after a merge.
  https://github.com/kpanko/nudge/pull/9
  https://github.com/kpanko/nudge/pull/10
  https://github.com/kpanko/nudge/pull/11
  The owner approved the deploy. M3 is `done` as of 2026-11-22: on
  the deployed app the owner signed in with Google, then set
  `Nudge__Owner__Email` to another address and was refused, then
  restored it and signed in again. No second Google account was
  used. Choices 69 to 102
  under "Blockers / Open Questions" and the DECISIONS.md entries of
  2026-11-16 explain the design; each pull request description has
  what was checked and its review comments.
- Before the Kotlin spike: on 2026-11-15
  the owner decided the Android app will be Kotlin, offline-first
  (see DECISIONS.md under that date), so the spike was
  rebuilt as a bare Kotlin app. The MAUI spike, PR #7, was closed
  without merging; its branch `m2-alarm-spike` still exists, and
  its checklist in `spikes/AlarmSpike/README.md` there can be
  reused. Everything further down in this file about the MAUI
  spike describes that closed branch.
  https://github.com/kpanko/nudge/pull/7

### The deploy
Since 2026-12-01 every push to main that changes more than Markdown
deploys as soon as its tests pass: the owner turned off the
approval of the `production` environment. Startup applies any
pending migrations to the production database at `/data/nudge.db`.

### Must be done by hand
- Done on 2026-11-15: the owner's time zone is staged as a Fly
  secret and applies on the next deploy. The command, with the
  owner's IANA id (`Europe/London` is only an example):

  ```bash
  fly secrets set Nudge__TimeZone=Europe/London --app nudge-gtd --stage
  ```

  `--stage` keeps it for the next deploy without restarting the
  running machine. It is not in `fly.toml` because the repository
  is public. Without it the new machine exits at startup with "Set
  Nudge:TimeZone (environment variable Nudge__TimeZone) to the
  owner's IANA time zone ...", which `fly logs` shows, and the
  health check never passes. Locally, `Nudge__TimeZone` does the
  same for `dotnet run` and `docker run -e`; in Development the
  machine's own zone is used when it is unset.
- Done on 2026-11-15 (the owner made the `planning-agent` token
  and a call with it returned 200). For another token: after the
  first deploy that contains #6, make a token on the
  server. It is printed once, on stdout; store it where the client
  will read it (a password manager, the MCP server's secret):

  ```bash
  fly ssh console --app nudge-gtd -C "dotnet /app/Nudge.Web.dll token create planning-agent"
  ```

  Run it only after the new version has finished starting (the
  health check passes): on a database with a migration still
  pending the command refuses and changes nothing. The first line
  on stderr reads `Database: /data/nudge.db`. If it names another
  file and says there is no database there, the session lacks the
  image's `ConnectionStrings__Nudge`; nothing was created. Open a
  shell with `fly ssh console --app nudge-gtd` and run it there as

  ```sh
  ConnectionStrings__Nudge='Data Source=/data/nudge.db' dotnet /app/Nudge.Web.dll token create planning-agent
  ```

  Then check it with `curl -H "Authorization: Bearer <token>"
  https://nudge-gtd.fly.dev/api/items` (200; without the header,
  401). `token list` shows the tokens; `token revoke <name-or-id>`
  stops one at once. Names are never reused, revoked ones included.
- If only #5 is deployed, before #6, the API is open to anyone who
  can reach the app. Do not put real data in before #6 is deployed.
- M3 sign-in: all done on 2026-11-22; kept for a rebuild. Until
  these are done the web UI stays locked ("Sign-in
  is not configured") and the API is unaffected:
  1. In Google Cloud Console, create an OAuth client of type "Web
     application" with the authorized redirect URI
     `https://nudge-gtd.fly.dev/signin-google`.
  2. Set the secrets (the values are the owner's; nothing is
     committed):

     ```bash
     fly secrets set --app nudge-gtd \
       Nudge__Google__ClientId=... \
       Nudge__Google__ClientSecret=... \
       Nudge__Owner__Email=...
     ```

     Optionally also `Nudge__Owner__Subject`, the account's Google
     id, to pin it further.
  3. Nothing to set for the Data Protection keys:
     `Nudge__DataProtection__KeysPath = "/data/keys"` is in the
     `[env]` section of `fly.toml` in #9.
  4. Approve the deploy.
  5. Sign in at https://nudge-gtd.fly.dev/ with the owner's
     account, and check that another account is refused.

## Recently Completed
- Reminders in the web UI (M3.5), asked for by the owner on
  2026-12-08: PR #53 merged on 2026-12-09 with a merge commit
  (285c9dc). CI passed; every CodeRabbit finding fixed or answered
  and its threads resolved. Deployed: `/healthz` answered 0.1.186,
  commit 285c9dc.
  https://github.com/kpanko/nudge/pull/53
  An alert at the top of any open signed-in page for a reminder
  that came due in the last day, and a browser notification if
  allowed (no Web Push), with Complete (same `WebWrites` completion
  as a list row, with Undo), Snooze and Dismiss. Snooze and Dismiss
  are kept in the browser, changed under a Web Lock across tabs.
  Design in DECISIONS.md, 2026-12-08 "Reminders alert in the web
  UI"; VISION.md's "phone is the only channel" line changed with
  the owner's agreement.
  - Tests at merge: Core 230, Web 1343, browser 106 passed. Verify
    run: PASS 28, FAIL 0.
  - Not verified, for the owner: allow notifications on the
    deployed site and check one arrives from a tab in the
    background; real Google sign-in unchanged.
  - The environment's setup script failed on `dotnet restore`
    (a stale NuGet index); it now retries without the HTTP cache
    and no longer stops the rest of the setup. Unproven until a
    fresh session starts.
- M4 #45, the `TodoistRecurrence` translator: PR #49 merged on
  2026-12-07 with a merge commit (7978ea3). CI passed; CodeRabbit
  was rate-limited and did not review, so it was merged on CI and an
  independent review (whose findings were fixed). All 41 distinct
  repeating due strings in the owner's export translate (checked
  locally, never committed). https://github.com/kpanko/nudge/pull/49
- Search items by title and notes (#28 item 10, M3.5 task 5), PR
  #41, merged on 2026-12-07 with a merge commit (9716baf). CI and
  CodeRabbit passed on the PR; CodeRabbit's two minor comments were
  answered (one fixed in e2c386e, one left as a known cosmetic
  edge). Deployed: `/healthz` answered 0.1.161, commit 9716baf;
  not tried on the deployed app or a phone.
  https://github.com/kpanko/nudge/pull/41
  "Search" is the first navigation link (and in the phone bottom
  bar, now six items) and opens `/search`: results as you type,
  `?q=` kept in the address, every word in title or notes, open
  items only, matching projects first, live rows through
  `WebWrites`, at most 50. Design in DECISIONS.md 2026-12-07
  "Search items by title and notes".
  After the merge, main's CI failed once:
  `SearchTests.Desktop_SearchIsTheFirstView` timed out waiting for
  the search page to go live, after clicking Search before Today's
  circuit was up. A rerun of the failed job passed and deployed.
  The test fix (wait for Today to be live before clicking, as the
  other navigation tests do) is PR #42, merged on 2026-12-07
  (215a7f2) after CI passed and CodeRabbit had no comments. On main
  an older test, `ItemDialogTests.ModifiedClick_OpensTheItemsPage`,
  then timed out once waiting for its new tab; a rerun passed and
  deployed (`/healthz` 0.1.163, commit 215a7f2). Not verified:
  whether a real click in the first moment after a page loads can
  leave the search page static (its GET form still works).
  https://github.com/kpanko/nudge/pull/42
- Rename, move and delete a project from its page (#28 item 9),
  PR #40, merged on 2026-12-07 with a merge commit (16a9a9c) after
  CI passed; CodeRabbit was rate-limited and did not review (noted
  on the PR). Deployed (`/healthz` answered 0.1.158, commit
  16a9a9c); not tried on the deployed app.
  https://github.com/kpanko/nudge/pull/40
  A "Project options" menu on the project page with Edit (Name and
  Parent project, sending only what changed) and Delete (lists the
  sub-projects, says it can be undone, then goes to the parent or
  Projects with the Undo notice). The header (`ProjectHead.razor`)
  is inside the live list and re-read after each write and Undo.
  Todoist's dialogs were observed on 2026-12-07 (cancelled, nothing
  changed); decisions in DECISIONS.md, 2026-12-07, and
  `TODOIST-REFERENCE.md`, "Project options". Locally Core 102,
  Web 1223, browser 86 passed. An independent review found nothing
  serious. Left as is (listed in the PR): after a delete elsewhere
  the header keeps the loaded name and the menu stays enabled (the
  server refuses); a parameter-driven re-read can briefly show an
  older state; no test pins that a no-change Save writes nothing.
- Project pages in place (#28 item 9), PR #39, merged on
  2026-12-07 with a merge commit (011f75a) after CI passed and
  CodeRabbit had no actionable comments; deployed (`/healthz`
  answered 0.1.156, commit 011f75a). The project page itself was
  not tried on the deployed app.
  https://github.com/kpanko/nudge/pull/39
  A project's items are a live list (`ProjectLive`): complete, date
  menu, Undo and the item dialog; rows don't name the project; a
  "New item" capture files a next action into the project
  (`WebWrites.CaptureIntoProjectAsync`); the header's quick-add is
  hidden there. Decisions in DECISIONS.md, 2026-12-06.
  - The web form copy of the first named M1 test
    (`UiOperationTests.CompletingARepeatingItem_AdvancesItExactlyOnce`)
    now posts the waiting list's rows: only its setup changed,
    every assertion word for word; a browser test repeats it on
    the live project page.
  - Left as is: a capture refused because the project was deleted
    elsewhere shows the API's message with the project's id.
- Lighter navigation (#28 item 8), PR #38, merged on 2026-12-07
  with a merge commit (0cf31b7) after CI passed and CodeRabbit had
  no actionable comments; deployed (`/healthz` answered 0.1.154,
  commit 0cf31b7). https://github.com/kpanko/nudge/pull/38
  Changes and Sign out are in a "Menu" in the header; on a phone the
  views are a bottom bar (Today, Inbox, Next, Projects, More, which
  opens Waiting, Someday, Review and Missed and turns red with
  Missed's count); `/` shows Today and Inbox is at `/inbox` only.
  `menus.js` opens and closes both menus. Todoist's web app has no
  phone bottom bar; its phone app does, and #28 asked for one
  (DECISIONS.md, 2026-12-06; `TODOIST-REFERENCE.md`, Navigation).
  Locally Core 102, Web 1207, browser 81 passed. An independent
  review's two minor findings were fixed; a tap on More in the
  moment before a live page connects can be lost (left as is).
  In one run of both web test projects at once, two browser tests
  timed out after about 2 minutes and passed alone: run the test
  projects one after another. Not verified: a real phone, the
  navigation on the deployed app.
- Live counts in the navigation (#28 item 8), PR #37, merged on
  2026-12-07 with a merge commit (874056c) at the owner's go, after
  CI passed; deployed (`/healthz` answered 0.1.152, commit 874056c).
  https://github.com/kpanko/nudge/pull/37
  `ViewsNav` shows counts beside Today, Inbox and Missed (Missed red
  when not zero). It is interactive only on `[UpdatesInPlace]` pages
  and follows each write there through a circuit-scoped
  `WriteSignal`, and reads again once a minute. Locally Core 102,
  Web 1191, browser 79 passed; verify skill 23 PASS, 0 FAIL. An
  independent review's five findings were fixed before merge.
  Not verified: the once-a-minute read, a phone, the counts on the
  deployed app. The PR description carries a "Generated by Claude
  Code" footer that the GitHub tooling puts back on every edit; the
  owner can remove it on GitHub.
- On 2026-12-07 Fuller Organize (#28 item 4) was dropped as covered,
  and batch 3 of #28 was planned as six tasks (DECISIONS.md).
- Item editor in a dialog over the lists, PR #36, merged on
  2026-12-06 with a merge commit (8ea4940) at the owner's request,
  after CI passed (CodeRabbit skipped it: not triggered).
  Deployed: on 2026-12-06 `/healthz` answered version 0.1.150,
  commit 8ea4940 (CI run 150, test and deploy passed).
  https://github.com/kpanko/nudge/pull/36
  A plain click on a title in Inbox, Next actions or Today opens
  the item in a modal dialog (full screen on a phone) at
  `<list>#item-<id>`; Back closes it, arrows step through the list.
  `ItemLive` is now two columns with Defer, Repeat and Reminders
  folded, on the item's page too. Design and choices: DECISIONS.md
  2026-12-06 "The item editor in a dialog over the lists". Locally
  Core 102, Web 1176, browser 76 passed; /verify 48 PASS, 0 FAIL,
  65 browser tests on the test host. An independent review found
  five bugs (Back after leaving a list, Back during a slow
  navigation, double click, a list at ?change=, the dialog over the
  reconnect banner), all fixed in f385c09 with a test each. Not
  verified: a real phone, Safari and Firefox, screen readers, the
  dialog on the deployed app. The PR body ends with a "Generated by
  Claude Code" footer the GitHub tool adds on every write; the owner
  can delete it on GitHub.
- Looking around the seeded data, PR #35, merged on 2026-12-06
  with a merge commit (db92569) after CI passed.
  `dotnet run --project tests/Nudge.Web.UiTests` starts the browser
  tests' host (fake Google) on an empty database,
  seeds it with the verify skill's own seed through the API
  (`look.sh`, `nv_look_seed`; the data stays defined once, in
  `seed.sh`), prints an address on `http://127.0.0.1` and stays up
  until Ctrl+C or a stop file. Plain HTTP behind a stand-in for
  Fly's proxy, so the desktop app's built-in browser signs in with
  no clicks. It is the test host: nothing seen there is evidence
  about the launched app. SKILL.md "Looking around"; DECISIONS.md
  2026-12-06 "Looking around the seeded data". Checked on Windows in
  the built-in browser: signed in, Today view Overdue 2, Today 3,
  Next seven days 8, a completion and sign-out and in worked.
  `dotnet build` 0 warnings; CI ran all tests with the browser tests
  and passed. Locally, full parallel runs time out three browser
  tests at 30 s under load (the browser tests alone pass 65/65);
  not caused by this change, but a full local run on this machine
  is not a reliable signal. An independent review (8 risks and
  nits) and CodeRabbit (2: an inherited `ConnectionStrings`
  variable, a bash that cannot start) were all fixed and answered.
- The `/verify` skill (`.claude/skills/verify/`), PR #34, merged on
  2026-12-06 with a merge commit (fe78105) after CI passed. It
  replaces PR #12, closed: #12's branch had a commit with AI
  attribution trailers, reworded in #34 (same tree) so that a merge
  commit could be used. The skill publishes the app, runs it on a
  scratch database on 127.0.0.1, and now seeds it through the REST
  API with 29 invented items (`nv_seed`, `seed-data.md`; dates
  relative to the owner's today, so the Today view always has
  overdue, today and week rows). DECISIONS.md 2026-12-06 has the
  design. New features for the Today view and quick dates and for
  the in-place web UI; `nv_ui_smoke` takes a test filter. Checked
  on Windows at cdd101b: every journey with the seed and the
  Today and in-place browser tests, PASS=149 FAIL=0 UNVERIFIED=1
  (real Google sign-in) TEST-HOST=2; all 65 browser tests passed;
  `dotnet build` 0 warnings; Core 102 and Web 1176 passed. A decoy
  database passed in through the environment stayed byte-identical.
  An independent review (7 findings) and CodeRabbit (19) were fixed
  or answered; the two left open are the journeys' fixed 2030
  dates, which must move to later years before 2030. CodeRabbit's
  replies after cdd101b named three more failure-of-a-failure edge
  cases in the skill's own scripts, not fixed: a seed validation
  failure goes uncounted if `results.tsv` cannot be written; the
  pre-launch `_nv_save_state` in `lib.sh` is not checked; a file
  name with a newline can make `_nv_fingerprint` skip a file.
  Not verified:
  the seed on Linux; the seeded data in the signed-in pages (the
  launched app's pages stay locked).
  https://github.com/kpanko/nudge/pull/34
- UX polish from #28, merged on 2026-12-05/06 with merge commits,
  each after CI passed and its CodeRabbit thread was resolved:
  #30 plain Undo and Changes text (e6145cf), #31 lighter rows and
  the quick date menu (47b9e56), #32 Today view (e9da69a; focus now
  follows a row that moves group), #29 date words at the end
  (438d40a; "next friday", numbers kept in the title, only the end
  read when both ends have date words). #33 (fdf1bc8) put LF line
  endings back in DECISIONS.md and SmokeTests.cs after the #30/#31
  merges saved them with CRLF. Each merge to main deploys:
  `/healthz` answered 0.1.136 at e9da69a after #32. Not verified:
  the pages on the deployed app, a real phone, browsers other than
  Chromium, dark mode.
- Reminder form fix, PR #27, merged on 2026-12-05 with a merge
  commit (9d587db) at the owner's request, after CI passed and
  CodeRabbit (triggered by the owner) had no comments.
  Deployed: on 2026-12-05 `/healthz` answered version 0.1.122,
  commit 9d587db. The page itself was not tried on the deployed app.
  https://github.com/kpanko/nudge/pull/27
  The owner, on the phone, typed minutes while When showed a
  preset and was refused ("Choose Custom to use the minutes you
  typed"), which read as the app failing. Typing in the minutes
  field now picks Custom. New preset "30 minutes before the due
  time". The presets from the due time (at, 15, 30, 60 minutes, 1
  day before) show only when the item has a due time; an item with
  a date but no time now gets a hint saying so (the owner's item
  had no time, so they did not see them). Choosing a preset after
  typing still refuses; see DECISIONS.md 2026-12-05. Locally:
  Core 102, Web 920, browser 48 passed. Not tried on a phone.
  Open for the owner: show the minutes field only under Custom
  instead of the "Custom minutes" disclosure.
  The same PR added a rule to the project CLAUDE.md: text written
  to GitHub is not hard-wrapped.
- PR #24 ("Tell the owner when a newer build is running"), merged
  on 2026-12-05 with a merge commit (7883999) at the owner's
  request, after a review that day; no new commits pushed.
  CI on 7883999: tests and the deploy job passed. On 2026-12-05
  `/healthz` answered version 0.1.117, commit 7883999, and the
  signed-out page carried the hidden notice with that version. The
  notice was not seen shown on the deployed app.
  https://github.com/kpanko/nudge/pull/24
  A hidden, `data-permanent` bar (`UpdateNotice.razor`) holds the
  version and commit the page loaded with; `version-check.js` asks
  `/healthz` when the tab becomes visible and every 5 minutes while
  visible (10 s abort), and shows "A newer version of Nudge is
  running." with Reload when they differ. Web only, no server change.
  Checked on 2026-12-05, on the PR merged with today's main (it is 7
  commits behind; merges cleanly): build clean, AppVersionTests 9/9;
  in Chromium against a local run, with `/healthz` faked: hidden for
  the same build, shown for another, Reload clears it, and a
  stalled request blocks checks only until the 10 s abort. CI passed
  at b29eac9. Full test suite not run on the merge.
  Notes for the owner:
  - CodeRabbit's one finding (a stalled request stopped all later
    checks) is fixed in b29eac9, but the thread was never answered
    or resolved.
  - It conflicts with PR #26 in `App.razor` only: both add a
    `<script>` line; keep both.
  - The bar sits where the reconnect bar does; if both show they
    overlap. After a deploy the circuit drops anyway, so pages that
    update in place usually show "Could not reconnect" first.
  - The PR body ends with CodeRabbit's release-notes block.
- Quick add with date words, PR #23, merged on 2026-12-01 (160eef1);
  PR #19 closed unmerged in its favour. See "In Progress".
- Project allow rules in `.claude/settings.json` (32fad07, pushed
  straight to main on 2026-12-01 at the owner's request): sessions
  may run `git push` and `gh pr create`, `gh pr comment` and
  `gh pr close` without asking. Merging still needs the owner.
- Version stamp, PR #21 "Show the app's version in the corner of
  the web UI", merged on 2026-12-01 (fadddab) at the owner's request.
  https://github.com/kpanko/nudge/pull/21
  - Every web UI page shows "v0.1.<CI run> · <commit>" in the bottom
    right corner (full commit on hover); `/healthz` returns `version`
    and `commit`. The deploy job passes `github.run_number` and
    `github.sha` to the Docker build. Design in DECISIONS.md,
    2026-11-30.
  - CodeRabbit's one comment (the hover tooltip could not show
    because of `pointer-events: none`) was fixed in e001185 and
    answered on the pull request. CI passed at e001185.
  - Not verified: the Docker image built with the new build args,
    the deployed app, a phone screen. The first deploy from main
    after fadddab is the first to carry it; check it with
    `curl https://nudge-gtd.fly.dev/healthz`, which should show
    that deploy run's number and the deployed commit.
- M3.5 first pull request, PR #20 "M3.5: inbox and next actions
  update in place" (2026-11-29 to 2026-12-01, merged by the owner).
  https://github.com/kpanko/nudge/pull/20
  - Blazor Interactive Server islands (`InboxLive`,
    `NextActionsLive`) inside the static pages: capture, complete and
    organize with no page load, an Undo bar, a reconnect bar. Writes
    stay in `WebWrites`; in a circuit the owner is re-checked on every
    write with the cookie's rule (`OwnerAuthentication.StillAllowed`)
    and the idempotency key is kept with the API write's own
    fingerprint. `/_blazor` needs the owner. Design in DECISIONS.md,
    2026-11-29 "How the inbox and next actions update in place".
  - After a write the list's buttons ignore clicks for 1 s from when
    the list is drawn again (double-click guard). The owner confirmed
    on 2026-12-01 this choice, and that a sign-out in another tab
    does not reach an open inbox tab, and that the list is briefly
    blank when the circuit connects.
  - Tests: 931 locally (97 core, 811 web, 23 browser). HTTP tests
    that posted the inbox or next actions forms now post the same
    forms on static pages; `InPlaceWriteTests` and the browser
    `InPlaceTests` replace the rest, including the first named M1
    regression test in place. CI failed once (a browser test acted
    before the page went live; fixed with the `data-live` marker)
    and passed at 7d518b9.
  - Reviews: an Opus first review (two double-click bugs and four
    smaller points, fixed) and CodeRabbit, triggered by hand (four
    minor comments, fixed in e091f2c and 7d518b9, answered and
    resolved). The GitHub tool appended a "Generated by Claude Code"
    footer to those replies, against the no-attribution rule; the
    owner may delete it by hand.
- Web UI design review (2026-11-29). The owner had not used the web
  UI. The session ran the app locally on invented data through the
  browser tests' fake Google (a scratch test, not committed) and
  screenshotted every page at desktop and phone width. Observations
  shared with the owner: the inbox leads with Complete rather than
  processing; no Today or upcoming view; the item page is seven
  separate forms; date fields follow the browser locale (mm/dd/yyyy)
  while labels read "Wed 2 Dec"; Missed and Changes sit in the main
  nav; at phone width the nav scrolls off screen and chips wrap
  into tall boxes. Outcome: the owner chose an interactive web UI
  (DECISIONS.md 2026-11-29, milestone M3.5) and will refine features
  from daily use.
- Web UI improvements (2026-11-23 and 2026-11-24): six stacked pull
  requests, #13 to #18, merged on 2026-11-24 by merging #18 with a
  merge commit (a158067), and deployed with the owner's approval.
  #13 phone layout and visual style; #14 notice and Undo stay in
  view; #15 per-row Organize in the inbox; #16 plain-language
  dates, repeats and reminders; #17 capture from every page; #18
  Google's account picker on "sign in again".
  https://github.com/kpanko/nudge/pull/18
  - Before merging, all seven CodeRabbit threads (on #13, #14, #16
    and #17) were fixed on the branch where each started and merged
    forward, each reproduced first by a test: the phone changes
    table keeps its column names for screen readers (91bd5bd);
    project chip links are 44 px high on phones (91bd5bd); the
    scroll padding covers the tallest notice and the notice text
    takes keyboard focus for Safari (04e9795); a capture sent twice
    from a deleted page lands on the inbox both times (be63d43).
    The threads were not answered or resolved on GitHub.
  - 910 tests passed locally on #18, browser tests included; CI
    passed on every branch and on the merge.
  - The owner confirmed on 2026-11-24 that sign-in works on the
    deployed app, account picker included. The owner does not want
    the layout tried on a real phone; only Chromium emulation, no
    Safari, Firefox or screen reader, was used.
- Kotlin alarm spike (PR #8, open), the first task of M2.
  `spikes/AlarmSpikeKotlin` is a standalone Gradle project, outside
  `Nudge.sln`, that CI never builds: Kotlin, platform APIs only (no
  Compose, no AndroidX), Android 8.0 and later, target API 35. It
  carries over the MAUI spike's behaviour, permissions, log format
  and phone checklist: test alarms with `setAlarmClock`, a
  notification with Complete, Schedule and Snooze, a swipe brings
  the alarm back after 30 s, and a boot receiver registers pending
  alarms again. Build, from the repository root, with a JDK 17 and
  the Android SDK (API 35):

  ```bash
  cd spikes/AlarmSpikeKotlin && ./gradlew assembleRelease
  ```

  The APK is
  `spikes/AlarmSpikeKotlin/app/build/outputs/apk/release/app-release.apk`
  (about 640 kB, signed with the local debug key). It has the same
  application id as the MAUI spike, so uninstall that one first if
  it is on the phone.
- MAUI alarm spike app (PR #7, closed without merging). `spikes/AlarmSpike`
  is a MAUI app for Android, outside `Nudge.sln`: it schedules test
  alarms with `AlarmManager.SetAlarmClock`, shows a notification
  with Complete, Schedule and Snooze, notices a swipe and brings the
  alarm back, and registers pending alarms again after a reboot. It
  was built and run on an emulator only; the phone test is M2's
  second task and is the owner's.
- API-token auth (PR #6). Tokens are `nudge_` and 32 random bytes;
  only their SHA-256 hash is stored, in `ApiTokens` (fourth
  migration), outside the change log and undo. They are made,
  listed and revoked with `dotnet Nudge.Web.dll token create|list|
  revoke`, never over HTTP. Every endpoint needs
  `Authorization: Bearer <token>` through the fallback policy,
  except `/healthz` and `/openapi/v1.json`; every failure is the
  same 401. Changes are recorded as made by `api:<token name>`.
- REST API (PR #5). Every endpoint is under `/api`: items (create
  whole, edit, reschedule, clear the due date, set or stop the
  repeat rule, complete, delete, add or remove a context or a
  reminder), projects, contexts, the change log and undo. Every
  write goes through `WriteRunner`: strict query and body, the
  write lock before reading, `?dryRun=true` (rolled back),
  `Idempotency-Key` (the answer kept in `IdempotencyRecords`, from
  the third migration, `IdempotencyKeys`), and an answer of
  `{dryRun, change, data}`. OpenAPI at `/openapi/v1.json`.
- Change log, soft delete and undo (PR #4). Every save through
  `NudgeDbContext` is recorded as one `Change`, with the values
  before and after of each row, in the same transaction. Items,
  projects and contexts are deleted by marking them, and
  `UndoAsync` takes a change back, all or nothing, as a new change.
  Second migration, `ChangeLogAndSoftDelete`.
- Persistence in `Nudge.Web/Data` (PR #3): `NudgeDbContext`, one
  mapping class per entity, and the first migration,
  `InitialCreate`. The app applies migrations when it starts. Tests
  in `Nudge.Web.Tests` save and reload through separate contexts,
  and both named regression tests are repeated there.
- Entities in `Nudge.Core` (PR #2): `Item`, `Project` (nested),
  `Context`, `Reminder`, with `ItemState` and `Priority`. Both
  named regression tests exist at item level in `ItemTests`.
- Recurrence engine in `Nudge.Core`: `RecurrenceRule` (RRULE
  subset), `Recurrence` (fixed-schedule and after-completion),
  `LocalTimeResolver` (DST), with unit and CsCheck property tests.
- Deployed to Fly.io as `nudge-gtd` (region `ord`), one machine,
  SQLite on volume `nudge_data`, Litestream replicating to the
  Tigris bucket `nudge-gtd-backup`.

## Next Up
- M6: #54 is merged and deployed (PR #57). Next #56 (the
  `no_reschedule` label, before the owner's real import), then #55 in kpanko/planning-agent (an MCP toolset pointed at
  `https://nudge-gtd.fly.dev/mcp` with the `planning-agent` token,
  and its snapshot and nightly replan moved off Todoist).
- M4: every task is ticked (PR #52 merged and deployed); the
  acceptance criteria need the real imports. The owner's step: a
  dry run of `import todoist` on the deployed app (first contact
  with the real API), `--apply`, then the history import (#47) the
  same way; rerun `import todoist --apply` before cutover for newer
  completions.
00. #28 is closed. Still untried: the shortcuts, the
   item dialog, the counts, the new navigation, the project pages
   and search on the deployed app and on a phone.
0. Confirm #26's choices (DECISIONS.md, 2026-12-03) and #25's
   (DECISIONS.md, 2026-12-02); both are merged and deployed, so
   changes go in a new PR. The completion history could later back
   undo-last-completion and simple stats (not yet tasks).
0b. M3.5: PR #20 and PR #21 (the version stamp) are deployed; the
   owner starts using the inbox and next actions; after a few days
   decide whether the Todoist import (M4) comes next, or the next
   M3.5 task (item details edited in place). Approve the deploy of
   PR #23 (quick add with date words), try it on a phone keyboard,
   and confirm its choices (see "Blockers / Open Questions"). Moving
   the header's quick-add to an interactive island is a possible
   later task.
1. M2 is done (2026-12-12); see M5 under "In Progress".
2. M4, the Todoist import, planned on 2026-12-07 (DECISIONS.md,
   "Todoist import: live account for state, export for history"):
   current state from the live account through the API, and a
   one-time history import from the Todoist export zip in the
   owner's Downloads folder, which Todoist sent before deleting the
   old history. Keep the zip until that import has run; it never
   goes in the repository. M3 builds on the M1 design in #2 to #6,
   which the owner has not reviewed yet, and it changed M1 code:
   `WriteRunner` is split into a core and the API's adapter (#10).
3. Confirm the two choices in the CodeRabbit fixes of 2026-11-15
   (see "Blockers / Open Questions"); both can still be changed by
   a new commit on main.
4. Keep the `planning-agent` token for the MCP server (M6);
   nothing reads it until then.

## Blockers / Open Questions
- M6 choices made without the owner (DECISIONS.md, 2026-12-08 "MCP
  server design"), to confirm: the MCP server inside the web app
  rather than its own process; API tokens only; unknown labels
  refused rather than created; `reschedule_tasks` refuses p1 (high)
  items as planning-agent does today; items marked
  `doNotAutoReschedule` are shown (`| no auto-reschedule`) but not
  refused; the Todoist filter subset `find_tasks` reads; `inbox` as
  the inbox's project id.
- M4 choices made without the owner (DECISIONS.md, 2026-12-07
  "Todoist importer design"), to confirm: server commands over
  `fly ssh console` rather than an endpoint; labels become
  contexts; sections become sub-projects and subtasks are
  flattened; everything goes on Next actions unless a flag names
  projects or labels for Waiting for or Someday; comments go into
  Notes; an item gone from Todoist is completed or deleted only if
  unchanged in Nudge; repeats completed within 60 seconds count
  once, and old completions may have no occurrence date.
- #48 choices (DECISIONS.md, 2026-12-07 "Completions since the
  export (#48)"): part of every `import todoist` run, not its own
  command; read from the activity log from 15 Nov 2026; on an item
  linked to a task no longer open and repeating in Todoist, nothing
  new is recorded (completing the item records it), so occurrences
  done since the last run are lost for a series that ended, a repeat
  removed, a task deleted or a project archived; a completion taken
  back in Todoist after a run stays in Nudge.
- #47 choices (DECISIONS.md, 2026-12-07 "History import details
  (#47)"): tasks gone from Todoist become finished items on Next
  actions (description kept, labels and priority not); old events
  under one all-digit id are grouped by title, so two tasks of the
  same title share an item; two completions within a minute are one
  unless of different occurrences; it refuses to run before the
  state import.
- #46 choices (DECISIONS.md, 2026-12-07 "State import details"):
  a same-named Nudge project or context is taken over and keeps its
  name; `--waiting-for`/`--someday` must be repeated on every run; a
  task neither open nor completed in the past 366 days counts as
  deleted. From CodeRabbit's review (DECISIONS.md, "State import:
  answers to CodeRabbit's review"): labels are linked by Todoist id,
  so a rename renames the context; a label named by a flag moves an
  inbox task too; a due date cleared in Nudge wins over a repeat
  rule Todoist added; a defer date set in Nudge protects a gone
  task; a moved interval rule runs from its new date, as in
  Todoist.
- PR #19 review findings (2026-11-29), and how PR #23 (merged)
  answers them: (a) the highlight and the
  saved item disagreed on a line ending in spaces: fixed, one
  pattern decides both, with a table test; (b) a refused capture
  could lose the dismissal: fixed, kept through a refusal in the
  inbox and the header, with a form test and a browser test; (c)
  "Monday meeting notes" saved as "meeting notes" due Monday with
  only "Create item" shown: the change now reads "Create item
  'meeting notes', due Mon 7 Dec"; (d) a weekday name means today
  when it is that day: kept, the owner's choice; (e) never tried
  on a phone keyboard: still not.
- Choices in PR #23 (merged) for the owner to confirm
  (2026-12-01; see DECISIONS.md):
  - The highlight is drawn by a script beside a shared
    `CaptureBox` component, and the dismissed words are held by the
    page's component (in place) or the posted hidden field.
  - The header's quick-add stays a posted form, not an interactive
    island with its own Undo bar as approved: about 25 form tests
    and the replay middleware are built on it. Moving it is its own
    task.
  - Date words with no title after them yet are marked as pending
    (dotted underline) and can be dismissed then; they are read as
    a date only once a title follows.
  - The change log names the title of a capture with date words
    ("Create item 'meeting notes', due Mon 7 Dec"); other captures
    are still "Create item".
  - The screen-reader hint ("Date: friday. Backspace to keep it as
    text.") is kept.
  - A weekday name means today when today is that day (kept).
- No blockers.
- Decided on 2026-11-15: the owner chose a merge commit for #6,
  so commit 11a1267, which wrote the APK's full path on the dev
  machine, user folder included, into this file, is now in main's
  history. 33e8014 replaced the line with a path inside the
  repository.
- CodeRabbit's three comments on #2 and #3 are fixed by two
  commits (2026-11-15), merged with #6 but not answered on GitHub.
  Both choices are in DECISIONS.md under that date.
  - #2, `Item.cs` line 175: `Repeat` on a finished item is now
    refused (`InvalidOperationException`, 409 from the API, dry
    runs too); undo the completion first. **Confirm:** refuse rather
    than reopen.
  - #3, `ItemConfiguration.cs` line 65 and `ProjectConfiguration.cs`
    line 23: a test reproduced it. Removing a tracked project
    nulled the tracked item's project and the child's parent in the
    change tracker; the save was still refused by the change log's
    no-removal rule, so the database was untouched. Both now use
    `ClientNoAction`, and the new migration
    `KeepTrackedDependentsOnProjectRemoval` rebuilds `Items` and
    `Projects` (foreign keys `RESTRICT` to `NO ACTION`; a delete of
    a referenced row is still refused). **Confirm:** the extra
    migration is acceptable before the first deploy.
  Still to do: reply to the three comments on #2 and #3. The new
  migration was tested on in-memory SQLite only, not on a file
  database.
- The choices below were made on 2026-11-13 without the owner. Each
  is explained in DECISIONS.md under that date. All are cheap to
  change now and get dearer once the API and the import are built
  on them, so say if one is wrong.
  - In the entities (PR #2):
    1. Lists are `Inbox`, `NextAction`, `WaitingFor`, `Someday`;
       priorities are `None`, `Low`, `Medium`, `High`. Finished is
       not a list; `CompletedAt` records it.
    2. Clearing the due date of a repeating item is refused; it has
       to stop repeating first.
    3. Completing an item that is already finished is an error.
       Retried requests are left to the API's idempotency keys.
    4. A defer date moves with a repeating item, staying the same
       number of days ahead of each occurrence.
    5. A reminder is a fixed instant or an offset from the due
       date. A due date without a time counts as 00:00, so +9 hours
       means 09:00 that day. A relative reminder on an item with no
       due date does not fire.
    6. Setting a list, priority or repeat mode that does not exist
       is an error.
  - In the storage (PR #3):
    7. EF Core 10.0.15 replaces the direct `Microsoft.Data.Sqlite`
       11.0.0 reference.
    8. Migrations run when the app starts, and startup deletes a
       migration lock left by a killed process. Without that, the
       next start waits for ever; this was reproduced.
    9. Context names are unique, ignoring the case of ASCII
       letters. This is a new rule.
    10. A project that still has items or projects under it cannot
        be deleted. (PR #4 overtakes this, in 13 and 15: deleting
        marks the project and everything under it, and only
        removing its row is still refused.)
    11. Instants are stored in UTC; the offset they were created
        with is not kept.
    12. Existing files changed, beyond additions: `Project` has a
        private constructor for EF Core; `HealthEndpointTests` uses
        a temporary database of its own; `appsettings.json` turns
        off the logging of every SQL command.
  - In the change log, soft delete and undo (PR #4). The three
    newest DECISIONS.md entries explain these:
    13. Deleting a project deletes everything under it (sub-projects
        at any depth and their items), in one change that one undo
        brings back.
    14. Deleting a context leaves it on its items, hidden; undo puts
        it back. Its name is free meanwhile, and the undo is refused
        if the name has been taken.
    15. The rows of items, projects and contexts cannot be removed
        through the app at all, only marked.
    16. Saving is refused until the context knows who is saving
        (`Source`). What the names will be ("web", a token's name)
        is left to the auth task.
    17. An undo is all or nothing and has no "force": if one value
        it would put back has changed since, it is refused.
    18. Undoing the creation of something marks it deleted rather
        than removing it.
    19. Changes are numbered 1, 2, 3 by the database; every other id
        is a GUID made by the app.
    20. The log is never pruned, and holds the same content as the
        tables.
    21. There is no separate "restore" or "reopen": undoing the
        deletion or the completion does it.
  - In the REST API (PR #5). The DECISIONS.md entries dated
    2026-11-14 explain these:
    22. The owner's time zone is required configuration
        (`Nudge:TimeZone`, an IANA id), checked at startup; in
        Development the machine's zone is used if it is unset. It
        is a Fly secret, not in `fly.toml`, because the repository
        is public.
    23. The API is one route group, `/api`, where auth will attach.
        Every write goes through `WriteRunner`, and a test fails for
        a write endpoint that does not, or that the catalog of
        guarantee tests does not cover. Changes are recorded with
        `Source` "api" until auth names the token.
    24. Every write answers `{dryRun, change, data}`. `change` is
        null when nothing changed. `data` is null after a delete,
        the item after a change to its due date, rule, contexts or
        reminders, and the undone change after an undo. Creates are
        201 without `Location`; dry runs are 200, unless their key
        was already used by the real request, whose kept answer is
        then replayed.
    25. A dry run carries the write out, saves, and rolls back.
    26. Idempotency keys are kept in a table of their own,
        `IdempotencyRecords`, not in the nullable column on
        `Changes` that this file suggested: a column could not hold
        the answer a replay must return, and a write that changes
        nothing has no change to hang a key on. The record is
        written in the same transaction, is not in the change log,
        and is never pruned. Keys are optional; the auth task may
        require them for agent tokens.
    27. A request is identified by method, path and the exact bytes
        of its body; the query (`dryRun`) is left out, and the path
        is compared ignoring case and a trailing slash, as routing
        does (other spellings of an id differ). The same key
        with another request is 422. A failed request keeps
        nothing. A retry after the change was undone is still a
        replay.
    28. Completing a repeating item requires the `occurrence` being
        completed; a stale one is 409. Sending one for an item that
        does not repeat is 409. No ETags.
    29. Known limit of 28: in after-completion mode, completing
        exactly one interval early gives back the same occurrence,
        so a duplicate without a key passes; the result is the same
        as one completion (tested). The key is the full protection.
    30. Requests are strict: on a write, any query parameter but
        `dryRun` (only `true` or `false`), and any unknown,
        repeated, mistyped or wrongly null property, is a 400
        naming it. Property names are case-sensitive; enum names
        are not.
    31. PATCH: left out is kept, null clears. The due date, the
        rule, contexts, reminders and completion are refused there,
        with the endpoint to use instead.
    32. JSON: camelCase; enums as camelCase strings; instants in
        UTC with `Z` (an offset required on input); reminder
        offsets as `offsetMinutes`; the rule as canonical RRULE
        text. Change log entries keep the stored form, so ids are
        upper case there and lower case in resources.
    33. Errors are problem details: 400, 404 (missing or deleted),
        409 (domain refusal, refused undo with `reasons`, context
        name in use, stale occurrence), 413, 415, 422.
    34. `UndoWithinAsync` undoes inside the caller's transaction,
        under a savepoint; `UndoAsync` is unchanged.
    35. The OpenAPI document is served in every environment. XML
        comments are compiled into it, so `Nudge.Web` now generates
        a documentation file, with the warnings for members and
        parameters without comments turned off there.
    36. Nudge.Core signals broken rules with the same exception types
        a bug inside it would throw, so the API cannot tell them
        apart. Each refusal made from an exception is logged at
        Warning with it (never the body). Follow-up, needing the
        owner's agreement because it changes Core: an exception
        type of Core's own for broken rules, the only one the API
        maps.
  - In API-token auth (PR #6). The three newest DECISIONS.md
    entries explain these:
    37. A token is `nudge_` and 32 random bytes in base64url; only
        its SHA-256 hash (hex) is stored, in `ApiTokens`. No
        expiry, no scopes, no last-used column, no rate limiting;
        all deferred.
    38. Tokens are managed only by the command line on the same
        executable (`token create <name>`, `token list`,
        `token revoke <name-or-id>`), not over HTTP, so a token
        cannot mint another. The web UI may add it behind sign-in
        (M3). The command prints the database it uses on stderr.
    39. Names: 1 to 64 letters, digits, `-`, `_`, `.`; unique
        among all tokens, revoked included, ignoring the case of
        ASCII letters; and not shaped like a GUID, since `revoke`
        takes a name or an id. Case-insensitivity and the GUID rule
        are additions to the design given for this task.
    40. The command line applies migrations only when some are
        pending, as startup does, so on the running server it leaves
        the migration lock alone. It does not need `Nudge:TimeZone`.
    41. Every endpoint needs a token through the authorization
        fallback policy; only `/healthz` and `/openapi/v1.json` are
        anonymous. A path that matches no endpoint is also 401
        without a token, not 404.
    42. Every failure is the same 401 with `WWW-Authenticate:
        Bearer` and the same problem details. Only the
        `Authorization` header is read; the scheme name `Bearer` is
        accepted in any case.
    43. Making or revoking a token records no change; token rows are
        out of the change log and out of undo. Each change made
        through the API has the source `api:<token name>`.
    44. Idempotency keys stay optional and are not scoped per token.
        The MCP server (M6) must always send one.
    45. Startup's database preparation moved from `Program.cs` into
        `DatabaseSetup.Prepare`, unchanged. (The command line no
        longer uses it; see 48.)
    46. Existing tests changed: the `Api` helper sends a token by
        default (`SendAsAsync` sends another or none);
        `ProjectContextChangeTests` expects `api:tests` as the
        source; `TestDatabase.DataTables` and `Api.Dump` leave out
        `ApiTokens`, as they leave out `IdempotencyRecords`;
        `OpenApiTests` also checks the 401 and the requirement.
    47. The merge route with squashed commits now uses two checks
        and `git merge -s ours` instead of `-X ours`; see "How to
        merge them". The descriptions of #3, #4 and #5 point there.
  - After the security review of PR #6, on 2026-11-15:
    48. The token command never creates or migrates a database; this
        replaces 40. It opens the database with SQLite's
        `Mode=ReadWrite`, refuses (exit 1, nothing created) when the
        file is missing, naming the path and
        `ConnectionStrings__Nudge`, and refuses a database with a
        pending migration, saying to start the app first. Only the
        app migrates, at startup.
    49. The request log (`Microsoft.AspNetCore.Hosting.Diagnostics`,
        which writes each URL with its query) is held at Warning in
        code, so a token sent in the query string cannot reach the
        log whatever the settings file says.
  - In the alarm spike (PR #7), on 2026-11-15. The DECISIONS.md
    entries of that date about the spike explain these:
    50. The spike is its own project in `spikes/AlarmSpike`, not in
        `Nudge.sln`, on a branch cut from main, so it can be merged
        on its own and the server's build and CI never see it. It is
        a real MAUI app (`MauiApplication`), Android only.
    51. It targets `net9.0-android` with MAUI 9.0.51, and a
        `global.json` in its folder selects the .NET 9 SDK: the
        .NET 10 SDK here has the MAUI and Android workload manifests
        but not their packs, and installing was not allowed. Moving
        to .NET 10 is described in its README. .NET 9 is at or near
        the end of its support; that is acceptable for a throwaway
        spike, not for M5.
    52. Android 8.0 (API 26) and later, target API 35. Release builds
        a plain APK (not the Play bundle) for arm64 and x64, signed
        with the local debug key.
    53. Exact alarms: `USE_EXACT_ALARM`, which Android 13+ grants at
        install and the user cannot revoke (Play allows it only for
        alarm and calendar apps, irrelevant when sideloading), plus
        `SCHEDULE_EXACT_ALARM` capped at API 32 for Android 12 and
        12L. Also `POST_NOTIFICATIONS` (asked at first start on 13+)
        and `RECEIVE_BOOT_COMPLETED`. No battery-optimisation
        request, and no `INTERNET`.
    54. Pending alarms are a tab-separated file in private storage,
        written atomically; the event log is an append-only text
        file in the app's folder on shared storage, so `adb pull`
        reads it from a Release build, and also goes to logcat (tag
        `AlarmSpike`). No database.
    55. Notifications: one high-importance channel, category
        reminder, not ongoing. Complete removes the alarm; Snooze
        brings it back in 2 minutes; Schedule opens the app (an
        activity intent, as Android 12+ requires) and removes the
        alarm, since the spike has no time picker; tapping the body
        only opens the app.
    56. A swipe (delete intent, "Clear all" included) brings the
        alarm back after 30 s. That is a test value; the re-notify
        interval stays an open question in VISION.md.
    57. The boot receiver handles `BOOT_COMPLETED`,
        `MY_PACKAGE_REPLACED` and `QUICKBOOT_POWERON`: it registers
        pending alarms again, fires overdue ones at once (logged
        LATE), and re-posts unanswered notifications. The app is not
        direct-boot aware, so this happens at the first unlock.
        Opening the app does not re-register anything; a button
        does, so the log shows what the boot receiver did alone.
    58. On time means a delay under 10 s against the intended time;
        the log marks anything later LATE. Each process start is
        logged with how long MAUI's start-up took, to separate
        Android's delay from MAUI's.
    59. Android does not enter deep Doze while an alarm clock is due
        within an hour (`min_time_to_alarm`), and leaves Doze to
        deliver one. So the app has a 3-hour button for a real Doze
        test, and the adb Doze test shortens that setting for its
        duration. The log records the Doze, screen and battery saver
        state at each delivery.
    60. Warnings are errors in the spike too (the repository's
        `Directory.Build.props` applies); the build has none.
  - In the Kotlin alarm spike (PR #8), on 2026-11-15. The newest
    DECISIONS.md entry, on that branch, explains these:
    61. No Compose and no AndroidX: only the Android Gradle Plugin
        and the Kotlin plugin, so the result is about Android
        itself. M5 will use Compose.
    62. Gradle 8.11.1, AGP 8.7.3, Kotlin 2.0.21. The Gradle wrapper
        is committed with its checksum pinned. Gradle itself was
        not installed on this machine: it was downloaded to a
        temporary folder, which may be gone; `./gradlew` downloads
        it again when needed.
    63. Copy log and Share log send the last 500 lines as text, not
        a file; `adb pull` gets the whole log.
    64. The event log never throws. While shared storage is not
        ready, lines go to `pending.log` in private storage and are
        moved into `events.log` at the next write. An independent
        review found that a failed log write could otherwise crash
        the app before the notification was shown.
    65. On Android 12 and 12L, alarms are not registered again by
        themselves after exact alarms are revoked and allowed
        again; the README says to press "Re-register all".
    66. Lint's three warnings (backup rules, the held app context,
        a view constructor) are left as they are, not suppressed.
    67. The boot receiver stays exported, against CodeRabbit's
        suggestion of `exported="false"`, so that no manufacturer's
        boot broadcast is shut out; it ignores every action but
        `BOOT_COMPLETED`, `MY_PACKAGE_REPLACED` and
        `QUICKBOOT_POWERON`.
    68. A fire for a pending alarm that is not yet due (a stale
        broadcast, for example just after Snooze) is logged as
        `fired-early`, not shown, and the alarm is registered
        again. CodeRabbit suggested only ignoring it. A second fire
        for an alarm already showing re-posts its notification.
  - In the web UI (PRs #9, #10 and #11), on 2026-11-15 and
    2026-11-16. The pull request descriptions number these 67 to
    100; here they follow on from the spike's 67 and 68. The
    DECISIONS.md entries of 2026-11-16 explain them.
    69. Static server-rendered Blazor; changes recorded as `web`.
    70. Owner matched by verified email, ignoring case; optional `sub`
        pin; re-checked on every request.
    71. Missing sign-in settings: the app starts, the UI is locked, a
        warning is logged.
    72. No development sign-in; tests use a fake Google through the
        real OpenID Connect handler.
    73. The cookie is never accepted by the API; the UI has a separate
        `Owner` policy.
    74. `X-Forwarded-Proto` trusted from any sender (Fly's proxy only).
    75. Data Protection keys as files in `/data/keys`; in memory when
        unset.
    76. Problem-JSON status pages only on the API side; the UI has a
        not-found page, done by middleware.
    77. Guard tests split into an API side and a UI side.
    78. A non-GET request to an unknown UI path gets 401 from the
        fallback policy.
    79. Signing out only deletes the cookie; no server-side session
        list.
    80. `WriteRunner` split into a core and the HTTP adapter; the
        handlers are internal.
    81. Each web write runs in its own DI scope; page reads are
        untracked.
    82. Plain SSR forms, a `@formname` each, reading the posted fields.
    83. Form key `web-<guid>`, fingerprinted from the posted form; the
        same key with other values is refused.
    84. After a write, a redirect with `?change=N` and an Undo notice.
    85. `/` is the inbox.
    86. Processing is one edit: list, project and defer date.
    87. `/next`: an item under each of its contexts, "No context" last.
    88. "Projects without a next action" counts the project's own items
        only.
    89. The weekly review is read-only; "next seven days" means today
        and the six after it.
    90. Missed reminders: a past `FireTime` on an open item,
        provisional until M5.
    91. The UI adds reminders only as minutes from the due time.
    92. `/changes` shows the latest 50, each with Undo.
    93. Test sign-in through the fake Google, not a test-only scheme.
    94. AngleSharp 1.9.1 in the tests (1.1.2 to 1.4.0 fail on an
        advisory).
    95. M3 marked `in-progress`; operations and views ticked.
    96. The smoke test has a project of its own; shared test files are
        linked.
    97. The smoke test runs over HTTPS with a certificate made for the
        run (plain HTTP gets an antiforgery 500).
    98. The fake Google's sign-in page is served by a test startup
        filter.
    99. Browser tests are skipped unless `NUDGE_PLAYWRIGHT=1`.
    100. Microsoft.Playwright 1.63.0.
    101. `FakeGoogle` has its own `ClientId`.
    102. The sign-in cookie is checked against the configuration as it
         is at each request, and sign-in must also have been configured
         at startup.
- The open questions in VISION.md are unchanged.

## Key Context
- todoist.com (help site and web app) is not reachable from the
  cloud session (DNS fails through the proxy). Observing Todoist
  needs the owner's machine and its built-in browser.
- CodeRabbit reviews only when triggered by hand (`@coderabbitai
  review`); it does not review later commits on its own.
- Row buttons in the in-place lists are held for one second after a
  write (`InPlaceView.HoldMilliseconds`); a test or a shortcut that
  acts twice in a row must wait for the button to be enabled.
- Browser tests on CI flake now and then (on 2026-12-07 a search
  test and `ItemDialogTests.ModifiedClick_OpensTheItemsPage` each
  timed out once on main). When the failing test has nothing to do
  with the change, `gh run rerun <id> --failed` reruns it, and a
  pass deploys. A browser test that acts on a page should wait for
  `BrowserHost.WaitUntilLiveAsync` first.
- In the 2026-12-07 search session the permission check refused
  handing push and PR creation to a subagent, and refused opening a
  second PR beyond the briefed task until the owner said yes in
  chat. Push and open the task's own PR from the main session.
- An interactive component in the static layout (`ViewsNav`) is
  kept by Blazor across enhanced navigation between pages that render
  it interactive, so its own state goes stale. The navigation event
  for a posted form comes before the write; the fix is
  `[PersistentState(AllowUpdates = true)]`, which brings the next
  page's prerendered values in (DECISIONS.md 2026-12-07).
- After a merge, GitHub deletes the `claude/...` branch; restart it
  from main with a plain push (force-with-lease finds no ref).
- In a full test run, `CapturePhraseTests` failed once (a "friday"
  case) while the project was being rebuilt mid-run; it passed alone
  and in the next full run.
- The item dialog (PR #36) takes Back and Forward itself: its
  script, `ItemDialog.razor.js`, is loaded before `blazor.web.js` and
  stops Blazor's `popstate` handler, but only for a move to or from
  the dialog's own history entry (marked `{nudgeItem}` in
  `history.state`) on the list's own address. A change to Blazor's
  navigation, to the script order in `App.razor`, or a new list page
  with a dialog should rerun `ItemDialogTests`, which cover Back
  from other pages and during a slow navigation. Pages with a dialog
  open have two `[data-live]` markers (the list's is `main >
  [data-live]`) and two Undo bars.
- Work left only in an agent worktree or a local branch is lost with
  the container: push WIP to a branch before a session ends (the
  Fuller Organize WIP of 2026-12-05 was lost this way).
- To see the signed-in pages on invented data (by hand or in a UX
  walkthrough), run `dotnet run --project tests/Nudge.Web.UiTests`
  from the repository root: it prints an `http://127.0.0.1` address
  that signs in through the test host's fake Google, on the verify
  skill's seed, and a stop file to create when done (SKILL.md
  "Looking around"). It works in the desktop app's built-in browser
  with no clicks. It is the test host, never evidence about the
  launched app. On this Windows machine a full parallel
  `NUDGE_PLAYWRIGHT=1 dotnet test` times out a few browser tests
  under load; run `tests/Nudge.Web.UiTests` on its own to check
  them, and trust CI for the full run.
- The GitHub connection in cloud sessions appends a "Generated by
  Claude Code" footer to every PR body and comment, again on each
  edit; it cannot be removed from the session. The owner removes it
  by hand on GitHub.
- Since 2026-12-05 the cloud environment allows
  `nudge-gtd.fly.dev`, so a session can check `/healthz` on the
  deployed app after a merge. Environment-change approval cards
  cannot be approved from the phone app; the owner adds hosts in the
  environment's settings, or approves from the browser or desktop.
- GitHub from cloud sessions (since 2026-11-30): the built-in GitHub
  MCP tools are retired; use `gh api` (REST only, no `gh pr` or
  GraphQL). Review threads are under
  `repos/kpanko/nudge/pulls/{n}/ccr/`.
- A push to main or a pull request that changes only Markdown
  files starts no CI run (`paths-ignore: '**.md'` in ci.yml), so doc
  updates neither test nor deploy. Any other push to main tests and
  then deploys at once.
- Browser tests run in cloud sessions too: `NUDGE_PLAYWRIGHT=1
  dotnet test` finds the pre-installed Chromium. Tests that act on
  the inbox or next actions must wait for `BrowserHost
  .WaitUntilLiveAsync` (the `data-live` marker): Blazor draws those
  lists again when the circuit connects.
- Fable is no longer available; reviews use Opus agents and design
  calls go to the owner.
- Cloud sessions are told to push only to their own `claude/...`
  branch unless the owner says otherwise. On 2026-11-24 the owner
  said to push review fixes to the pull request branches themselves.
- Deploys no longer wait for approval (turned off by the owner on
  2026-12-01; `production` is the only environment). A merge to
  main is a deploy: merge only what may go live.
- To see what is deployed: the corner of any web UI page, or
  `curl https://nudge-gtd.fly.dev/healthz` (`version` is
  0.1.<CI run number>, `commit` the deployed commit).
- What was and was not checked:
  - For the web UI (PRs #9, #10 and #11), on 2026-11-16:
    - `dotnet build` (warnings are errors) and `dotnet test` pass:
      623 tests on #9's branch (97 core, 526 web), 678 on #10's
      (97 core, 581 web), 679 on #11's with the browser test on
      (97 core, 581 web, 1 browser).
    - Through the real OpenID Connect handler, against a fake
      Google: the owner is accepted (address case ignored); another
      account, an unverified or missing address, a token for
      another client, another issuer, and a callback with no
      sign-in started are refused with no cookie. A cookie is shut
      out by a change of owner, a pinned subject that differs, or
      sign-in no longer configured, also while the app runs.
    - The cookie opens no API endpoint, and an API token opens no
      page. Every UI endpoint but the listed sign-in pages and the
      static files needs the owner.
    - Every write from the UI is logged as `web` with the API's
      description and can be undone from its notice. A form sent
      twice writes once and is answered the same, also once the
      form is gone. Antiforgery is checked, item text is
      HTML-encoded, and completing a repeating item advances it
      once.
    - The Chromium smoke test passes locally on Windows and in CI
      (run 43979071913 at 33c4863: Passed 1, Skipped 0). It uses
      enhanced navigation and forms throughout, and fails if any
      step is a full page load (tried).
    - Three independent reviews (one per pull request); their
      findings are fixed. CodeRabbit reviewed all three pull
      requests: one finding on #9 (fixed in ca92d55), five on #10
      (fixed in 6f4e30b) and a follow-up there about fractions of a
      second in due times (fixed in 19c4780), and one on #11 (fixed
      in 33c4863). With the owner's go-ahead, every CodeRabbit
      thread on #9, #10 and #11 was answered and resolved on
      2026-11-16; each pull request description lists them under
      "Review comments". One later CodeRabbit follow-up on #11 was
      left unfixed on purpose: a disk-write failure while the smoke
      test saves its failure artifacts can still replace the test's
      own failure, which is not worth more code in a diagnostics
      path (listed under known limits in #11).
    - Checked on the deployed app on 2026-11-22: real Google
      sign-in, and refusal when the signed-in account is not the
      configured owner.
    - Not checked: a cookie surviving a restart (the keys in
      `/data/keys`); browsers other than Chromium, as automated
      tests; the UI on a phone. M3 builds on the M1 design the
      owner has not reviewed, and the `WriteRunner` split changed
      M1 code.
    - Known limits: `dotnet run` on the `http` launch profile shows
      a 500 on every page, because antiforgery cookies are Secure
      only; use the `https` profile. Signing out only deletes the
      browser's cookie. `X-Forwarded-Proto` is trusted from any
      sender. The weekly review and missed reminders definitions
      are provisional until M5.
  - For the Kotlin alarm spike (PR #8), on 2026-11-15:
    - `./gradlew assembleRelease lint` succeeds with no Kotlin
      warnings (they are errors) and no lint errors, also from a
      fresh checkout of the first commit in a temporary worktree.
    - On the Pixel 7 API 35 emulator (run with `-read-only`, more
      memory and software graphics, so the AVD is unchanged), with
      the Release APK of the first commit: app open +402 ms; after
      `am kill` with the screen off +2173 ms (cold start); forced
      deep Doze +64 ms (the phone left Doze under a minute before
      the alarm, and the process was alive); airplane mode after
      `am kill` +283 ms; after `adb reboot` a future alarm was
      re-registered and fired at +339 ms, and an overdue one fired
      as LATE; Complete, Snooze and Schedule each worked, Complete
      and Snooze also with the process killed first; "Clear all"
      was detected as a swipe and the alarm came back 30 s later;
      an update ran the restore; `adb pull` read the log.
    - After the review fixes, a shorter run on the final APK: cold
      start after `am kill` +2283 ms; after `adb reboot` one
      notification was re-shown and one alarm re-registered, which
      fired at +711 ms; log lines written before shared storage
      was ready were in `events.log` afterwards; Copy log worked.
    - After the CodeRabbit fixes (017da13), build and lint again,
      and on the emulator: a normal alarm +553 ms; Snooze, then
      +87 ms, with no `fired-early` line; after `adb reboot` a
      future alarm was re-registered and fired at +213 ms; an
      explicit broadcast with an unknown action to the boot
      receiver logged and restored nothing. The `fired-early` path
      itself could not be provoked from adb and was checked by
      reading only.
    - Not checked: anything on the owner's phone (every M2
      acceptance criterion is still open); a real swipe gesture
      (`input swipe` did not dismiss the notification on the
      emulator); Doze reached by stillness; Android versions other
      than 15; manufacturer battery rules; the full checklist on
      the final APK (only the shorter run above); CI does not build
      the spike. On the emulator `BOOT_COMPLETED` reached the app
      1.5 to 3 minutes after the system finished booting.
  - For the MAUI alarm spike (PR #7, closed), on 2026-11-15:
    - The Release build from the command line is clean (no
      warnings). The APK path is under "Must be done by hand".
      Repeated from a fresh checkout of c8230e4 in a temporary
      worktree, restore included: no warnings, 3 min 21 s, and an
      APK of the same size as the first.
    - On the Pixel 7 API 35 emulator already installed (run with
      `-read-only`, so the AVD is unchanged), with the Release APK
      and the process killed before each alarm: fired with the
      screen off in airplane mode (+3.6 s) and in forced deep Doze
      (+3.8 s); the delays were mostly MAUI's cold start on an
      overloaded emulator (load average up to 57); +12 to +14 ms
      with the process alive; the first alarm after the emulator's
      first boot was 35 s late. After `adb reboot`, a future alarm
      was re-registered and fired, an overdue one fired as LATE, and
      an unanswered notification came back. Complete, Snooze and
      Schedule each worked, started cold by the action; "Clear all"
      was detected as a swipe and the alarm returned 30 s later; an
      update ran the restore; `adb pull` read the log. A screenshot
      showed the three actions.
    - Not checked: anything on the owner's phone (every M2
      acceptance criterion is still open); a real swipe gesture
      (`input swipe` registered as taps on the emulator); Doze
      reached by stillness; Android versions other than 15;
      manufacturer battery rules; a .NET 10 build; the Share button.
  - For PR #6 after the security review, on 2026-11-15:
    - `dotnet build` is clean and `dotnet test` passes, in Debug
      and Release: 545 tests (95 core, 450 web). Each of the three
      new commits builds and passes on its own.
    - New tests: `create`, `list` and `revoke` on a missing file
      refuse and leave the folder empty; on a database one
      migration behind they refuse and the file is byte for byte
      the same. `Tokens_AreNeverLogged` runs with every category
      set to Trace by settings, sends tokens in the query string,
      and fails if the code filter is removed (tried). Probes
      without a token: HEAD, OPTIONS and TRACE on `/api` routes,
      other methods on `/healthz` and `/openapi/v1.json`, unmapped
      paths in and outside `/api`, `/openapi/v2.json`, and upper
      case and trailing slashes: all 401, except the upper-case and
      trailing-slash spellings of the two anonymous endpoints,
      which route to them (200); nothing is written.
    - Docker, with every log category at Trace: in the running
      container `token create` wrote to `/data/nudge.db` and the
      token worked; with `ConnectionStrings__Nudge` unset (in
      `/app` and in `/tmp`) and with a relative path from `/`, it
      refused, exit 1, and no database file appeared. A token in
      the query string was 401 and did not appear in the log.
    - Not checked: `fly ssh console` itself, and the command run
      while the deployed app is starting.
  - For PR #6, on 2026-11-14 (the "fresh database" checks below
    describe the behaviour replaced by 48):
    - `dotnet build` is clean and `dotnet test` passes, in Debug
      and Release: 510 tests (95 core, 415 web), up from 435. The
      CI steps (restore, Release build, tests without rebuilding)
      were run locally. Each of the four commits builds and passes
      on its own.
    - Thirteen safeguards were broken in turn (no fallback policy,
      a revoked token accepted, token rows in the change log, undo
      allowed on the token table, the token logged, the source
      without the token's name, another anonymous endpoint, a token
      read from the query, a different 401 for a bad token, more
      than the token on stdout, names reusable after a revoke, the
      hash in `token list`, the token stored instead of its hash).
      A test fails for each.
    - The Release build was run on a scratch database: `token
      create` on a fresh database (before the app had ever started)
      migrated it; with the token a read was 200 and a write 201,
      recorded as `api:<name>`; without it 401 with
      `WWW-Authenticate: Bearer`; after `token revoke` 401; a second
      revoke exited 1; the app's log held neither the token nor the
      header.
    - The Docker image was built and run with a volume on `/data`.
      `docker exec <container> dotnet /app/Nudge.Web.dll token
      create ...`, run in the running container, from `/app` and
      from `/`, wrote to `/data/nudge.db`; the API answered 200 and
      201 with the token, 401 without it and after the revoke.
    - Not checked: `fly ssh console` (in particular that its
      session has `ConnectionStrings__Nudge` from the image; the
      `Database:` line shows it), the image under Litestream with a
      second process writing, the deploy, and any real client.
  - For PR #5, on 2026-11-14:
    - `dotnet build` is clean (no warnings) and `dotnet test`
      passes, in Debug and Release: 435 tests (95 core, 340 web),
      up from 225. The CI steps (restore, Release build, tests
      without rebuilding) were run locally.
    - Seven safeguards were broken in turn (a dry run committing
      instead of rolling back, the idempotency record not saved,
      the query check, the occurrence check, the body left out of
      the fingerprint, the record logged as a change, the undo
      savepoint not rolled back). A test fails for each.
    - The Docker image was built and run on an empty volume.
      Without a time zone it stopped at startup with the message
      above. With one it applied the three migrations and created
      an item, and a second start found nothing to do.
    - The app was run on a scratch database and driven with curl:
      a dry-run create left nothing; a keyed create and its retry
      gave the same 201 body, the retry with
      `Idempotent-Replayed: true`; `?dry_run=true` was a 400;
      completing advanced the item once, and the same request
      again was a 409; undo put the occurrence back;
      `/openapi/v1.json` returned the document.
    - Not checked: the deploy to Fly, the image under Litestream,
      and the API from the planning agent or any real client.
  - For PRs #2 and #3, on 2026-11-13:
    - `dotnet build` is clean and `dotnet test` passes, in Debug
      and Release: 139 tests on `m1-persistence` (91 core, 48 web),
      92 on `m1-entities`.
    - The app was started twice against a scratch database, and the
      Docker image was built and run with an empty volume. Both
      times the first start applied the migration, the second found
      nothing to do, and `/healthz` returned 200.
    - Six mappings and the lock fix were each removed in turn to
      confirm that a test fails without them.
    - Not checked: the image running under Litestream, and the
      deploy to Fly.
  - For PR #4:
    - `dotnet build` is clean and `dotnet test` passes, in Debug
      and Release: 225 tests (95 core, 130 web).
    - 40 safeguards were each broken in turn (a guard removed, a
      filter dropped, a check inverted) to confirm that a test
      fails. All are caught.
    - The app was started on a fresh scratch database, and on one
      left at the first migration with rows in it. The second
      migration applied, the rows were intact, a second start found
      nothing to do, and `/healthz` returned 200.
    - The Docker image was built from the committed code and run
      twice on an empty volume: the first start applied both
      migrations, the second found nothing to do, and `/healthz`
      returned 200 both times.
    - Not checked: two writers at once, the image under Litestream,
      and the deploy to Fly.
- Known limits of the change log:
  - Only saves through the context are logged. `ExecuteUpdate`,
    `ExecuteDelete` or SQL on these tables would go unrecorded.
  - The "before" values are what the context read. Two requests
    that read and write the same row at the same moment can log a
    "before" that was already out of date.
  - `Project.Delete` on its own marks only the project; nothing
    checks at save time that its contents went too.
  - An entry made before a column is renamed or dropped, or before
    the way a value is stored changes, cannot be undone. It is
    refused with a message.
- To change the schema: change the model, then
  `dotnet tool restore` and
  `dotnet ef migrations add NameOfTheChange --project src/Nudge.Web`,
  and commit the migration with the change. Never edit a migration
  that has been merged. `SchemaTests.Model_MatchesTheMigrations`
  fails if a migration is missing. A migration that renames or
  drops a column, or changes how a value is stored, makes older
  change log entries impossible to undo (they are refused); rewrite
  them in the migration if that matters.
- EF Core and `dotnet-ef` are pinned to 10.0.15. EF Core 11 needs
  .NET 11, and Microsoft.Data.Sqlite 11 does not work with EF
  Core 10; do not take the "latest" of either while on net10.0.
- If the app ever hangs at startup after logging "Acquiring an
  exclusive lock for migration application", a migration lock is
  stuck. Startup now removes it, so this should not happen; the
  manual fix is `DROP TABLE "__EFMigrationsLock";`.
- For the REST endpoints (see DECISIONS.md, 2026-11-13):
  - Read all projects before `MoveUnder` or `Ancestors`, and test
    through HTTP that moving a project under its own descendant is
    refused.
  - Read an existing project or context through the request's
    `NudgeDbContext` before giving it to an item.
  - A duplicate context name surfaces as `DbUpdateException`; turn
    it into a clear error.
  - Views of open items must leave out items with `CompletedAt`.
  - `Item.Complete` needs the owner's time zone; where that is
    configured is not decided yet.
  - Rows have no version column. EF Core writes only the columns
    that changed, so edits to different fields both survive, and
    two edits to the same field are last-write-wins.
  - Set `db.Source` (and `Description`) before saving, in one place
    for all write endpoints; a save without it throws. (Done in
    `WriteRunner`, with the name from `ChangeSource`.)
  - Begin a transaction before reading in each write request
    (`db.Database.BeginTransactionAsync()` takes SQLite's write
    lock at once), so the log's "before" values are true and writes
    do not overwrite each other. Not around an undo, which starts
    its own.
  - `db.UndoAsync(number)`: null means no such change (404);
    `UndoRefusedException` carries `Reasons` (409). It needs a
    context with nothing unsaved and no open transaction, and the
    context forgets everything it had read.
  - Delete a project with `db.DeleteProjectAsync(id, now)` and then
    save; false means not found. Never `project.Delete` on its own.
  - Deleted things are not returned by normal queries, so a request
    for one is "not found" for free; a view of deleted things needs
    `IgnoreQueryFilters()`. Restoring one is undoing the change that
    deleted it, found through `ChangeEntries` by `TableName` and
    `RowKey`.
  - Dry-run: `ChangeRecorder.Capture(db)` returns the entries a save
    would log, without saving.
  - Idempotency keys: a nullable unique `IdempotencyKey` column on
    `Changes`, written with the change, is the suggested shape.
    (Not followed: they have a table of their own; see 26 above.)
  - Reach reminders through `db.Items`, never on their own, or the
    reminders of deleted items turn up (matters for M5).
  - `Integrity.ProblemsAsync` lists broken whole-data rules; a
    health page could show it (M5).
- The four M1 acceptance criteria about recurrence, rescheduling
  and the change log are now proven through HTTP as well, and are
  checked in MILESTONES.md: `AcceptanceTests` in
  `tests/Nudge.Web.Tests/Api` for the first three, and
  `WriteGuaranteeTests.Write_IsLoggedAndCanBeUndone`, run on every
  write endpoint, for the fifth.
- To add a write endpoint: map it with `MapWrite` and add a request
  for it to `WriteCatalog`; the guard test fails until both are
  done.
- No GitHub issues or labels exist yet (`/setup-github` has not
  been run); no pull request so far closed an issue. The repository
  does not delete branches after a merge.
- CodeRabbit reviews pull requests when triggered. Its findings on
  PR #1 were valid and are fixed.
- `RecurrenceRule` returns null when nothing matches within 400
  years; this is deliberate and means "stops repeating".
- Android toolchain on the dev machine: the Android SDK (API 34
  and 35, build-tools 35.0.0, a Pixel 7 API 35 emulator) and a
  JDK 17, both as Visual Studio installed them, under
  `C:\Program Files (x86)\Android`. Neither `java` nor `adb` is on
  PATH and `ANDROID_HOME` is unset; the spike's README says what to
  set. Android Studio and Gradle are not installed.
- MAUI and Android workloads are installed for .NET 9; the .NET 10
  workloads have not been checked.
- `dotnet workload list` hangs on this machine; avoid it.
- Pushes to main deploy from GitHub Actions once the tests pass
  (no approval since 2026-12-01). The local
  flyctl is old and failed to allocate IPs on first deploy; they
  were allocated by hand.
- Backup restore, rehearsed on the production machine on
  2026-11-22, into a temporary folder that was then deleted; the
  live database was not written to:

  ```sh
  litestream restore -o /tmp/rr/nudge.db /data/nudge.db
  ConnectionStrings__Nudge=Filename=/tmp/rr/nudge.db \
    dotnet /app/Nudge.Web.dll token list
  ```

  Run them in `flyctl ssh console --app nudge-gtd` after
  `mkdir /tmp/rr`, and `rm -rf /tmp/rr` afterwards.
  - Checked: the snapshot and WAL files were applied; the copy is
    163,840 bytes, as is the live main file; the app opened it,
    found no pending migration, and listed the `planning-agent`
    token. Replication lag was about 0.5 s, and the replica's last
    write matched the live WAL's time (02:11 UTC).
  - Not checked: a marker row written just before the restore; a
    full SQLite integrity check; a real recovery, where `run.sh`
    restores by itself onto a new empty volume.
  - The Data Protection keys in `/data/keys` are not in the backup,
    so a real recovery signs the owner out.
