---
name: verify
description: >-
  Prove a Nudge change works by driving the real ASP.NET Core app on a
  scratch SQLite database filled with invented data: the REST API,
  API-token auth, the token command line, the locked web UI, and the
  signed-in web UI through the Playwright test host. Use before calling
  a Nudge change done, when asked to verify or smoke-test it, or when
  tests alone would not show that the running app behaves.
---

# Verify Nudge in the real app

`dotnet test` proves the code. This skill proves the running app: a
published build, on a real port, with a real database file, driven
the way a client drives it, on about thirty invented items written
through the app's own API. Everything is on a scratch database that is
deleted afterwards. Only the evidence stays.

Never touch `/data`, the default `nudge.db`, Fly, production, real
tokens, Todoist or any real account.

## Launch

Use **bash**: Git Bash on Windows, bash on Linux. From PowerShell,
`bash` may be WSL, which is the wrong machine: use the Bash tool.

Run launch, doctor, seed, drive and cleanup **in one shell command**, from
the repository root, with a timeout of at least 5 minutes. The app is
a background job of that shell, and an `EXIT` trap stops it if the
script dies.

```bash
. .claude/skills/verify/lib.sh
nv_launch && nv_doctor && nv_seed || { nv_stop; exit 1; }

# Drive: paste journeys from features/ here.

nv_stop
```

`nv_launch` does this, and refuses if any step is unsafe:

1. Finds a Python 3 with `sqlite3` by running it, so a broken shim is
   skipped. With none, it stops: database state would be unverified.
2. Resolves the evidence home and the full run path (links, junctions,
   case, repeated slashes) and refuses the repository or `/data`
   before creating either.
3. Publishes `src/Nudge.Web` in Release to the run's own folder, under
   `env -i` with an allowlist that holds no application settings.
4. Refuses unless the connection string is exactly this run's
   `scratch/nudge.db`.
5. Starts `env -i <allowlist> dotnet Nudge.Web.dll > log 2>&1 &` as a
   direct job, in Production, with
   `ASPNETCORE_URLS=http://127.0.0.1:0` (the system picks a free port)
   and `Nudge__TimeZone=Etc/UTC`. Nothing else is inherited, including
   names bash cannot show, such as `ConnectionStrings:Nudge`.
6. Proves the database before writing to it: the server must have
   created the scratch file, and `token list` must name it.
7. Only then makes an API token, in the scratch database.

Any refusal is recorded as a FAIL with its error in the evidence, and
`nv_stop` and the shell then exit non-zero. If the evidence home itself
is refused, nothing is created, so the refusal is on stderr only.

After it, `$NV_BASE`, `$NV_PORT`, `$NV_PID` and `$NV_EVIDENCE` are set.

## Doctor

`nv_doctor` is read-only. **If it fails, do not drive**: results would
describe some other process or database. It checks that:

| Check | How |
| --- | --- |
| Right process | exactly one process has this run's dll on its command line, and it is the one started |
| Port is ours | the listener on `$NV_PORT` is that process |
| Right build | the source fingerprint (tracked and new files under `src`) and the dll hash match the launch |
| Right database | the connection string passes the guard, and the file has Nudge's application id |
| Server uses it | the server accepts a token that exists only in the scratch database, and refuses no token |

An edit under `src` after launch fails the build check. Launch again.

## Seed

`nv_seed` fills the scratch instance with invented data, as the
owner's lists might look: 29 items across Inbox, Next actions (four
contexts, one item under two), Waiting, Someday and deferred; 5
projects, one nested; a fixed weekly, an after-completion and a
monthly repeating item; reminders, one already missed; and items
done, so completion history exists. [seed-data.md](seed-data.md) lists
every item, its `NV_SEED_*` id variable, and where it shows.

- **Through the API only.** Every item is a request with the run's
  token, so it passes the API's checks, has its change log entry, and
  is stored as the app stores it, whatever the schema becomes.
- **Relative to today.** Dates count from the owner's today in the
  app's zone (`$NV_SEED_TODAY`), so the Today view's Overdue, Today
  and Next seven days groups have rows on any day. The seed checks
  that the app's today is its own: the after-completion item, done
  once, must come back three days from it.
- **Deterministic and idempotent.** On a fresh database it writes the
  same 42 changes every time, then checks the counts it must come to.
  Each write carries an `Idempotency-Key` of the day and its label,
  so a second `nv_seed` in the same run (every launch starts a fresh
  database) finishes one cut short without
  writing anything twice. A database it seeded on another day is left
  alone.
- **Scratch only.** It runs only after `nv_launch` and a doctor that
  passed, sends only to this run's `127.0.0.1` port, re-checks the
  connection string guard, and refuses, before any write, a database
  that holds anything it did not write: rows before its first write,
  or more changes than its own records once it has written.
- Journeys that count rows the seed also has restrict the count to
  `nv_seed_ids_json` (see [seed-data.md](seed-data.md)).

A refusal or a failed write is a FAIL, and the launch line stops the
run. Its requests are in the evidence like any other.

## Looking around

To see the seeded data in the signed-in pages, by hand or in a UX
walkthrough, start the look-around host from the repository root, in
PowerShell or bash. The seed needs bash, curl and a Python 3 with
sqlite3, as the skill does; on Windows, Git for Windows and
PowerShell 7 (`pwsh`, which gives the seed its today in the zone):

```powershell
dotnet run --project tests/Nudge.Web.UiTests
```

It builds, starts the browser tests' host (`BrowserHost`, the real app
with a fake Google) on an empty database in the temporary folder, runs
this skill's seed against it through the API (`look.sh`, which calls
`nv_look_seed`), prints the address, such as `http://127.0.0.1:54054/`,
and stays up until Ctrl+C or until the stop file it names exists. Open
the address and you are signed in as `owner@example.test`; the
Today view shows the seed's Overdue, Today and Next seven days rows.
Stopping deletes the database and its folder.

- **Not the launched app, and not evidence.** It is the test host, on
  the same invented data: the real sign-in is not involved, and no
  result of it counts as PASS. Use it to look and to try things out;
  prove a change with the journeys and `nv_ui_smoke`.
- **Plain HTTP on 127.0.0.1**, with a stand-in for Fly's proxy in
  front of the app: it adds `X-Forwarded-Proto: https`, as Fly does,
  and turns the app's absolute redirects back to `http`. So Chromium
  browsers can open it with no warning, including the desktop app's
  built-in browser, which refuses a certificate made for the run.
  (They keep Secure cookies on `http://127.0.0.1`; Safari does not.)
- **Its zone is the machine's**, so its today is the owner's. The seed
  counts from the same zone.
- **For an agent:** run the command in the background, wait for the
  line with the address, and stop it by creating the stop file it
  prints. Killing `dotnet run` can leave the program running; if
  that happens, stop the `dotnet` process whose command line names
  `Nudge.Web.UiTests`.
- The seed's guards are its own (`nv_look_seed`): a `127.0.0.1`
  address, and, before any write, the database file it was given is a
  Nudge database with a token of the name it was given, and the server
  accepts the random token the host made there and refuses a request
  without one. `nv_seed` is unchanged. If the seed fails or bash
  cannot start, the host stops and keeps its folder, with the seed's
  evidence if it got that far, and says where.
- **Its own database only.** It drops any inherited `ConnectionStrings`
  environment variable before starting, and stops if the running
  host's database is not the file it made.
- `NUDGE_BASH` overrides which bash runs the seed. On Windows the
  program finds Git Bash itself and never uses the `bash.exe` that
  starts WSL.

## Drive

Start from the feature that the change touches:
[features/README.md](features/README.md). Each journey is a block to
paste between doctor and `nv_stop`.

| Helper | Does |
| --- | --- |
| `nv_api LABEL METHOD PATH [JSON]` | One call, 30 s limit, no retry; sets `$NV_STATUS`, `$NV_LOCATION`, `$NV_BODY` |
| `NV_ANON=1 nv_api ...` | The same with no token |
| `NV_HEADERS=(-H "K: v")` | Adds headers to the next call only |
| `nv_get a.b.0.c` | One value from the last answer, or `<nv_get failed: ...>` |
| `nv_capture VAR a.b` | Keeps a value for later steps; empty, null or missing is a FAIL |
| `nv_has_id ID` | `yes` or `no`: whether the last answer, a list, holds that id |
| `nv_sql LABEL SQL [PARAM...]` | Read-only query of the scratch database; sets `$NV_ROWS`, columns joined by `\|` |
| `nv_cli ARGS...` | The app's command line (`token ...`) on the scratch database |
| `nv_expect LABEL EXPECTED ACTUAL` | Records PASS or FAIL; empty or failed reads never pass |
| `nv_expect_match LABEL REGEX ACTUAL` | The same, for a value known only by shape |
| `nv_unverified LABEL REASON` | Records something not exercised |
| `nv_ui_smoke [FILTER]` | Runs the browser tests on the test host, or those a `dotnet test` filter picks |
| `_nv_day N` | The seed's today plus N days, as `YYYY-MM-DD` |

A call that times out or is cut off is a FAIL. Its partial answer is
kept in the evidence, and `nv_get` cannot read it.

Proof standards:

- **Use the real user path**: the endpoint or page a client uses.
  Never write to the database to set up or to fake a result.
- **Capture the action and the resulting state**: the answer, then a
  fresh read, then the database row.
- **Verify side effects**: the change log entry, what must *not* have
  changed, and that a refused request changed nothing.
- **No empty comparisons.** Keep ids with `nv_capture`, never
  `X=$(nv_get ...)`, so that a failed call cannot compare equal to
  another failed call.
- **Label what was not exercised** with `nv_unverified`. Silence is
  not proof.
- **Never weaken a journey to make it pass.** Do not loosen an
  expected value, skip a step or retry until green. A failure is a
  finding: report it with its evidence. Do not fix product code as
  part of verifying unless that is the task.

## Evidence

Kept in `~/.nudge-verify/runs/<UTC time>-<shell pid>/evidence/`, outside
the repository (override the root with `NUDGE_VERIFY_HOME`; a path
inside the repository is refused).

| File | Holds |
| --- | --- |
| `summary.txt` | Counts of PASS, FAIL, UNVERIFIED, TEST-HOST |
| `results.tsv` | Every check: result, label, expected, actual |
| `NNN-label.txt` | Each request and answer, or query and rows, in order |
| `build.txt` | Commit, source fingerprint, dll hash, dotnet, OS |
| `app.log` | The app's own log |
| `ui-test-host-N.log` | Each browser test run, if any |

Tokens are never written there, and cleanup fails the run if anything
shaped like a token is found or the scan cannot finish. Home folders
are scrubbed from paths. Use invented data only, so the evidence is
safe to quote; but if that cleanup check failed, quote and attach
nothing from the run until the value is removed and the evidence is
scanned again.

Report the counts from `summary.txt`, the evidence path, and every
FAIL and UNVERIFIED line.

## Cleanup

`nv_stop` runs on exit even after a failure. It stops the job, forcing
it by its own PID if it ignores the request, then looks for what is left **by this run's dll path on the command line**,
because on Windows killing the shell's job can leave `dotnet.exe`
running. It force-stops only those PIDs and never kills by process
name. It then confirms that no such process remains and the port is
free, deletes the scratch database and build, and keeps the evidence.
Its exit status is non-zero if any check in the run failed, and a
shell that exits without calling it still exits non-zero.

If a shell died mid-run, stop what it left:

```text
. .claude/skills/verify/lib.sh
nv_recover ~/.nudge-verify/runs/<run>
```

A run folder that still has `state.env` was not cleaned up, including
when its scratch files could not be deleted. `nv_recover` finishes the
job, but still exits non-zero if that run recorded a FAIL.

## What this cannot prove

Say these plainly in any report that touches them.

- **Real Google sign-in: not proven.** The launched app has no Google
  client, so its web UI is locked and every page leads to
  `/sign-in-unavailable`. `nv_ui_smoke` signs in through a fake Google
  at `/test-only/fake-google/auth`, which exists only inside the test
  host. It proves the pages work once signed in. It is recorded as
  TEST-HOST and is **not** evidence that real sign-in works, that the
  owner is admitted, or that another Google account is refused on the
  real provider. Only the owner, on the deployed app, can check that.
- **Signed-in UI on the launched app: not driven.** Do not add a
  bypass to reach it. A UI change needs `nv_ui_smoke`, or a new
  Playwright test in the change itself, and it covers only the steps
  that test performs.
- **Production deployment and Litestream restore: not proven.** Nothing
  here runs the Docker image, Fly, the `/data` volume, Litestream
  replication or a restore. A change to `Dockerfile`, `fly.toml`,
  `litestream.yml`, `run.sh` or migrations of real data needs its own
  check on the deployment, by the owner.
- **Android: not proven, and this skill never needs a phone.** The
  owner's phone is their main phone and is connected only on special
  occasions, so do not depend on it or ask for it mid-task. Nothing
  here shows that an alarm fires, survives Doze or a reboot, or that a
  notification action works. If a change affects alarms, notifications,
  reminder delivery, or what the phone app reads from the API, add a
  **"needs real phone"** checklist item to the PR description and
  `STATUS.md`, saying exactly what to check, and report it as unverified.
  An API journey proves only the server's side of that contract. This
  skill makes no claim about Android emulators.
- **Time.** The app uses the real clock. The seed counts from today,
  so a run that crosses midnight in the app's zone can be one day
  off: run again. Journeys of their own use fixed dates in 2030,
  which must move to later years before 1 January 2030. DST
  and month-end behaviour are proven by the property tests, not here.
- **The seeded data in a browser, on the launched app.** The launched
  app's pages are locked and the browser tests use the test host's own
  small data set. To look at the seeded data signed in, use the
  look-around host ("Looking around"), which is the test host and
  proves nothing about the launched app.
