# Decisions

<!-- Architectural Decision Records (ADRs). Add an entry whenever a significant
     design choice is made. The goal is to capture *why*, not just *what*, so
     future sessions don't re-litigate settled questions. -->

---

## 2026-11-12 C# and .NET for every component

**Context:** The owner's other personal projects are Python, but
their day job is C# and Blazor. Sessions are limited, so the owner
reviews and debugs between them.

**Decision:** ASP.NET Core API, Blazor web UI, .NET MAUI Blazor
Hybrid for Android, all sharing `Nudge.Core` and a Razor component
library.

**Alternatives considered:** Python/FastAPI + HTMX + Kotlin (matches
planning-agent, but three languages and two UIs). Capacitor-wrapped
web app (cannot run in the background to pick up changes).

**Consequences:** UI is written once. Android builds are heavier
than Kotlin. planning-agent is unaffected because it talks to Nudge
over HTTP and MCP.

---

## 2026-11-12 Phone schedules reminders locally

**Context:** Todoist reminders sometimes never arrived, with no way
to find out why, and a swiped notification was gone for good.

**Decision:** The phone registers exact alarms for upcoming
reminders. Server push is used only for "re-sync" and as a backup
when the phone has not confirmed a due reminder. Reminders stay
unacknowledged until completed, scheduled or snoozed.

**Alternatives considered:** Server-sent push only (depends on
network and vendor delivery at the moment the reminder is due).

**Consequences:** Reminders work offline. Needs exact-alarm
permission and a boot receiver, and a delivery log to make failures
visible.

---

## 2026-11-12 SQLite with Litestream on Fly.io

**Context:** One user, small data, existing Fly.io account.

**Decision:** SQLite on a Fly volume, continuously replicated with
Litestream.

**Alternatives considered:** Postgres (more to run, no benefit for
one user).

**Consequences:** Single instance only. Restores are a file copy.

---

## 2026-11-12 Google sign-in with one allowlisted account

**Context:** The owner uses Google sign-in for everything.

**Decision:** Google OIDC for web and phone, restricted to one
configured account. planning-agent uses an API token.

**Alternatives considered:** Local password (one more credential to
manage).

**Consequences:** No user table. The allowed account is deployment
configuration, not code.

---

## 2026-11-12 Own recurrence engine on a small RRULE subset

**Context:** Items store an RFC 5545 rule. A full RFC library
(Ical.Net) is large and hard to review; the owner needs to be able
to read the code that decides when things come due.

**Decision:** `RecurrenceRule` in `Nudge.Core` supports FREQ (DAILY,
WEEKLY, MONTHLY, YEARLY), INTERVAL, BYDAY, BYMONTHDAY, BYMONTH,
UNTIL and WKST. Everything else (COUNT, BYSETPOS, sub-daily
frequencies, ...) is rejected at parse time with a message. A date
is tested against the rule with a plain predicate and the next
occurrence is found by checking days one at a time.

**Alternatives considered:** Ical.Net (full RFC, but a dependency
whose edge cases we would not control). Generating occurrences
period by period (faster, more code, more ways to be wrong).

**Consequences:** Easy to read and to test. The importer (M4) must
list Todoist items whose rule falls outside the subset. Searching
by day is slow in theory but irrelevant for one user.

---

## 2026-11-12 Missing month days move to the end of the month

**Context:** RFC 5545 skips dates that do not exist, so "monthly on
the 31st" would fire seven times a year and a 29 February item
once every four years.

**Decision:** A day of the month that does not exist is moved back
to the last day of that month. This applies to BYMONTHDAY and to
the day taken from the start date. Numbered weekdays (the fifth
Friday) are still skipped when they do not exist.

**Alternatives considered:** Strict RFC behaviour (surprising for a
to-do list). RFC 7529 `SKIP=` (more syntax for one behaviour).

**Consequences:** A deliberate difference from RFC 5545 that any
export to iCalendar would need to account for.

---

## 2026-11-12 Recurrence works on dates; completion uses the rule's day

**Context:** Rescheduling one occurrence must not change the rule,
and completing once must advance exactly once, including after an
occurrence was moved or completed early or late.

**Decision:** Recurrence is computed on `DateOnly` in the owner's
time zone; the time of day is attached afterwards by
`LocalTimeResolver` (a skipped time moves forward by the gap, a
repeated time uses the first). A `Recurrence` holds rule, mode and
start date. Completing a fixed-schedule item yields the first
occurrence after the later of the completion day and the day the
rule placed the occurrence on, not its possibly moved due date.
After-completion items yield the first day at least one interval
after completion that satisfies the BY parts.

**Alternatives considered:** Advancing from the due date (an
occurrence moved earlier and completed would come round again).
Queueing every missed occurrence of an overdue item (a pile of
stale copies).

**Consequences:** An item must store the rule's occurrence day
separately from its due date. Daylight-saving changes cannot move
an item to another day.

---

## 2026-11-13 An item keeps its due date apart from its repeat rule

**Context:** In Todoist, changing a due date could silently drop the
repeat rule. The two named M1 regression tests guard against this.

**Decision:** `Item` holds `DueDate`/`DueTime`, a `Recurrence` and an
`OccurrenceDate` (the day the rule placed the current occurrence
on). `SetDue` touches only the due date and time. The rule changes
only through `Repeat` and `StopRepeating`. `Complete` advances from
`OccurrenceDate` and leaves a repeating item open; it finishes the
item only when it does not repeat or the series has ended.
`ClearDue` is refused on a repeating item. Completing an item that
is already finished throws.

**Alternatives considered:** One "set due" call taking an optional
rule (the Todoist shape; omitting the rule is how rules got lost).
Letting a repeating item have no due date (nothing to show or
remind on).

**Consequences:** The API needs separate operations for "reschedule"
and "change how it repeats". Retried requests are the API's job
(idempotency keys); the domain advances once per `Complete` call.

---

## 2026-11-13 Defer date moves with a repeating item

**Context:** A repeating item deferred until two days before it is
due would otherwise reappear at once after being completed.

**Decision:** On completion the defer date keeps the same number of
days ahead of the new occurrence as it had ahead of the old one,
measured from the rule's day, not a moved due date. A defer date
later than the occurrence is dropped.

**Alternatives considered:** Clearing it (item shows immediately).
Leaving it (same effect, and stale).

**Consequences:** "Defer" on a repeating item acts as a lead time.

---

## 2026-11-13 Reminders are an instant or an offset from the due date

**Context:** Rescheduling must never alter reminders, yet a reminder
has to follow the item to its new day.

**Decision:** A `Reminder` is either a fixed instant or a signed
wall-clock offset from the due date and time. A due date without a
time counts as 00:00, so +9h is "09:00 on the day" and -6h is
"18:00 the day before". The offset is added on the wall clock and
then resolved by `LocalTimeResolver`, so it survives clock changes.
Offsets are limited to 366 days. A relative reminder on an item
with no due date, and any reminder on a finished item, has no fire
time.

**Alternatives considered:** Storing computed fire times (must be
rewritten on every reschedule). A separate "days before plus time of
day" kind (a second mechanism for what a signed offset already
does).

**Consequences:** Rescheduling and repeating never write to
reminders. A fixed-instant reminder on a repeating item fires once.
Delivery state (scheduled, fired, shown, acknowledged) is not
modelled yet; that is M5.

---

## 2026-11-13 EF Core in Nudge.Web, migrations applied at startup

**Context:** `Nudge.Core` has to stay free of storage code. There is
one app, one SQLite file and one process using it.

**Decision:** `NudgeDbContext` and its mappings live in
`Nudge.Web/Data`, on EF Core 10, the newest line that runs on
.NET 10; it brings Microsoft.Data.Sqlite with it, so the two cannot
be on different versions. Migrations are generated with the
`dotnet-ef` tool pinned in `dotnet-tools.json`, committed, and
applied by the app when it starts, before it serves anything.
Startup first removes any migration lock left by a process that was
killed, because EF Core would wait for it for ever.

**Alternatives considered:** A separate `Nudge.Data` project (two
more projects with no second user of them yet). Applying migrations
as a deploy step, by bundle or script (one more step to forget, and
nobody but the owner to review the SQL).

**Consequences:** A migration that fails stops the app at startup,
where the Fly health check shows it. A test fails if the model and
the migrations disagree. A merged migration is never edited; a new
one is added. EF Core moves to 11 only together with .NET 11.
Removing the lock is only safe while a single process uses the
database, and depends on EF Core's lock table; a test covers it.

---

## 2026-11-13 Stored values are readable and sort correctly

**Context:** The owner must be able to read the database with any
SQLite tool, and queries must be able to sort and compare in SQL.

**Decision:**
- Ids are made by the entities (version 7 GUIDs) and stored as
  text. The database never generates one.
- Instants are UTC text of fixed width,
  `2026-11-13T04:30:00.0000000Z`. The offset they were created with
  is not kept.
- Dates are `2026-11-13`, times of day `14:30:00`, a reminder's
  offset `-00:30:00`.
- `ItemState` and `RecurrenceMode` are stored by name. `Priority` is
  stored as its number, because it is a scale and has to sort.
- How an item repeats is three columns on the item (the rule as
  RRULE text, the mode, the start day), all null if it does not.

**Alternatives considered:** The SQLite provider's own format for
instants (local time with an offset: it does not sort, and EF Core
refuses to compare it in SQL). Numbers for every enum (unreadable,
and reordering an enum would change what rows mean). One JSON
column for the repeat rule (harder to read and to constrain).

**Consequences:** Instants are read back in UTC. Renaming a member
of `ItemState` or `RecurrenceMode`, or renumbering `Priority`, needs
a migration that rewrites the rows; a test pins the formats. The
entities refuse enum values that are not defined, so EF Core's own
conversions can be used as they are.

---

## 2026-11-13 The database repeats the rules the entities keep

**Context:** "Data cannot be wrecked through the API" should not
depend on every write going through a correct entity.

**Decision:** Check constraints: an item has all of rule, mode,
start day and occurrence day, or none; no due date means no due
time and no rule; a reminder is an instant or an offset, never both
or neither. Foreign keys: a reminder goes when its item goes; a
project that still has items or projects under it cannot be
deleted. One rule is new here because an entity cannot check it
alone: context names are unique, ignoring the case of ASCII
letters.

**Alternatives considered:** Trusting the entities alone (one wrong
query or hand edit away from a row that completes for good instead
of repeating).

**Consequences:** Changing one of these rules needs a migration.
The API has to turn a duplicate context name into a clear error.
What deleting a project with things in it should do is left to the
soft-delete task; until then the database refuses it.

---

## 2026-11-13 Items are read whole, projects all together

**Context:** The entities assume they hold everything that belongs
to them. A half-loaded item looks like an item without reminders. A
project read without its parent looks like a top-level project, and
`MoveUnder` cannot see a loop through a parent it was never given.

**Decision:** Every query for items brings their project, contexts
and reminders along, in a single SQL query. Code that uses
`Ancestors` or `MoveUnder` reads all projects first; there are few.
A project or context that already exists is read through the same
`NudgeDbContext` before it is given to an item.

**Alternatives considered:** Naming what to load at each call
(forgetting is silent). Lazy loading (needs unsealed entities with
virtual members, and hides queries). Split queries (several round
trips that can each see a different state).

**Consequences:** Reading items joins four tables, which is fine at
this size. The rule for projects is a convention the database
cannot enforce: the endpoint that moves a project needs a test,
through HTTP, that a loop is refused.

---

## 2026-11-13 Four lists, four priorities; finished is not a list

**Context:** VISION.md names the GTD lists and says items have
priorities, without fixing either. Todoist has four priority levels
and nothing like the lists.

**Decision:** An open item is on exactly one list: `Inbox`,
`NextAction`, `WaitingFor` or `Someday`. A new item starts in the
inbox. Priority is `None`, `Low`, `Medium` or `High`. Being finished
is not a list: `CompletedAt` records it, and the item keeps the list
it was on. Setting a list, priority or repeat mode that does not
exist is an error, because any number can be cast to an enum and an
item on a list that does not exist would be shown nowhere.

**Alternatives considered:** A `Completed` list (the item would
forget which list it was on, which undo needs in order to put it
back). Lists the owner can define (nothing in VISION.md asks for
them).

**Consequences:** Every view of open items has to leave out items
that have `CompletedAt`. The Todoist import (M4) has to map
Todoist's four priorities onto these four and decide which list each
imported item goes on. There is no way yet to reopen a finished
item; undo needs one.

---

## 2026-11-13 Every save is recorded by the context, row by row

**Context:** "Every change is logged and can be undone" has to hold
for every write there will ever be, including the ones nobody has
written yet. Writes come from the owner and from an agent.

**Decision:** `NudgeDbContext` records what it saves. One save is
one `Change` (number, time, `Source`, `Description`) with one entry
for each row added, changed or removed, written in the same
transaction as the rows. An entry holds the table, the row's key and
the values before and after, as JSON keyed by column name, each
value in the form the column holds. It is worked out from EF Core's
change tracker, not from the entities, so a new table or column is
logged without anything being added. Saving is refused until
`Source` says who is saving. The change number is the one id the
database makes: it gives the order changes were saved in, which a
clock or a random id cannot be trusted to do.

**Alternatives considered:** An event raised by each operation (a
new operation that forgets to raise one leaves a silent gap).
Triggers in SQLite (they would catch writes that go round the app,
but they are SQL to keep in step with every column, and cannot say
who made the change). One log row for each changed column (more
rows, nothing gained).

**Consequences:** Only saving through the context is logged:
`ExecuteUpdate`, `ExecuteDelete` and hand-written SQL must not be
used on these tables. The values before a change are the ones the
context read, so a request that reads, waits and writes while
another one writes in between logs what it believed, not what was
there; the endpoints should take the write lock before they read.
The log holds the same content as the tables, in the same file and
the same backup, and is never pruned. A test fails if a column is
not logged.

---

## 2026-11-13 Deleting marks a row; nothing the owner made is removed

**Context:** "Deletes are soft." The storage task also left open
what deleting a project with things in it should do.

**Decision:** Items, projects and contexts have `DeletedAt` and a
`Delete` method that sets it. The context refuses to remove their
rows, so there is no other way to delete one. Queries leave marked
rows out unless they ask with `IgnoreQueryFilters`. Deleting a
project marks everything under it at the same time, in one change:
its sub-projects at any depth and the items in them
(`DeleteProjectAsync`). Deleting a context leaves its links to items
in place, hidden, so the context is back on those items if the
deletion is undone; meanwhile its name can be used again. Reminders
of a deleted item do not fire. Reminders and the links between items
and contexts have no mark: taking one off an item removes the row,
and the change log keeps what it held.

**Alternatives considered:** Refusing to delete a project that still
has things in it (safe, but tedious, and deleting can be undone
anyway). Treating everything under a deleted project as deleted
without marking it (one row to write, but every query, and later the
phone, would have to follow the chain of parents to know whether an
item is deleted). A "deleted" list (the item would forget which list
it was on).

**Consequences:** A view of deleted things has to ask for them.
Nothing is ever really removed; emptying the trash is not built.
Only `DeleteProjectAsync` takes a project's contents with it:
calling `Project.Delete` on its own leaves its items showing with no
project, and nothing checks for that when saving. An undo that would
bring a deleted context back is refused while another context has
its name.

---

## 2026-11-13 Undo puts rows back in SQL and is itself a change

**Context:** Anything in the log has to be undoable, including what
an agent did an hour ago, after the owner has changed other things.
The entities deliberately have no way to set, say, an old occurrence
date.

**Decision:** `UndoAsync` takes one change back by returning each
row it touched to the values the log gives: changed columns get
their old values, a removed row is inserted again, an added row
goes. Adding an item, project or context is taken back by marking it
deleted, because other rows may have come to depend on it. It is all
or nothing, in one transaction, and refused when

- a value it would put back has been changed again since (checked
  column by column, so later changes to other columns do not
  matter);
- the database's own constraints object; or
- afterwards something not deleted would belong to something
  deleted, or a project would be under itself, and was not before.

The undo is recorded as a new change that names the one it took
back, so it can be undone in turn. A change cannot be undone twice
while its undo stands.

**Alternatives considered:** Undoing through the entities (each
would need a back door that sets any field, which is what they were
built not to have). Only ever undoing the latest change (useless
once owner and agent take turns). Overwriting on conflict (loses the
later change without saying so).

**Consequences:** Undoing a completion is how a finished item is
reopened, and undoing a deletion is how something is restored; there
is no separate operation for either. The SQL is built from table and
column names in the log, so they are checked against the model
first. An entry made before a column was renamed or dropped, or
before the way a value is stored was changed, is refused with a
message rather than undone; a migration that does such a thing
should rewrite the log entries too if they still need to be
undoable.

---

## 2026-11-14 The owner's time zone is required configuration

**Context:** `Item.Complete` needs the owner's time zone to know what
day an item was completed on, and so which occurrence comes next. A
wrong zone moves items by a day without anyone noticing. Where it is
configured was left open.

**Decision:** `Nudge:TimeZone` (environment variable
`Nudge__TimeZone`) holds an IANA id. It is read and checked when the
app starts, before anything is served: outside Development a missing,
unknown or non-IANA value stops the app with a message saying what
to set. In Development an unset value falls back to the machine's
zone, and the startup log names the zone in use. The repository is
public, so the owner's zone is not committed: it is set on Fly as a
secret.

**Alternatives considered:** A default such as UTC (completions in
the evening would land on the next day, silently). A zone sent by
each client (one owner has one zone; a client that forgot it would
do the same damage). The zone in `fly.toml` (public).

**Consequences:** The first deploy of this code fails at startup
until the secret is set. Tests always set a zone with daylight
saving, America/New_York.

---

## 2026-11-14 One route group; every write goes through one runner

**Context:** "Every change is logged and can be undone" and "agent
writes support dry-run and idempotency keys" must hold for write
endpoints nobody has written yet. Authentication comes in a later
task.

**Decision:** The API is mapped under one route group, `/api`, which
is where authentication will be attached. Every write endpoint is
mapped through `MapWrite`, which hands the request to `WriteRunner`.
The runner checks the query and body, sets `Source` (from
`ChangeSource`, the one place the auth task will change) and
`Description`, takes the write lock before anything is read, runs
the endpoint's work, saves, and then rolls back (dry run) or stores
the idempotency record and commits. A test lists the app's
endpoints and fails if a write endpoint lacks the runner's mark or
is missing from the catalog of requests that the guarantee tests
send to every write endpoint.

**Alternatives considered:** An endpoint filter around ordinary
handlers (it cannot capture the response body for replays without
running the result twice). Each endpoint doing it itself (one
forgotten step is a silent gap).

**Consequences:** Handlers do not save or answer; they change
entities and return a `WriteOutcome`. A new write endpoint fails the
guard test until it is added to `WriteCatalog`.

---

## 2026-11-14 Every write returns its change; a dry run is a rollback

**Context:** An agent needs to know what a write did, to be able to
undo it, and to try a write without making it.

**Decision:** Every write answers `{dryRun, change, data}`. `change`
is the change log entry, in the same shape as
`GET /api/changes/{id}`, or null if nothing changed; `data` is the
resource after the write (the item for its due date, rule, contexts
and reminders; the undone change for an undo; null after a delete).
`?dryRun=true` runs the same code and saves, so the database's
constraints are checked, then rolls the transaction back: nothing is
kept, the answer is 200 (unless it replays a kept answer; see the
entry on idempotency keys), `change.id` is null, and ids of anything
created are not real. Creates answer 201 and send no `Location`, so
a replay can repeat the answer exactly.

**Alternatives considered:** Working out a dry run with
`ChangeRecorder.Capture` alone (skips the constraints, and an undo
writes SQL that it would not see). Marking dry runs with a header
only (easy to miss). Bodies of the resource alone (the change number
needed for undo would be in a header).

**Consequences:** Anything a write will do outside the database (the
push in M5) must happen after the commit, and be skipped for a dry
run.

---

## 2026-11-14 Idempotency keys are kept in a table of their own

**Context:** STATUS.md suggested a nullable unique `IdempotencyKey`
column on `Changes`. A replay has to return the first answer, and a
request that changes nothing has no change to hang a key on.

**Decision:** `IdempotencyRecords` holds the key, method, path, a
fingerprint, the status and body of the answer, the change it made
and when. It is written in the same transaction as the change. It is
not in the change log and undo never touches it, so a retry after
its change was undone is still a replay, never a second write. The
fingerprint is SHA-256 of the method, the path and the exact bytes
of the body; the query is left out, so a dry run and the real request
are the same request. The path is taken as routing reads it, in
lower case and without a trailing slash, so an id in upper case is
the same request; an id spelt another way (without hyphens, in
braces) still counts as a different request. The same key with another fingerprint is 422.
A request that fails stores nothing, so it can be put right and sent
again with its key. Keys are optional, compared exactly, and never
pruned. The auth task may make them mandatory for agent tokens.

**Alternatives considered:** The column on `Changes` (cannot hold
the answer, and misses writes that change nothing). Hashing the body
as canonical JSON (more code, for clients that reorder properties on
a retry; those get 422). Storing failed answers (a client could not
correct a request without a new key).

**Consequences:** Concurrent requests with the same key queue on the
write lock; the second is answered from the record. Records grow by
one row per keyed write.

---

## 2026-11-14 Completing a repeating item names its occurrence

**Context:** Two identical "complete" requests without a key would
advance a repeating item twice.

**Decision:** Completing a repeating item requires `occurrence`, the
day the rule placed the occurrence being completed on
(`repeat.occurrence`); any other day is 409 with
`currentOccurrence`, and none is 400. For an item that does not
repeat `occurrence` is optional, and sending one is 409, because the
client's view is out of date. There are no ETags: rows have no
version column, and one would be logged and put back by undo.

**Alternatives considered:** `If-Match` with ETags (a version column,
and its values going backwards on undo). Accepting a duplicate (the
fault Todoist had).

**Consequences:** A known limit: in after-completion mode, completing
exactly one interval early gives back the same occurrence, so a
duplicate without a key passes the check. The item ends up exactly
as after one completion and the second records no change (a test
pins this), but only the idempotency key fully protects against
duplicates.

---

## 2026-11-14 Requests are read strictly

**Context:** An input that is silently ignored is how an agent
wrecks data while believing it did something else: `dry_run=true`
would be a real write, and a PATCH with a due date would leave the
date alone and report success.

**Decision:** A write takes no query parameter but `dryRun`, which
must be `true` or `false`. A body must be a JSON object sent as
`application/json`; a property that is unknown (property names are
case-sensitive), repeated, null where it cannot be, or of the wrong
type is a 400 naming it. A PATCH that names the due date, the rule,
contexts, reminders or completion is told which endpoint to use. In
a PATCH a property left out is kept and null clears it where that
means something. Reads refuse unknown query parameters too. Enum
names are accepted in any case, which is how System.Text.Json reads
them; numbers are refused.

**Alternatives considered:** The framework's lenient defaults
(case-insensitive names, numbers in strings, unknown properties
ignored).

**Consequences:** Clients must send exactly what the OpenAPI
document describes; a test ties the documented PATCH fields to what
the handlers apply.

---

## 2026-11-14 JSON, errors and the OpenAPI document

**Context:** The agent, the web UI and the phone all read the same
API.

**Decision:** camelCase names; enums as camelCase strings
(`nextAction`, `fixedSchedule`); instants in UTC with a `Z`, and an
offset required on input; dates `2026-11-20`; times `14:30:00`; a
relative reminder as `offsetMinutes`; the rule as RRULE text in
canonical form. Change log entries in responses keep the stored form
(PascalCase column names, upper-case ids) so they read like the
tables. Errors are problem details (RFC 9457): 400 with `errors` per
field, 404 for a missing or deleted thing, 409 for what the data as
it stands refuses (domain rules, a refused undo with `reasons`, a
context name in use, a stale occurrence), 413, 415, and 422 for a
reused key. The OpenAPI document is generated by ASP.NET Core and
served at `/openapi/v1.json` in every environment, with the XML
comments as descriptions.

**Alternatives considered:** A `TimeSpan` string or ISO 8601
duration for offsets (harder to write and to read correctly when
negative). Lower-case ids in the change log (would differ from the
tables and from the log's stored text).

**Consequences:** Ids appear in lower case in resources and upper
case in change log entries; compare them without regard to case.

---

## 2026-11-14 An undo can run inside a transaction it is given

**Context:** A dry run of an undo, and an idempotent undo, need the
undo to happen inside the request's transaction. `UndoAsync` opens
its own and refuses to run inside another.

**Decision:** `UndoWithinAsync` does the same work inside the open
transaction, under a savepoint, so a refused undo leaves the
transaction as it found it and the caller decides whether to commit.
`UndoAsync` is unchanged and still refuses an open transaction.

**Alternatives considered:** A callback inside `UndoAsync` for the
caller's extra writes (harder to follow).

**Consequences:** Two ways to undo, sharing one body; the API uses
the second.

---

## 2026-11-14 Refusals from Nudge.Core are logged, because a bug looks the same

**Context:** `Nudge.Core` signals a broken rule with
`InvalidOperationException` ("already completed") or
`ArgumentException` (a blank title), and the API answers those with
409 and 400. A programming error inside Core (a null `.Value`, a
`Single()` on the wrong count) throws the same types, so it would be
answered as the client's mistake and never show up as a failure.

**Decision:** Core is not changed in this task. Every problem the API
makes from an exception (in `Domain.Call`, `Domain.Refused` and the
undo endpoint) carries that exception, and is logged at Warning with
it, the method, the path and the status, when it is turned into a
response. The request body is not logged. Problems the API finds
itself (an unknown property, a stale occurrence) have no exception
and are not logged.

**Alternatives considered:** Leaving it (a Core bug would be
invisible). Answering every `InvalidOperationException` with 500
(every rule Core refuses would look like a crash).

**Consequences:** A Core bug shows in the log as a Warning, not as a
500, so it is found by reading the log, not by an alert. Follow-up,
which needs the owner's agreement because it changes Core and its
tests: give Core one exception type of its own for broken rules (for
example `RuleViolationException`), have the API map only that type,
and let everything else surface as a 500.

---

## 2026-11-14 API tokens are random, stored as hashes, made on the command line

**Context:** VISION.md asks for API tokens beside Google sign-in.
The clients are the planning agent (through the MCP server, M6), the
Android app (M5) and the web UI (M3). Google sign-in belongs to M3.

**Decision:** A token is `nudge_` followed by 32 bytes from
`RandomNumberGenerator` in base64url. Only its SHA-256 hash, in hex,
is stored, in the table `ApiTokens` (id, name, hash, created,
revoked), so a copy of the database or a backup gives no usable
token. A name is 1 to 64 letters, digits, `-`, `_` or `.`, is
unique ignoring the case of ASCII letters among all tokens, revoked
ones included, and cannot look like a GUID, because `revoke` takes a
name or an id. Tokens are made, listed and revoked only by a command
line on the same executable (`dotnet Nudge.Web.dll token create
<name>`, `token list`, `token revoke <name-or-id>`), which prints a
new token once on stdout and everything else on stderr. It reads the
app's configuration for the database, applies pending migrations as
startup does (only when some are pending, so on the running server
it leaves the migration lock alone), and needs no time zone. There
is no HTTP endpoint for tokens, so a token cannot mint another. No
expiry, no scopes, no record of last use, and no rate limiting:
256 random bits cannot be guessed, and recording use would make
every request a write.

**Alternatives considered:** Tokens managed over HTTP (a leaked
agent token could make itself a successor; that belongs behind
Google sign-in in M3). Storing the token encrypted (the key would
sit next to it). A slow hash such as PBKDF2 (only needed for
guessable secrets; it would cost every request). Names compared
exactly ("Agent" and "agent" would read as one in the log).

**Consequences:** A lost token cannot be shown again; revoke it and
make another, under a new name. After the first deploy the owner
makes the first token by hand on the server. Expiry, scopes and
last use are deferred; adding last use should not be a write per
request. The web UI may add token management behind sign-in in M3.

---

## 2026-11-14 Every endpoint needs a token unless it opts out

**Context:** An endpoint added later must not be open by mistake,
and a refusal should not help anyone probe for tokens.

**Decision:** A custom authentication scheme reads only
`Authorization: Bearer <token>` (the scheme name in any case; never
the query string or a cookie), hashes the token and looks up an
active one by hash. The principal carries the token's id and name.
The authorization fallback policy requires an authenticated user,
so every endpoint is protected unless it allows anonymous requests;
exactly two do: `/healthz` (Fly's health check) and
`/openapi/v1.json` (it describes a public repository's API). A path
that matches no endpoint is 401 too without a token. Every failure
(no header, another scheme, an empty, malformed, unknown or revoked
token) is the same 401 with `WWW-Authenticate: Bearer` and the same
problem details. Authentication runs before the write runner, so a
refused request reads no body and writes nothing, not even an
idempotency record. Neither a token nor the header is logged. The
OpenAPI document has an HTTP bearer scheme, and every operation that
is not anonymous requires it and documents the 401.

**Alternatives considered:** `RequireAuthorization()` on the `/api`
group (an endpoint mapped outside it would be open). Distinct
answers for unknown and revoked tokens (they tell an attacker what
exists). A 404 for unknown paths without a token (it maps the API
for anyone).

**Consequences:** Tests fail if any endpoint but those two becomes
anonymous, if any other endpoint answers without a token, if a
refused write changes anything, or if a token, its hash or the
header reaches the log. The web UI's sign-in (M3) will be a second
scheme next to this one.

---

## 2026-11-14 Tokens are security state; the change log names them

**Context:** The change log records every save and undo puts rows
back. A token row in it would put hashes into API responses, and an
undo of a revocation would bring a token back.

**Decision:** Like `IdempotencyRecords`, `ApiTokens` is left out of
the change log and out of undo: making or revoking a token records
no change, and an undo of an entry naming the table is refused.
Every change made through the API is recorded with the source
`api:<token name>`, set in `ChangeSource.For`, which refuses to name
a request that was not authenticated. Idempotency keys stay optional
and are not scoped per token: the request fingerprint does not
include the token, so two tokens sending the same key and request
get one result. The MCP server (M6) must always send a key.

**Alternatives considered:** Logging token rows with the hash left
out (undo would still revive a revoked token). Keys scoped per token
(one owner; a retry from a rotated token should still be a replay).
Keys mandatory for agent tokens (there are no kinds of token yet;
the MCP server is where the rule belongs).

**Consequences:** Who made and revoked tokens, and when, is in the
token table itself, not the log. Renaming a token is not offered,
because old changes would name a token that no longer has the name.

---

## 2026-11-15 The token command never creates or migrates a database

**Context:** The entry of 2026-11-14 on API tokens said the token
command applies pending migrations as startup does, so that it works
on a fresh database. A security review showed what that allows: run
without `ConnectionStrings__Nudge` (a `fly ssh console` session
without the image's environment, say) it created `nudge.db` where it
ran and minted a working-looking token into it, exit 0; and run
while the app was starting after a deploy, it could migrate beside
the app, after dropping the migration lock.

**Decision:** This replaces that part of the earlier entry. The
database must already exist and have no pending migrations; the
command never calls the migration or lock code. It opens the file
with SQLite's `Mode=ReadWrite`, which fails on a missing file, so
creating one is impossible rather than only checked. A missing file
is refused, exit 1, with the path looked at and
`ConnectionStrings__Nudge` named; a pending migration is refused,
saying to start the app or wait for it to finish starting. The
`Database: <file>` line stays first on stderr. Separately, the
request log category `Microsoft.AspNetCore.Hosting.Diagnostics`,
which writes each URL with its query string, is held at Warning in
code, so a token sent in the query cannot reach the log whatever
the settings file says.

**Alternatives considered:** Keeping the migration and only warning
about a new file (a warning on stderr is easy to miss in a script).
Creating the database but refusing to mint into an empty one (the
stray file would still be left behind).

**Consequences:** The first token can only be made after the app
has started once on the database. Tests make their databases the
way startup does before running the command.

---

## 2026-11-15 The alarm spike is a separate MAUI project, merged on its own

**Context:** M2 asks whether MAUI delivers exact alarms reliably on
the owner's phone. The M1 pull requests (#2 to #6) were still open,
and the spike must not touch the server's build or CI.

**Decision:** The spike is `spikes/AlarmSpike`, its own project and
not in `Nudge.sln`, on `m2-alarm-spike` cut from main (PR #7), so it
can be merged before or after the M1 stack. It is a real MAUI app
(`MauiApplication`, a MAUI page), Android only, because the question
is whether alarms arrive when the MAUI process must start cold for
the broadcast; the receivers themselves use only Android APIs and
two files, never a MAUI page or service. Android 8.0 (API 26) and
later, target API 35; Release builds a plain APK for arm64 and x64,
signed with the local debug key, to sideload. The repository's
`Directory.Build.props` applies, so warnings are errors there too;
the build has none. No network permission, and only invented test
text.

**Alternatives considered:** A plain .NET for Android app (lighter,
but it would not answer the MAUI question). Adding the project to
`Nudge.sln` (CI would then need the Android workload). Basing the
branch on the M1 stack (it could not be merged on its own).

**Consequences:** CI and the Docker image never see the spike, but
merging it to main still starts the gated deploy job. Nothing from
the spike is meant to survive into M5 as is.

---

## 2026-11-15 The alarm spike targets .NET 9

**Context:** The .NET 10 SDK on the development machine has the
MAUI and Android workload manifests but not their packs, so
`net10.0-android` does not build there, and installing workloads
was not allowed in that session. The .NET 9 SDK and its MAUI 9 and
Android 35 packs are installed.

**Decision:** `net9.0-android` with MAUI 9.0.51 (the workload's
version, restored from NuGet), and a `global.json` in the spike's
folder that selects the .NET 9 SDK (9.0.205, rolling forward within
9.0). The README says how to move to .NET 10 (`dotnet workload
install maui-android`, then change the target and `global.json`).

**Alternatives considered:** Installing the .NET 10 workloads (not
allowed without the owner). A `global.json` at the root (it would
change the server's SDK).

**Consequences:** .NET 9 is at or near the end of its support. That
is acceptable for a throwaway spike; M5 must use a supported
version. Alarm delivery is Android's work in either version; MAUI's
start-up cost, which the spike measures, may differ a little.

---

## 2026-11-15 Exact alarm permissions for a sideloaded app

**Context:** `setAlarmClock` needs exact-alarm permission on
Android 12 and later. Android 12 and 12L only know
`SCHEDULE_EXACT_ALARM`, which the user can revoke and which newer
versions deny by default; Android 13 added `USE_EXACT_ALARM`,
granted at install and not revocable, which Google Play allows only
for alarm and calendar apps.

**Decision:** Declare `USE_EXACT_ALARM`, and `SCHEDULE_EXACT_ALARM`
with `maxSdkVersion="32"`. Nudge is sideloaded, so Play's policy
does not apply, and a reminder app is the case `USE_EXACT_ALARM`
exists for. Also `POST_NOTIFICATIONS`, requested at first start on
Android 13 and later, and `RECEIVE_BOOT_COMPLETED`. The app never
asks to be exempt from battery optimisation, so the test shows
whether `setAlarmClock` gets through without it; the page shows
whether it is exempt.

**Alternatives considered:** `SCHEDULE_EXACT_ALARM` on every version
(revocable, and off by default on Android 14 for new installs).
Asking for the battery exemption (it would hide what the test is
about).

**Consequences:** If Nudge ever goes to the Play Store this needs
revisiting. M5 can copy these declarations.

---

## 2026-11-15 How the alarm spike behaves and what it logs

**Context:** The spike's log is the evidence for the M2 checklist,
and VISION says a swipe is not an answer.

**Decision:** Pending alarms are a tab-separated file in private
storage, rewritten atomically; the event log is an append-only text
file in the app's folder on shared storage, so `adb pull` reads it
from a Release build, and each line also goes to logcat. Every line
has local time with offset and milliseconds. Each process start is
logged with how long MAUI took to start; each fire with its delay
against the intended time (LATE over 10 s, the pass threshold) and
the Doze, screen and battery saver state. Notifications use one
high-importance channel, category reminder, not ongoing. Complete
removes the alarm; Snooze brings it back in 2 minutes; Schedule
opens the app through an activity intent (Android 12 and later
refuse an activity started from a receiver behind a notification)
and removes the alarm, as the spike has no time picker. A swipe or
"Clear all" (the delete intent) is logged and the alarm comes back
in 30 s, a test value. The boot receiver (`BOOT_COMPLETED`,
`MY_PACKAGE_REPLACED`, `QUICKBOOT_POWERON`) registers pending
alarms again, fires overdue ones at once as LATE and re-posts
unanswered notifications. The app is not direct-boot aware. Opening
the app re-registers nothing; a button does.

**Alternatives considered:** SQLite (a dependency for a few lines).
The log in private storage only (a Release build cannot be read
with `adb run-as`). Re-registering whenever the app opens (it would
hide whether the boot receiver worked).

**Consequences:** The re-notify interval in VISION's open questions
is still open; 30 s is only for testing. An alarm due between a
reboot and the first unlock fires late, at the unlock; M5 could use
direct-boot storage to avoid that.

---

## 2026-11-15 Testing Doze with alarm clocks

**Context:** On the emulator, `dumpsys deviceidle force-idle` was
refused while an alarm clock was due within the hour, and
scheduling one while forced ended deep Doze. Android does not enter
deep Doze when an alarm clock is due within `min_time_to_alarm`
(1 hour by default), and leaves Doze to deliver one.

**Decision:** The spike has a 3-hour button for a Doze test by hand
(screen off, phone still, overnight). The adb route in the README
first stops Play services from resetting device settings
(`device_config set_sync_disabled_for_tests until_reboot`), shortens
`min_time_to_alarm` to a minute, forces Doze, schedules, and puts
everything back afterwards. A pass is judged by the delay and by
`get deep` showing IDLE or IDLE_MAINTENANCE until the alarm, not by
the `doze:` value at delivery, which is usually "no".

**Alternatives considered:** A 60-minute alarm for the Doze step (it
can never meet deep Doze).

**Consequences:** On the emulator, with that setting shortened, an
alarm fired 3.8 s late through forced deep Doze with the process
dead. The real result must come from the phone.

---

## 2026-11-15 A finished item cannot be given a repeat rule

**Context:** CodeRabbit (PR #2) found that `Item.Repeat` on a
finished item installed the rule and new dates but kept
`CompletedAt`. The item then repeated on paper, could not be
completed, and its reminders stayed silent. The API reached this
through `PUT /api/items/{id}/repeat`.

**Decision:** `Repeat` throws `InvalidOperationException` on a
finished item, before changing anything, as `Complete` does. The API
answers it with 409, dry runs included. To make a finished item
repeat, undo its completion first.

**Alternatives considered:** Reopening the item in `Repeat` (a second
way to reopen, next to undo, which the 2026-11-13 decisions keep as
the only one; and a reopening that is a side effect of setting a
rule is easy to miss).

**Consequences:** A finished repeating series cannot be restarted with
a new rule without an undo. If the owner wants that, an explicit
reopen operation is the place for it.

---

## 2026-11-15 Project foreign keys use ClientNoAction, not Restrict

**Context:** CodeRabbit (PR #3) said that with `DeleteBehavior.Restrict`
on the optional `Items.ProjectId` and `Projects.ParentId`, EF Core
sets the key to null on tracked dependents when their project is
removed. A test confirmed it: the tracked item lost its project, and
the tracked child project its parent, in the change tracker. The
save was still refused, by the change log's rule that project rows
are never removed, so the database was not touched.

**Decision:** Both relationships use `DeleteBehavior.ClientNoAction`:
EF leaves tracked dependents alone and the database refuses the
delete. Migration `KeepTrackedDependentsOnProjectRemoval` changes the
foreign keys from `ON DELETE RESTRICT` to SQLite's default,
`NO ACTION`, which also refuses a delete of a row still referenced
(the foreign keys are not deferred). SQLite cannot alter a foreign
key, so the migration rebuilds `Items` and `Projects`.

**Alternatives considered:** Keeping `Restrict` and relying on the
change log's rule (the tracked objects are still changed, and a
caller that catches the refusal and saves again would save them).
Turning off cascade timing for the whole context (it would change
other relationships too).

**Consequences:** One more migration, which copies both tables when
it runs. A test upgrades a database with rows from the `ApiTokens`
migration and checks that they come through.

---

## 2026-11-15 The Android app is written in Kotlin, offline-first

**Context:** The plan was a .NET MAUI Blazor Hybrid app sharing
Razor components with the web UI, with the M2 spike to show whether
MAUI could deliver exact alarms. The owner wants the most native and
fastest app possible, and does not want a .NET runtime and a WebView
on the phone. The owner also wants offline use to be seamless, as in
Todoist: no signal needed, sync in the background.

**Decision:** The Android app is Kotlin with Jetpack Compose. It
keeps a local database, applies changes locally and syncs in the
background. The recurrence engine is written a second time in
Kotlin. The server stays the authority: offline changes are queued
and replayed with idempotency keys, and the server's answer replaces
the phone's. Recurrence test cases are kept as a data file that both
engines run, the two named regression tests among them. The owner
made this decision on 2026-11-15, before the MAUI spike was run on
the phone.

**Alternatives considered:** MAUI Blazor Hybrid (a WebView UI on the
.NET runtime: slower start, larger app, the least native). MAUI with
native controls (one recurrence engine, but still the .NET runtime
the owner objected to). A Kotlin thin client that asks the server
for everything (no second engine, but no offline use).

**Consequences:** "One language" in VISION.md is replaced. There is
no shared UI library; the web UI's components are its own. The
recurrence rules exist twice and can drift, which the shared test
cases and the server's authority are there to contain. The server
needs an endpoint for changes since a sync point before M5. M2
becomes a Kotlin alarm spike; the MAUI spike (PR #7) was closed
without merging, and its DECISIONS.md entries of this date apply
only to that closed branch. A second toolchain (Android Studio,
Gradle) is needed, in CI too.

---

## 2026-11-15 The Kotlin alarm spike uses platform APIs only

**Context:** M2 has to show that a native Kotlin app delivers exact
alarms on the owner's phone before the real app (M5) is built. The
MAUI spike (PR #7) was closed without merging, so its behaviour,
permissions and log format, recorded in its DECISIONS.md entries of
this date, would otherwise apply to nothing on main.

**Decision:** The spike is a standalone Gradle project in
`spikes/AlarmSpikeKotlin`, not part of `Nudge.sln`; the server's
build, tests and CI never see it. It uses only the Android platform
APIs (`Activity`, `Notification.Builder`,
`AlarmManager.setAlarmClock`, views built in code): no Compose, no
AndroidX, no other libraries, so what it shows is about Android
itself. It is built with Gradle 8.11.1, the Android Gradle Plugin
8.7.3 and Kotlin 2.0.21; the Gradle wrapper is committed with the
distribution's SHA-256 pinned. It keeps the MAUI spike's application
id `nudge.spike.alarms`, and carries over its behaviour, permissions
(`USE_EXACT_ALARM`, `SCHEDULE_EXACT_ALARM` up to API 32, boot and
notification permissions), constants and log format, which this
entry now records for main. The event log falls back to the app's
private storage while shared storage is not mounted, moves those
lines over later, and never throws, so logging cannot crash a
receiver.

**Alternatives considered:** Compose and AndroidX, as M5 will use
(closer to the real app, but more start-up code and dependencies
between the alarm and the measurement). Building the spike inside
the future app's project (nothing to reuse yet; it would tie the
throwaway code to M5's structure).

**Consequences:** M5 will add Compose and AndroidX, so its start-up
can be slower than the spike's; the spike's cold-start numbers are a
lower bound. The spike needs the Android SDK and a JDK 17 to build,
outside CI. Installing it over the MAUI build needs an uninstall
first, as the two are signed with different keys.

---

## 2026-11-16 The web UI is static server-rendered Blazor in Nudge.Web

**Context:** M3 adds a web UI to the same app. Its writes must go
through the same path as the API's (logged with a source,
undoable), and it has to be testable without a browser for most of
it.

**Decision:** Razor components in `Nudge.Web/Components`, rendered
on the server per request (static SSR) with Blazor's enhanced
navigation and forms; no interactive render mode, so no circuit and
no WebSocket. Every action is an ordinary HTTP request with its own
`HttpContext` and request-scoped `NudgeDbContext`. Changes made
through the web UI are recorded with the source `web`
(`ChangeSource.WebUi`). The UI's writes will reuse the write
runner's core, split from its HTTP parsing (second M3 pull
request). The components are the web UI's own; there is no shared
Razor library.

**Alternatives considered:** Interactive Server (a long-lived
circuit holds a DbContext and has no request to name the source).
WebAssembly calling `/api` with the cookie (a second client project,
and the cookie would have to open the API). `web:<email>` as the
source (puts personal data in the log and the API's answers).

**Consequences:** Pages are plain HTML and can be tested with
`WebApplicationFactory`. Interactivity, if ever wanted, can be added
to single components later.

---

## 2026-11-16 Google sign-in is a cookie scheme apart from the API's

**Context:** VISION.md asks for Google sign-in restricted to one
account, next to the API tokens. The API refuses cookies today, and
must keep doing so: a cookie sent by the browser to the API would
let another site write.

**Decision:** Two more schemes: `OwnerCookie` (cookie
`__Host-nudge`: Secure, HttpOnly, SameSite=Lax, 30 days sliding) and
`Google` (OpenID Connect, authority `https://accounts.google.com`,
code flow with PKCE, scopes `openid email`, callback
`/signin-google`; the id token's issuer must be
`https://accounts.google.com` or `accounts.google.com`, the two
forms Google documents). The API token stays the default scheme
and the fallback policy stays the API token's; the web UI's endpoints
require the policy `Owner` (the cookie scheme, an identity of type
`Owner`). So the cookie is never read on the API side and a token
never opens a page. At sign-in the id token's `email` must equal
`Nudge:Owner:Email`, ignoring case, with `email_verified` true; if
`Nudge:Owner:Subject` is set the `sub` must equal it too. Otherwise
no cookie is set, the refusal is logged without the address, and
the browser goes to `/access-denied`. The cookie keeps only `sub`
and `email`, and is checked against the configuration again on
every request (`OnValidatePrincipal`), so a change of owner, or
sign-in no longer configured, shuts out a cookie made before. Sign
out is a POST with an antiforgery token. Return addresses after
sign-in are followed only when they are a path on this site. The
settings are `Nudge:Google:ClientId`, `Nudge:Google:ClientSecret`,
`Nudge:Owner:Email` and `Nudge:Owner:Subject`, all deployment
secrets. If any of the first three is missing the app still starts,
logs a warning, does not register the Google scheme, and every page
stays locked (`/signin` says sign-in is not configured); the API is
unaffected. There is no development sign-in in the app; tests drive
the real handler against a fake Google in the test project.

**Alternatives considered:** Adding the cookie to the fallback
policy (opens the API to cross-site requests). The OAuth-only
Google package (no id token, so no verified-address claim to check).
Failing at startup without the settings (every merge deploys, and
the OAuth client does not exist yet). Matching on `sub` only (the
owner knows the address, not the id).

**Consequences:** Real Google sign-in is unverified until the owner
creates the OAuth client. A signed-out cookie replayed by someone
who copied it still works until it expires; there is no server-side
session list.

---

## 2026-11-16 Forwarded proto is trusted; cookie keys live on the volume

**Context:** Fly's proxy ends TLS and forwards plain HTTP to port
8080, so without help the app builds an `http://` redirect address
for Google. Data Protection keys, which encrypt the cookies, are
made fresh in each container unless kept somewhere.

**Decision:** Only `X-Forwarded-Proto` is read, from any sender
(the known proxies and networks are cleared): the app is reachable
only through Fly's proxy, which sets it. `X-Forwarded-For` and
`X-Forwarded-Host` are not read, so a request cannot change the
host in the redirect address. Keys are kept as files in
`Nudge:DataProtection:KeysPath`, set to `/data/keys` in `fly.toml`,
under the application name `Nudge`; when it is unset (tests,
`dotnet run`) the keys live in an in-memory key repository, so the
default folder in the user's profile (or `~/.aspnet` in a
container) is neither read nor written. Problem-details status
pages now apply only to the API side (`/api`, `/healthz`,
`/openapi`); a path of the web UI that matches nothing needs the
owner signed in, then shows the `/not-found` page.

**Alternatives considered:** Keys in the database (they would fall
under the change log's rules). A catch-all fallback route for the
not-found page (it took part in matching the API's routes and
turned their requests without a content type into 404s).

**Consequences:** If the app is ever exposed other than through
Fly's proxy, the forwarded proto must be restricted to that proxy.
The keys are not encrypted at rest and are not in the Litestream
backup; losing them only signs the owner out.

---

## 2026-11-16 The web UI's writes run the API's work through the runner's core

**Context:** Every change must be logged with its source, undoable,
and safe to send twice. The API's write endpoints already guarantee
this through `WriteRunner`, but the runner read its input from an
HTTP request and the handlers read ids from the route through the
`HttpContext`.

**Decision:** `WriteRunner` is split. `ExecuteAsync` takes a
`WriteRequest` already read and checked (source, description, body,
the properties it names, route values, dry run, key, method, path,
fingerprint) and does what the runner always did: set the source,
take the transaction before reading, run the work, save, roll back a
dry run, keep the idempotency record, commit. `RunAsync`, the API's
adapter, reads and checks the request as before and calls it; the
API's answers are unchanged. `Write<TBody>` takes route values
instead of the `HttpContext`. The handlers in `ItemEndpoints` and
the others are `internal`, and `WebWrites` calls those same
functions, each in a DI scope of its own as an API request would
be, with the source `web`, the API endpoint's description, method
and path, and a key from the form. Each form carries a key made when
the page is rendered (`web-` and a GUID), so a form sent twice is
carried out once; the same key with other values is refused on the
page. The key's fingerprint is taken from the posted form itself
(the page's path and every field but the antiforgery token), so a
step after authorization and antiforgery (`UseUiReplay`) can
recognise a form sent again with a key already carried out and
answer it as the first time, even when that write took the form off
the page (Blazor would otherwise refuse a post for a form it no
longer renders). It only reads the record. Where to go after a
write is a hidden field of the form, always reduced to a path on
this site. Pages are rendered and forms handled by Blazor's static
server rendering: a form posts back to its page with the
antiforgery token, the write runs, and the browser is sent back to
the page with `?change=<number>`, where a notice offers to undo it.
A refusal is shown in the form, not as problem details.

**Alternatives considered:** The browser calling `/api` with the
cookie (opens the API to cross-site writes). Writes of the UI's own
that call `Nudge.Core` directly (a second write path to keep
honest). Blazor's `[SupplyParameterFromForm]` binding (one fixed
form name per component, which repeated forms in a list do not fit).

**Consequences:** One write path for the API and the UI. The UI's
idempotency records look like the API's, under keys that start with
`web-`. Undo from the web UI is the same undo.

---

## 2026-11-16 What "weekly review" and "missed reminders" mean for now

**Context:** M3 asks for both views. Neither has support in
`Nudge.Core`: there is no record of reviews, and no record of which
reminders the phone showed or the owner acknowledged (that is M5).

**Decision:** The weekly review is a read-only checklist: the number
of items in the inbox, projects that have no open next action of
their own (items in projects under them do not count), waiting for,
someday/maybe, open items due before the owner's today, and those
due today or in the six days after it. Missed reminders are, for
now, every reminder of an open item whose `FireTime` for the item as
it stands (the current occurrence, for a repeating item) is not
after now; a reminder of an item without a due date and a relative
offset never fires, so is never missed. Next actions leave out items
deferred past the owner's today and list an item under each of its
contexts, by name, with those without a context last. The page says
the missed list is provisional.

**Alternatives considered:** Storing "last reviewed" dates
(nothing asks for them yet). Waiting for M5 for missed reminders
(the view would be empty until then).

**Consequences:** Until M5 adds acknowledgement, a missed reminder
stays listed until the item is completed or rescheduled or the
reminder removed. M5 must replace the definition, not add to it.

---

## 2026-11-16 The browser smoke test runs in CI, over HTTPS, with a fake Google

**Context:** M3 asks for a Playwright smoke test in CI. Google
sign-in cannot be used in a test, the app's cookies are Secure only,
and `dotnet test` must stay green on a machine without a browser.

**Decision:** A project of its own, `tests/Nudge.Web.UiTests`, with
`Microsoft.Playwright` and xunit. It serves the real app with
`WebApplicationFactory.UseKestrel` on a free port of `localhost`,
over HTTPS with a self-signed certificate made for the run (the
browser is told to accept it), on a temporary database. Sign-in goes
through the app's real OpenID Connect handler, pointed at the fake
Google the web tests use (its file is linked, not copied): the
fake's sign-in page is served by the test on the app's host, through
a startup filter in the test project, and posts a code straight
back. One test walks the owner's day in Chromium, by clicking, and
checks that no step was a full page load. It runs only with
`NUDGE_PLAYWRIGHT=1` and is reported as skipped otherwise. CI
installs Chromium with the built project's `playwright.ps1` after
the build, sets the variable for the test step, and uploads a trace,
a screenshot, the console errors and the app's warnings when it
fails.

**Alternatives considered:** Plain HTTP (the app's antiforgery,
with its cookie set to Secure only, refuses every request that is
not HTTPS). A Playwright route standing in for Google (routes do not
see a request reached by a redirect). The smoke test inside
`Nudge.Web.Tests` (every run of the web tests would need the
Playwright package and its browser install).

**Consequences:** The test needs a browser download in CI (about
200 MB with its dependencies). Running the app with `dotnet run` on
the `http` launch profile shows a 500 on every page for the same
antiforgery reason; use the `https` profile.

---

## 2026-11-24 A repeated quick capture is answered by the page, not the replay middleware

`WebUi.UseUiReplay` answers a form sent again with a used key from
the form's own `then`, before the page runs, because Blazor would
refuse a form the first write took off the page. The header's
quick capture is never taken off: it is on every page that shows
it, including an item or project page whose record has gone (see
`QuickAdd.PageIsGone`). Replaying it from `then` sent the repeat of
a capture from a gone page to not-found instead of the inbox. So
the middleware now skips the `quick-capture` form; the page runs,
the write runner carries the repeat out once under the same key and
returns the same change, and the page picks the destination as it
did the first time. Every other form is still replayed by the
middleware.

---

## 2026-11-29 The web UI becomes interactive (Blazor Interactive Server)

**Context:** The owner has not used the web UI yet and wants it to
feel like an app, as Todoist does: a ticked item goes at once with
an Undo bar, details open in place, fields save without a page
load. Static SSR (decision of 2026-11-16) reloads the page on every
action and needs a script for each bit of feedback (`capture.js` in
PR #19).

**Decision:** Move the web UI to Blazor's Interactive Server render
mode, page by page, starting with the inbox and next actions. Writes
still go through `WebWrites`, each in a scope of its own, so the
change log, the `web` source, undo and idempotency stay as they are.
Which app-like behaviours to build is not fixed in advance: the
owner will start using the app and the UI is refined from that use.

**Alternatives considered:** A separate TypeScript front end on the
JSON API (most app-like, but a second toolchain, a new way for the
browser to sign in to the API, and a full rebuild; offline use is
the Android app's job anyway). Keeping static SSR and adding scripts
(never quite feels like an app). The 2026-11-16 objections to
Interactive Server no longer hold: no circuit holds a DbContext,
because each write opens its own scope, and the source is the fixed
`ChangeSource.WebUi`, which needs no request.

**Consequences:** The browser keeps a WebSocket to the server; a
dropped connection shows a reconnect state. bUnit or browser tests
replace some `WebApplicationFactory` page tests. PR #19's highlight
script is to be redone as part of an interactive quick-add.

---

## 2026-11-29 How the inbox and next actions update in place

**Context:** The first M3.5 pull request turns on Interactive Server
(decision above) for the inbox and next actions. Blazor's circuit
has no request, and the writes, the notice and the tests were all
built around posted forms.

**Decision:**
- Only the lists are interactive: `InboxLive` and `NextActionsLive`
  are islands with `@rendermode InteractiveServer` inside the static
  pages. The layout, header capture, sign-out, notice and every
  other page stay static and post their forms as before.
- `WebWrites` keeps every write. A scoped `InPlaceCircuit` (a
  `CircuitHandler`) tells it the write comes from a circuit; then the
  owner is the circuit's user, read once when it connected, and
  checked on every write against the configuration as it is then,
  with the cookie's own rule (`OwnerAuthentication.StillAllowed`):
  an owner changed in the configuration shuts out an open circuit
  (refused, nothing written). Signing out in another tab does not
  reach an open circuit, as the cookie holds no state on the server;
  the change is recorded as `web`, and the
  idempotency key is kept with a fingerprint of the API write itself
  (method, path, body), since there is no posted form. A key is made
  per row (or per capture, or per Undo bar) as shown, and renewed
  after a write that succeeded.
- The islands read in a scope of their own on each load, so no
  circuit holds a database context between reads. (`ItemFacts`
  still injects `UiQueries`, so a circuit-scoped context is created
  but never queried.)
- The circuit's endpoints under `/_blazor` take the pages'
  `RequireAuthorization`: not signed in, they redirect to sign-in.
- The notice a page is opened with (`?change=`, from a static form)
  stays the layout's; the island's own Undo bar shows only writes
  made in place, and CSS hides the layout's once it appears.
- After a write, refused or not, the list's buttons ignore clicks
  for 1 second from when the list is drawn again, because the list
  moves under the pointer: the next row up into a
  completed one's place, the Undo bar's own Undo in place of the
  last, a repeating item on its next occurrence. The second click of
  a double click would land on that. The capture does not wait.
  Three browser tests (complete, a repeating item, Undo) fail
  without the hold.
- The list is read again after every write, refused or not, since a
  refusal may come from a change made elsewhere. An error that is
  not a refusal is logged and shown in the list ("See the Changes
  page for whether it was saved") rather than ending the circuit.
- Before the circuit connects and the list is read, the buttons and
  the capture field are disabled (Blazor replaces the server-rendered
  markup when it connects, which would lose typing); the capture gets
  the focus back once it is live. Until the list is read it shows
  nothing, so the circuit's first render is briefly blank rather than
  "The inbox is empty".
- Reconnect: a bar at the top says "Connection lost.
  Reconnecting...", or "Could not reconnect" with a Reload button;
  an unhandled error shows "Something went wrong" with Reload.

**Alternatives considered:** The whole app interactive (global
render mode): the layout, sign-out, header capture and the replay
middleware all depend on the request, and every page would need
rework at once. No prerendering: the lists would be empty until the
circuit connects, and the HTTP tests could not read them. A fresh
key per click: a double click would then be two writes, with only
the busy flag between them.

**Consequences:** Tests that posted the inbox or next actions forms
over HTTP now post the same forms on static pages (the waiting
list's rows, the header capture, a project's rows), or were
replaced: `InPlaceWriteTests` drives `WebWrites` as a circuit does
(including the first named M1 regression test), and the browser
tests in `InPlaceTests` drive the pages. An Organize row opened
before the circuit connects closes again when it connects.

---

## 2026-11-30 The app shows its version: 0.1.<CI run> and the commit

**Context:** The owner could not tell which build was deployed.
Deploys wait for approval, and runs for STATUS.md-only commits are
often left unapproved, so "the latest main" is not a safe guess.

**Decision:** The version is `VersionPrefix` in
Directory.Build.props, `0.1.$(NudgeBuildNumber)`. The deploy job
passes the CI run number (`github.run_number`) and the commit
(`github.sha`) to `flyctl deploy` as Docker build args; the
Dockerfile hands them to `dotnet publish` as `NudgeBuildNumber` and
`SourceRevisionId`, which the SDK joins into the informational
version (`0.1.57+<sha>`). `.git` is not in the Docker build
context, so the build cannot find the commit itself. A local build
is `0.1.0`, with the commit the SDK finds in the checkout.

The web UI shows it in the bottom right corner of every page,
signed in or not ("v0.1.57 · 1a2b3c4", the full commit on hover),
below the Undo and connection bars and not clickable. `/healthz`
returns `version` and `commit` too, for checking with curl.

**Alternatives considered:** A version bumped by hand: it would be
forgotten, and two deploys could show the same number. The commit
alone: it identifies a build but does not say which of two is
newer. The run number does both; the first two parts can be raised
by hand for a release that deserves it.

**Consequences:** Run numbers count every CI run, pull requests
included, so deployed versions rise but skip numbers. The version
and commit are public through `/healthz` and the sign-in pages;
the repository is public, so this tells nothing new.

---

## 2026-12-01 Deploys need no approval; Markdown-only changes skip CI

**Context:** Every push to main, STATUS.md updates included, started
a deploy that waited for the owner to approve the `production`
environment. The owner found the approvals annoying, and
`production` is the only environment, so the owner turned the
approval off in GitHub.

**Decision:** A push to main deploys as soon as the tests pass.
The CI workflow ignores pushes and pull requests that change only
Markdown files (`paths-ignore: '**.md'`), since the app does not use
them: project-doc updates neither run tests nor deploy.

**Alternatives considered:** Keeping the approval and leaving doc
runs unapproved, as before: the owner's call was that it is not
worth the clicks. Ignoring only STATUS.md: the other docs are just
as unused by the app.

**Consequences:** Merging a pull request is deploying it. A push
that mixes Markdown with anything else still runs in full. If a
check is ever made required for merging, a Markdown-only pull
request would wait for it forever; the check would then need a
job that always runs.

---

## 2026-12-01 Captures read basic date words, shown and dismissed in place

**Context:** "every friday eat a snack" was saved whole as a title,
with no due date. PR #19 added date words to the static capture
forms with a page script, `capture.js`, but the inbox became
interactive in the meantime (decisions of 2026-11-29) and the PR no
longer merged. Its review found two faults: the highlight and the
saved item could disagree on a line ending in spaces, and a refused
capture could lose the dismissal of its date words. The M3.5 task
"Quick add with date words" rebuilds it on main and supersedes #19.

**Decision:**
- What is read is PR #19's, chosen by the owner on 2026-11-24: at
  the start of the line and only with a title after it, every day,
  weekday, week, month or year; every and a weekday name; every
  week or 2 weeks, optionally on a weekday; every 3 or 6 months;
  today, tomorrow and a weekday name. The words leave the title.
  Repeats are on a fixed schedule. A weekday means the next one,
  today included. The API takes titles literally, as before.
- One pattern, `CapturePhrase.Words`, decides both what the page
  highlights and what the server reads: `Read` takes the words it
  matches and parses only those. The pattern requires spaces or
  tabs and then a non-space character after the words, so
  "every week on friday " (no title) highlights and saves
  "every week" with the title "on friday".
- Both sides read the text the same way, since .NET and JavaScript
  differ on white space and letter case: only spaces and tabs are
  trimmed (`CapturePhrase.Trim`, and the script's own trim), the
  gaps between words are spaces and tabs, a title starts with a
  character neither counts as white space (listed out, as their
  `\s` differ on U+0085 and U+FEFF), and the pattern is matched
  without a case flag against the text with only A to Z lowered,
  so no other letter folds to one (the Kelvin sign to k).
- Tests: a table test in `CapturePhraseTests` checks the highlight
  against `Read`, trailing spaces and those characters included,
  but it runs the pattern in .NET only. The script's side is
  covered by browser tests in `CaptureHighlightTests`, which type
  the same kind of lines, pending words and the odd characters
  included, and check what is highlighted.
- Words with only spaces after them so far (`PendingWords`) are
  marked as pending (a dotted underline, not the accent), and a
  backspace can dismiss them before the title is typed; they are
  not read as a date until a title follows.
- One component, `CaptureBox`, with a script beside it
  (`CaptureBox.razor.js`), loaded on every page. A backspace is
  seen as `beforeinput` with `deleteContentBackward` (phone
  keyboards send no key name for it), and only when the event can
  be cancelled and is not part of an IME composition; otherwise
  the keystroke goes through and nothing is kept. The overlay is
  drawn in
  the browser, so the highlight never waits for the server. The
  words dismissed are kept on the field (`data-capture-dismissed`)
  and rendered back by the server: in place, the inbox's
  `InboxLive` holds them (the script calls `Dismiss`); on the
  header's quick-add they go in the hidden `plainTitle` field, now
  the words rather than `1`. A dismissal lasts while the text
  starts with those words as whole words (followed by the end, a
  space or a tab, so "every week" dismissed does not cover
  "every weekday standup"), and is dropped only after a successful
  capture, so a refusal keeps the text and the dismissal.
- The header's quick-add stays a static posted form for now. The
  approved design made it an interactive island with its own Undo
  bar, but some 25 form tests (antiforgery, replay, idempotency,
  a capture from a page since deleted) use it as their static
  form, and the replay middleware and `QuickAdd.PageIsGone` are
  built around it. Moving it is left as its own task; the same
  `CaptureBox` already works on it.
- A capture whose words were read as a date is recorded as
  "Create item 'meeting notes', due Mon 7 Dec" (with the repeat in
  words when there is one), so a misread shows in the Undo bar and
  the notice. A capture without date words is still "Create item".
- The status line for screen readers is kept: "Date: friday.
  Backspace to keep it as text."

**Alternatives considered:** Highlighting by a round trip on every
keystroke (the overlay would show stale text on a slow phone
connection, and a server cannot cancel a backspace). A separate
"pending" state left out, so that the highlight appears only with a
title: then a backspace after the words would delete the title's
first letter instead, and dismissing would hardly ever work.

**Consequences:** The first script of the web UI's own. Without it
the words are still read, with no highlight and no way to dismiss
them; a title that really starts with such a word then needs Undo.
The change log's description of a capture with a date names its
title; it is app data, shown to the owner. The server log never
gets it: a refused web write is logged by its method and path, not
its description.

---

## 2026-12-02 Items keep rolling forward; completions are logged apart

**Context:** A repeating item is one row that moves to its next
occurrence when completed, so past occurrences leave no trace.
Projects and contexts were also reviewed against a tags-only model
(Gmail-style nested labels with a type).

**Decision:**
- Keep the single rolling row per item. Add an append-only
  `Completion` record (item, occurrence date, completed at) written
  with every completion, for history, stats and undo.
- Keep projects and contexts apart. A project is exclusive (at most
  one per item, nested as a tree); contexts overlap and stay flat.
  Path-like names such as `tidyHouse/kitchen` may later be accepted
  as quick-add syntax for choosing a project, not as storage.

**Alternatives considered:** A template plus one row per occurrence
(edits to a single occurrence, but far more complexity for one
user). Typed nested tags only: needs a "one project tag per item"
rule the database cannot enforce as simply as a nullable project,
and loses project completion, next-action checks and cascade delete.

**Consequences:** Completions made before the log exists are not
recoverable, so it should land soon. Possible later additions,
undecided: a `Kind` on contexts, and project state (active, someday,
done) for the weekly review.

## 2026-12-02 What a completion record holds, and how undo treats it

**Context:** The `Completion` record decided above needed a shape,
a way in that no write can skip, and a rule for undo, which
otherwise only ever adds to the log.

**Decision:**
- A row holds the item, `OccurrenceDate` (the rule's day, null if
  the item does not repeat), `DueDate` (the day it was due, which
  differs once an occurrence is rescheduled; null if none) and
  `CompletedAt` (UTC). No due time, no local day, no "finished"
  flag and no source: each can be worked out, or is in the change
  log already.
- `Item.Complete` makes the row and returns it. Item keeps it in a
  private field mapped as a navigation that is never loaded, so it
  is saved in the same change as the item and the history is read
  from `Completions`, not from the item.
- Saving a changed or removed completion is refused. Undoing a
  completion removes its row, as for any added row without
  `DeletedAt`, and undoing that undo puts the same row back.
- An after-completion item completed again on the same day, for the
  same occurrence, is answered without completing it when doing so
  would leave the item exactly as it is
  (`CompletingWouldChangeNothing`):
  the second is then the first request sent again without an
  idempotency key. If the item was rescheduled, deferred or made to
  repeat differently since, it is completed and recorded again. A
  keyless retry that lands after the owner's midnight is not caught
  and records a second row; accepted, since keyed retries cover it.

**Alternatives considered:** Occurrence date only (loses whether
it was done on time). Marking an undone completion instead of
removing it (the table would hold completions that did not stand;
the change log already keeps the trail). A public `Completions`
list on Item (it would look like the history but hold only what
was made since the item was read).

**Consequences:** Stats and undo-last-completion can read
`Completions` by item and time, which is indexed. A completion
entry now appears beside the item's in every completing change.

---

## 2026-12-03 Item details are edited in place, field by field

**Context:** The item page posted a form per section, each with its
own Save button, and the Edit form sent all six of its fields on
every save, so a page left open put back whatever had been changed
elsewhere since. M3.5 asks for the details to be edited in place,
as the inbox and next actions already are (decisions of
2026-11-29).

**Decision:** (the choices marked * are to confirm by the owner)
- The details are an island, `ItemLive`, with
  `@rendermode InteractiveServer` inside the static `ItemPage`,
  built on `InPlaceView` like `InboxLive`: its own reads in a scope
  of their own, writes through `WebWrites` (change log, `web`
  source, undo, idempotency), the Undo bar, and fields disabled
  until the circuit is up.
- Each field saves on its own: selects, the checkbox and the date
  and time fields on change; the title on losing the focus or on
  Enter; the notes on losing the focus only *. Nothing is sent on
  each keystroke. A field whose value is what the item already has
  sends nothing.
- An edit sends only the property it changes (a PATCH with that one
  field). The last write of a field wins; there is no concurrency
  token. Each due edit sends one field (the date, or the time) and
  keeps the other as it is in the write transaction: the web UI's
  write to `PUT /api/items/{id}/due` keeps a field it leaves out,
  while the API's own request still replaces both. The field edited
  is sent as typed. Only an explicit date clear removes the due
  date, and a time on an item with no due date (cleared elsewhere
  since the page was drawn) is refused. A mode change sends the rule
  as the page shows it, which puts back a rule changed elsewhere
  since the page was last drawn.
- Saves wait their turn and are sent in the order made; none is
  dropped *. The buttons and the Undo bar's undo take their turn in
  the same queue: a click while a field is being saved waits, and
  is not dropped. Only a second click of the same button while its
  write waits or within 1 second after it is ignored, as the second
  click of a double click (a repeating item completed twice, an
  undo undone). The Undo bar takes back the change it showed when
  it was clicked, even if it has been drawn again since (this now
  holds for the inbox and next actions too).
- A refusal is shown under its field, and the field keeps what was
  typed; reading the item again leaves such a field (or one with a
  save still waiting) as it is. An empty title is refused, and the
  item keeps its title *.
- The due date and time save when either changes; a time needs a
  date *, and an empty date clears the due date (the "Clear the due
  date" button stays). A date change keeps the stored time exactly,
  fractions of a second included. Setting the due date never touches
  the repeat rule (the second named M1 regression test, kept).
- Repeat: how often, the custom rule (on losing the focus or Enter)
  and the mode each save the rule. Nothing is sent before there is
  a rule: no choice yet, Custom with no rule typed, or Custom just
  chosen with the rule as shown (it only opens the rule to be
  typed). A mode change then sends the rule as shown. Stopping the
  repeat, or an undo, draws the section again from the item.
  "Starting" is kept and sent only with the next rule change *,
  then cleared, unless another start was typed meanwhile; it is
  read when the save's turn comes, so a start already sent is not
  sent again. A rule refused under a preset can be emptied to use
  the preset, and the refusal says so.
- Whether a save changes nothing is decided against the item read
  again when its turn comes, not the page's copy, which is stale
  if reading it after a write failed. The browser tab's title
  follows the item (a small script, `ItemLive.razor.js`), as the
  static page sets it only once.
- Writes made in place run off the circuit's thread (`Task.Run` in
  `InPlaceView`). SQLite does its work synchronously, so while a
  write ran the circuit took none of the page's events; typing done
  meanwhile arrived after the write had redrawn the field, and
  Blazor, taking the field to hold the typed text already, did not
  put it back. This holds for the inbox and next actions too.
- Complete is in place, with the hold and the Undo bar *.
- Delete stays a form the page posts, outside the island *: the
  item and the page go together, and the replay and idempotency
  tests of a form whose page is gone keep using it.
- The form handlers' reading of the fields moved to `ItemEdits`,
  which the island calls. Due edits read the unedited field inside
  the same transaction that applies the change.

**Alternatives considered:** Saving text as it is typed, after a
pause (more writes and undo entries, and a refusal mid-word). One
Save button for the whole page (not in place). Disabling the other
fields while a save runs (a quick Tab through the page would stall).

**Consequences:** The HTTP tests that posted the item page's forms
now make the same writes as the circuit does (`ItemInPlace`, from
the fields the page was sent with), under the same names and with
the same assertions; the notice's "Done:" text is checked through
the change the Undo bar reads, and in the browser. Browser tests in
`ItemDetailsTests` drive the page, including each refusal shown
under its field, the queue, the double click guard and Complete.
The time field gets its step before its value, as the browser
drops the seconds of a value set while the step is a minute.
Without the circuit the page
shows the item but its fields are disabled; only Delete works.

## 2026-12-05 Typing reminder minutes chooses Custom

**Context:** On the item page the owner typed minutes for a reminder
while When still showed "09:00 on the due day", pressed Add reminder,
and was refused ("Choose Custom to use the minutes you typed"). It
read as the app failing. The owner also asked for easy reminders at
the due time, 30 minutes before and 1 hour before.

**Decision:**
- Typing in the minutes field sets When to Custom on the page.
- Choosing a preset again after typing still refuses rather than
  dropping the minutes; `ReminderPresets.Resolve` is unchanged, so
  a write naming a preset with minutes is refused as before.
- A "30 minutes before the due time" preset joins at the due time,
  15 minutes, 1 hour and 1 day before. These count from the due
  time, so they are offered only when the item has a due time; an
  item with a due date but no time now gets a hint saying so.

**Alternatives considered:** Showing the minutes field only under
Custom (a larger change to the page); using typed minutes whatever
When says (silently overrides a choice on screen).

## 2026-12-05 UX polish: the first two batches of #28

**Context:** The owner found the web UI awkward without being able
to say why. A walkthrough on invented data found ten friction
points (issue #28) and grouped them in three batches. The owner
asked for the first two ("daily loop" and "editing") and left the
design calls to Claude.

**Decision:**
- Six M3.5 tasks, done one at a time in this order, each its own
  pull request: plain Undo text; date words at the end of a
  capture; lighter rows with a quick date control; a Today view;
  a fuller Organize; the item editor in a panel. The small,
  independent ones go first; the rows come before the Today view,
  which reuses them; Organize and the panel come last, as they
  build on the row's date control.
- Today lives at `/today`, first in the navigation. The landing
  page stays the Inbox for now; switching it is a one-line change
  once the view has been used.
- Today shows items that are not completed or deferred past today,
  in any list but Someday, in three groups: Overdue, Today, Next
  seven days.
- Quick dates: Today, Tomorrow, This weekend (the coming Saturday;
  on a Saturday or Sunday, the next one), Next week (the coming
  Monday), Pick a date. On a repeating item they move only that
  occurrence, as rescheduling does in the API; the rule and its
  reminders stay.
- The complete checkbox is a button whose accessible name names
  the item; its behaviour (and the Undo bar) is unchanged.
- The item page stays at its address for direct links; the panel
  shows the same editor over the list.
- Every write keeps going through `WebWrites`; the named M1
  regression tests stay as they are.

**Alternatives considered:** Making Today the landing page at once
(changes where every capture habit starts, before the view is
tried); one large pull request for both batches (too much to
review).

## 2026-12-05 Lighter list rows and the quick date menu

**Context:** M3.5's third task (#28, items 2 and 3): the rows of the
inbox and the next actions were heavy, and moving a date meant a
trip to the item page.

**Decision:**
- The complete button is a round, empty box drawn inside a full-size
  target (44px on a phone), named "Complete '<title>'". Its form,
  key, occurrence and Undo bar are as before. The static rows
  (project page, Waiting, Someday, Missed) get the same look, since
  ItemRow shares the markup; their forms still post.
- A row's facts are one line, cut short with an ellipsis, with no
  chip backgrounds. Only a due date today (accent) or late (red) has
  a colour. In rows the project is plain text, not a link: a link
  must be 44px high on a phone, which would make the line two
  touch targets tall. This holds on every list, the weekly review's
  too; the item page still links it.
- The quick date control is a native popover (`popover` and
  `popovertarget`), not a script: the browser closes it on Escape,
  a click or tap outside, and a choice, and Tab moves from the
  button into it. It is anchored under its button with CSS anchor
  positioning where supported, centred where not, and a sheet along
  the bottom on a phone. Its choices are buttons, not an ARIA menu
  with arrow keys.
- The popover lets the click that closes it, and a double click's
  second click on a choice, go on to what is underneath. A small
  script (`DateMenu.razor.js`) stops both in the capture phase:
  the click after a pointerdown outside an open menu, and a click
  whose count is two or more within 600 ms of a choice.
- A choice's day is worked out when it is clicked, on the server,
  in the owner's zone; opening the menu draws its days again. After
  a choice the focus goes back to the row's date button (the next
  row's if the row has gone), which is no longer held after a
  write, so that it can take the focus.
- Choices: Today, Tomorrow, This weekend (the coming Saturday; on a
  Saturday or Sunday, the next one), Next week (the coming Monday,
  which on a Sunday is tomorrow), Pick a date (a date field and a
  Set button, as a date field sends a change for every typed
  digit), and Clear only for a dated item that does not repeat.
  Each shows its day. Today is the owner's, from `OwnerTimeZone`.
- A choice is the item page's write (`WebWrites.UpdateDueAsync`,
  date only, the time kept; or `ClearDueAsync`), through
  `QuickDates.SetAsync`, so the change log, source, undo and
  idempotency are the same, and a repeating item moves one
  occurrence.
- Organize on the inbox is a small chevron button named
  "Organize '<title>'" with `aria-expanded`, on the row's line; it
  shows the same form below the row.

**Alternatives considered:** A script-driven ARIA menu (more code,
and the popover already does the closing and focus); `@onchange` on
the date field (writes a partial year while typing); keeping the
project a link and the facts on a 44px line on phones (rows almost
as tall as before).

---

## 2026-12-05 Web changes say what happened to which item

**Context:** The Undo bar showed "Done: Edit item (change 3)." and
"Done: Complete item (change 5).", and the Changes page listed web
edits without the item they touched (#28, item 7). A web write's
description was a fixed literal, the API endpoint's, chosen before
the write was carried out.

**Decision:**
- The web UI's writes describe themselves in plain words
  (`ChangeWords`): "Completed 'Water the plants'; next on Tue 8
  Dec", "Moved 'Book recommendation from Sam' to Next actions ·
  Work", "Changed the due date of 'Call the bank' to Mon 7 Dec".
  The words are worked out in the write's own transaction, after
  its work and before the save, from the item as the write left
  it, so they say what was done (the next occurrence, the project
  as saved), not what the page asked for. Every write still goes
  through `WebWrites` and `WriteRunner`.
- Dates are absolute ("Mon 7 Dec", with the year when it is not
  this one), never "Tomorrow": the words are kept and read later.
- An undo is "Undid: " and the words of the change it took back;
  taking back an undo is "Redid: ", and taking that back "Undid: "
  again, so the prefixes do not pile up.
- The Undo bar shows the words as a sentence, with no "Done:" or
  "Undone:" and no change number; the Changes page keeps the
  number in its # column.
- A refused write gets no words: the work throws before they are
  made, and the refusal is still logged by method and path only.
- Changes made through the API keep their endpoint's description
  ("Complete item"); undoing one from the web is "Undid: Complete
  item".
- Captures keep their words for now ("Create item", or "Create
  item 'meeting notes', due Mon 23 Nov" with date words), because
  pull request #29 changes the capture code and its tests.

**Alternatives considered:** Working the words out on the page,
before the write (it cannot know the next occurrence, and a page
left open would describe a stale item); making the API's
descriptions name the item too (agents read them, and the API's
contract would change for no request of theirs); keeping "Done:"
before the words (redundant once they are in the past tense).

**Consequences:** Web descriptions now name item titles in the
change log, as captures with date words already did; they are
app data, shown to the owner, and never logged. Older changes keep
their old words. The capture wording should follow ("Added
'meeting notes' to the inbox") once #29 has merged.

## 2026-12-05: Settle UX calls by Todoist; the open #28 choices

**Context:** The owner does not want to review each PR or answer its
"choices to confirm", and said merging does not need them either.
They signed in to Todoist so its behaviour could be checked; what was
seen is in `TODOIST-REFERENCE.md` (behaviour only, no task content).

**Decision:**
- UX questions are settled by doing what Todoist does, unless
  VISION.md or an earlier decision says otherwise, and recorded here.
  PRs list choices as decisions made, not questions. Claude merges
  PRs once review comments are handled and CI passes, with a merge
  commit.
- #29 (date words at the end): reading a trailing day word ("Plan for
  Monday") matches Todoist; keep. Change to match Todoist: "next
  friday" is read, as the coming Friday plus seven days (on a
  Saturday, 13 days on); numbers before the phrase stay in the title, decimals
  too (CodeRabbit's "pay 3.5 friday"); when date words sit at both
  ends, only the end is read and the start stays in the title.
  The backspace that dismisses before deleting stays: it was chosen
  for words at the start in #23, and Todoist's click-to-dismiss has
  no keyboard equivalent on a phone.
- #30 (plain Undo text): confirmed as is; Todoist's toasts are plain
  past-tense words too.
- #31 (rows and quick dates): confirmed as is. Todoist's picker has
  the same choices (Today, Tomorrow, weekend, Next week, a calendar);
  its "No Date" on a repeating item is not copied, since a Nudge rule
  needs a date.
- #32 (Today): time order within a day (timed first) matches
  Todoist; confirmed. Todoist counts both Inbox and Today and keeps
  them live; Nudge adds that with the navigation work of batch 3,
  not in #32. CodeRabbit's focus finding (focus left behind when a
  row moves to another group) is fixed to follow the row, as #31
  already does within a list.
- The item editor in a panel follows Todoist's editor: a dialog over
  the list with its own address, title and notes on the left, one
  line per field on the right, and previous/next arrows to step
  through the list (which also serves inbox processing).

**Alternatives considered:** Keeping the owner as reviewer of each
choice (the cause of the stalls); copying Todoist wholesale (Nudge's
lists, contexts and defer have no Todoist twin).

## 2026-12-05 The Today view

**Context:** M3.5's fourth task (#28, item 1): no view answered "what
do I do now?". Overdue items sat among undated ones, and the weekly
review's dated lists could not be acted on.

**Decision:**
- `/today`, first in the navigation, shows open items in Inbox, Next
  action and Waiting for, not deferred past today, due before today
  (Overdue), today (Today), or on the seven days after (Next seven
  days). Groups with no rows are left out; an empty view says so
  once. A row names its list as a fact unless it is a next action.
- Within a group: by date, then due time (a timed item before an
  untimed one on the same day, earliest first), then priority (high
  first), then title. The selection is `UiQueries.AgendaOf`, a pure
  function of the items and the owner's today, so that its edges
  are tested without a database.
- Rows are the shared `LiveRow` (complete, quick date menu, title
  link) in a `TodayLive` island built on `InPlaceView`, as the next
  actions are. After a write the view is read again, so a completed
  repeating item or a rescheduled one lands in its new group, or
  leaves the view.
- The Today link shows how many items are overdue or due today,
  counted by the layout when a page is loaded. The layout is static,
  so the count does not change with writes made in place until the
  next page load; a live count would need the layout to be
  interactive or a notification between islands. It is a database
  `COUNT` with no includes (`UiQueries.AgendaCountAsync`), in a scope
  of its own so that the layout never shares the page's database
  context; the page loads only items it may show. A test checks
  that both agree with `AgendaOf` on items of every list, date,
  defer date and state.
- The weekly review keeps its own read-only lists, with rules that
  differ on purpose. The review's "next seven days" is today to
  today+6, and its Overdue includes Someday and deferred items: it is
  a look over everything, and a deferred item that is late should be
  seen there. Today's week is the seven days after today, since today
  has its own group; and it leaves out Someday and items deferred past
  today, because deferring an item means not seeing it until its day.
  So an item due yesterday but deferred to tomorrow is Overdue in the
  review and absent from Today and its count until tomorrow.

**Alternatives considered:** Untimed items before timed ones (an
all-day item is "any time today", but a timed one is the more
pressing); a live count (more plumbing than the badge is worth for
now); putting the count on Inbox, as #28 suggested (the count that
says "act now" is Today's).

## 2026-12-05 Date words at the end of a capture as well as the start

**Context:** Quick add read date words only at the start: "every week
call mom" set a repeat, but "call mom every week" and "call mom
tomorrow" were saved whole as titles, silently (#28, item 6).

**Decision:**
- The same date words are read at the end of the line, after a
  title, with a space or tab before them and nothing but spaces and
  tabs after them. At the end only, a weekday may also be written
  "on friday", "next friday" or "on next friday". The words leave
  the title, as at the start.
- "next friday" is read as Todoist reads it: the coming Friday
  (tomorrow at the earliest) and then a week on. Typed in Todoist on
  Saturday 5 December 2026 it gave Friday 18 December, not 11
  December; so on a Saturday it is 13 days on, on a Thursday 8, on
  a Friday 14, always 8 to 14 days on. "next" is read at the end
  only, as "on" is; the words at the start are as #23 left them.
- Only one phrase is read, and words at the end win, as in Todoist:
  "tomorrow Call mom every week" repeats every week, titled
  "tomorrow Call mom". The start is read only when the end finds
  nothing.
- One more pattern, `CapturePhrase.EndWords`, rendered as
  `data-capture-end`, decides both what the page highlights and
  what the server reads, as `Words` does; its group `words` holds
  the date words. It is matched the same way (spaces and tabs
  trimmed, only A to Z lowered, no lookbehind, so that no browser
  without it loses the script). The first match is the longest
  ("pay every 2 weeks on friday" reads all five words).
- A line of date words alone stays a plain title, as before. The
  title's last word must hold a character of a title (as the start
  rule's `TitleStart`).
- Words at the end are not read when the word just before them
  could make them the tail of a longer date phrase: after, before,
  other, and, or, every, next, this, last, until, by, from, to, of,
  week(s), day(s), month(s), year(s), or "on" before a weekday (or
  before "next" and a weekday). The whole line then stays the
  title, as before. So "call mom the day after tomorrow", "call mom
  every other friday", "x every monday and friday", "pay every 3
  weeks friday" and "every friday" alone are plain titles.
- A number before the words stays in the title, decimal or not, as
  Todoist keeps it: "pay 3.5 friday" is "pay 3.5", due Friday
  (CodeRabbit's finding on #29, which first left the whole line a
  title).
- A bare weekday at the end (no "every", no "on") is not read after
  black, cyber, good, giving, super, palm, ash, easter or holy, so
  "Shop Black Friday" and "Good Friday" keep their names.
- Other titles that end in a day word ("Plan for Monday") are read
  as a date, as Todoist reads them, with the title "Plan for". The
  highlight shows it as it is typed, and a backspace keeps it as
  text.
- Dismissing works as at the start: a backspace right after the
  words (spaces between allowed) keeps them as text. A dismissal
  remembers its end: words at the start are kept as they are, words
  at the end after the mark `end:` (`CapturePhrase.EndMark`), in
  the same field and attribute as before. It lasts while the words
  are still there as whole words; at the end, after a space or tab
  and followed by nothing but spaces and tabs. "day" dismissed does
  not cover "call mom today". As only one phrase is ever read, one
  dismissal is enough: with the end dismissed, the start is not read
  either ("monday" dismissed in "Plan for monday", then "tomorrow "
  typed at the start, stays a plain title); with the start
  dismissed, words typed at the end are read, and a backspace after
  them dismisses them in place of the start.
- The backspace that dismisses before it deletes stays, though
  Todoist has none (there a phrase is dismissed by a click): it was
  chosen for words at the start in #23, and a click has no keyboard
  equivalent on a phone.
- Words at the end are read at once: there is no pending state, as
  the title is already there.

**Alternatives considered:** Leaving titles that end in a day word
alone (fewer surprises, but "call mom friday" would then need the
start form, and Todoist users expect it to work); a lookbehind for
the excluded words (simpler pattern, but a browser without
lookbehind would fail to compile it and lose every highlight);
reading words at both ends at once (two dates or repeats would have
to be merged or refused); the start winning over the end (the
first version of #29; Todoist reads the end); "next friday" as the
Friday of the next Monday-to-Sunday week (11 December on 5
December, which is not what Todoist gave); reading "next friday" at
the start too (left as #23 settled the start).

**Consequences:** A backspace typed to correct the last word of a
title that is a date word dismisses first, and deletes on the
second press; the status line says so. The weekend start of "every
weekday" and the white space and case rules hold at the end too, as
the same code reads the words.

## 2026-12-06 The verify skill seeds its scratch app through the API

**Context:** `/verify` (`.claude/skills/verify/`) drives a published
build on a scratch database, which started empty, so its runs showed
little and every journey made its own few items. The design
walkthrough of #28 used about 20 invented items through a scratch
test that was never committed. The owner wants verification that
never touches the live app, on data that looks like real use.

**Decision:**
- `nv_seed` (`seed.sh`), run right after a doctor that passed, writes
  29 invented items, 5 projects (one nested) and 4 contexts: Inbox,
  Next actions (one item under two contexts, one with none), Waiting,
  Someday, two deferred, three done; a fixed weekly, an
  after-completion and a monthly repeating item; five reminders, one
  already missed (the others fire at or after 07:00 the next day, so
  only that one is missed whatever the hour). `seed-data.md` lists
  them.
- Every write goes through the REST API with the token the launch
  makes, never into SQLite, so each item passes the API's checks, has
  its change log entry and source, and stays valid as the schema
  changes. The web UI's own writes (`WebWrites`) share the same
  runner, so nothing is stored differently.
- Dates count from the owner's today in the app's zone, so the Today
  view's Overdue, Today and Next seven days groups have rows on any
  day. The skill's zone stays `Etc/UTC`. The seed proves the app
  agrees on the day: the after-completion item, done once, must come
  back three days after the seed's today.
- Deterministic and idempotent: on a fresh database the same 42
  changes in the same order, then read-only checks of the counts.
  Each write carries an `Idempotency-Key` of the day and a label, so
  a second `nv_seed` in the same run finishes one cut short from the
  app's own records, writing nothing twice; a database seeded on
  another day is left alone; one holding anything before the first
  write is refused. Every launch starts a fresh database, so there is
  nothing to resume across runs.
- It runs only inside a launched run: after a passing doctor, to this
  run's `127.0.0.1` port, behind the same connection string guard.
  The decoy database check still holds with the seed (an inherited
  `ConnectionStrings:Nudge` file stayed byte-identical).
- The seed is bash on the skill's own helpers (`nv_api`, `nv_sql`),
  not a C# tool: no new project to build, and its requests are kept
  as evidence like any journey's.
- `nv_ui_smoke` takes a `dotnet test` filter, so a change to the
  Today view or the item page can run just those browser tests. The
  browser tests keep their own small data set on the test host: the
  launched app's pages stay locked, with no bypass.

**Alternatives considered:** Inserting rows with SQL (fast, but it
would skip the API's checks and the change log, and break with each
migration); seeding inside the test host in C# (the launched app
would stay empty, and the data would be defined twice); fixed dates
(the Today view would be empty or all overdue, depending on the day);
the machine's local day for "today" (it differs from the app's
`Etc/UTC` day for some hours of every day).

**Consequences:** Journeys run on a populated app and must not count
rows the seed also has without saying so; they act on seeded items
through `NV_SEED_*` ids or make their own "Invented" items. A run
that crosses midnight in the app's zone may see the seed one day
off. The seeded data is not yet visible in the signed-in pages: that
needs a sign-in path for a local instance, which is left for later.

## 2026-12-06 Looking around the seeded data: a test-host program

**Context:** The verify skill's seed (`nv_seed`, 29 invented items)
fills the launched app, whose web pages are locked without a Google
client, and the skill forbids a bypass. The browser tests sign in
through a fake Google on the test host (`BrowserHost`), but with a
data set of three items. The owner, and agents doing UX walkthroughs,
need the signed-in pages on the seeded data without touching the
live app.

**Decision:**
- `dotnet run --project tests/Nudge.Web.UiTests` starts the
  look-around host (`LookAround.cs`, the browser-test project's
  `Main`; `dotnet test` loads the project as a library, so the tests
  are unaffected). It starts `BrowserHost` on an empty database in
  the temporary folder, makes an API token there, runs the verify
  skill's seed against it through the API (`look.sh` calls
  `nv_look_seed`, which runs the same `_nv_seed_data` and checks as
  `nv_seed`), prints the address and stays up until Ctrl+C or a stop
  file. One definition of the data: bash, in `seed.sh`.
- `nv_seed` is unchanged in what it accepts. Its body after the
  guards moved to `_nv_seed_run`; `nv_look_seed` has guards of its
  own: a `127.0.0.1` address, and before any write the given file is
  a Nudge database holding a token of the given name, and the server
  accepts the host's random token while refusing a request without
  one.
- Plain HTTP on 127.0.0.1, with a stand-in for Fly's proxy in front:
  it sets `X-Forwarded-Proto: https`, which the app already reads
  from any sender, and rewrites the app's absolute redirects back to
  `http`, as a TLS-ending proxy does. The fake Google's form posts to
  the `http` form of the redirect address. Chromium browsers keep
  Secure and `__Host-` cookies on `http://127.0.0.1`, which they
  treat as a secure context; Safari does not. The browser tests keep
  HTTPS with a certificate made for the run.
- The host's zone is the machine's (its IANA name), and the seed
  counts from the same zone, so the look-around today is the owner's.
- On Windows the program runs the seed in Git Bash, found under
  Program Files, the user's Programs folder or beside `git.exe` on
  the path, never the `bash.exe` that starts WSL; `NUDGE_BASH`
  overrides.

**Alternatives considered:** The launched app with the owner's own
Google client and a localhost redirect registered: real sign-in, but
it needs the owner's secret on disk and a change in Google's console,
cannot be tested here and cannot be used by agents. An environment
variable that turns a browser test into a long-running host: `dotnet
test` shows a test's output only when it ends, so the address could
not be printed. A separate console project: it would have to copy or
link `BrowserHost` and its helpers and add Playwright. HTTPS with the
run's certificate, as the tests use: the desktop app's built-in
browser refuses it, and only a person can click past the warning,
which rules out agent walkthroughs; trusting the ASP.NET development
certificate needs a change on each machine. Seeding in C#: the data
would be defined twice.

**Consequences:** Agents can open the signed-in pages on the seeded
data in the built-in browser with no clicks. It is the test host:
nothing seen there is evidence about the launched app or the real
sign-in, and SKILL.md says so. A change to the seed shows in both
places. The look-around host trusts its own stand-in proxy only; the
app's code is unchanged.

## 2026-12-06 The item editor in a dialog over the lists

**Context:** M3.5's last open task but one (#28, item 5): editing an
item meant leaving the list for a long page of nine cards, and coming
back lost the list's place. DECISIONS.md 2026-12-05 set the shape:
follow Todoist's task editor, a dialog over the list with its own
address, title and notes on the left, one line per field on the
right, and arrows to step through the list.

**Decision:**
- Inbox, Next actions and Today (the lists that update in place)
  each hold an `ItemDialog`. A plain left click on a row's title
  opens the item in a modal `<dialog>` over the list, as Todoist
  does. The title stays a link to `/items/<id>`: a click with a
  modifier key or another button, or before the page is live, opens
  the page as before. Project, Waiting, Someday and Review rows are
  posted-form pages and still link to the page.
- The address is the list's with `#item-<id>`, pushed onto the
  history: Back closes the dialog, Forward opens it again, and a
  reload opens it over the list. Stepping replaces the address, so
  Back after stepping still closes. `ItemDialog.razor.js` is loaded
  before `blazor.web.js` so that its `popstate` handler runs first
  and stops Blazor's: Blazor's enhanced navigation would fetch the
  list's page again on a Back from a hash address to the bare one.
  It only takes a Back or Forward that leaves the dialog's entry or
  arrives at one (marked in `history.state`), on the list's own
  address, while the dialog is on the page; every other Back and
  Forward is Blazor's as before. The list's address is taken again
  when the dialog opens, so a list at `?change=` keeps it.
- When the connection drops (Blazor's reconnect banner shows) or a
  call to the server fails, the dialog closes in the browser, so the
  banner and its Reload are not under it.
- The dialog takes the focus as it opens; on close the focus goes to
  the row of the item shown last, or back where it was. A fold in the
  dialog opens, and stays open, when a refusal shows in it.
- Escape, the close button and Back close it; the list is where it
  was. The focused field is blurred first, so its change is sent
  before the close, and the dialog waits for the editor's queued
  saves (`ItemLive.SettleAsync`) before it closes or steps.
- Arrows (previous and next) step through the list in the order
  shown, each item once (an item under two contexts in Next actions
  is stepped to at its first row). The header shows the list's name
  and "3 of 12". An item that leaves the list while open (processed
  off the inbox, moved to a later date, completed) stays in the
  dialog, and Next goes to the item that took its place, so the
  inbox can be processed item by item.
- Each write in the dialog shows in the dialog's own Undo bar and in
  the list's, and the list is read again under the dialog
  (`InPlaceView.ShowChangeAsync`), so the list is current when the
  dialog closes and the last change can still be undone there.
- Completing in the dialog keeps it open on the item, as the item's
  page does (a repeating item shows its next occurrence). Deleting is
  in place in the dialog and closes it; the list's Undo bar takes it
  back. The item's page keeps its posted Delete form.
- One editor, `ItemLive`, for the page and the dialog (`Embedded`).
  Both now lay it out in two columns on a wide screen (one below
  50rem): Complete, title and notes; then one line per field: List,
  Project, Due (date, time below, a cross to clear), Priority,
  Contexts as chips with a cross, then Defer, Repeat and Reminders
  folded into a line that says what is set ("Every month, on a fixed
  schedule", "1 reminder"), then "Do not reschedule on its own". The
  folds are open on the page and closed in the dialog. Section
  names, field names and labels are unchanged; the due hint is left
  out of the dialog. On a phone the dialog fills the screen.

**Alternatives considered:** The address `/items/<id>` (Todoist's
own form): a reload or Forward would then show the item's page with
no list under it, and Blazor would fetch pages on Back and Forward.
Replacing the address without a history entry: Back would leave the
list, not close the dialog, which is wrong on a phone. Opening on
`@onclick` with `preventDefault` in Blazor: a modifier click could no
longer open a tab. A separate dialog-only editor: a second copy of
the save queue and its tests. Closing the dialog on complete:
Todoist keeps the task open, and a repeating item's next occurrence
is worth seeing.

**Consequences:** Fuller Organize (#28, item 4) is mostly covered:
from the inbox, a title opens the full editor (context, due date,
everything), and Next walks the inbox. Whether that task is still
needed is the next call. Two Undo bars can be on screen while the
dialog is open (the list's is under the backdrop). Pages other than
the three lists still link to the item's page.

## 2026-12-07 Fuller Organize dropped; batch 3 of #28 planned

**Context:** #28 item 4 said the inbox's Organize stopped halfway:
List, Project and Defer only, so context and due date meant a trip
to the item page after the item had left the inbox. Its own
suggestion was "let Organize set context and due date too, or open
the item editor in place". Since then, inbox rows have the quick
date menu (#31) and a title opens the full editor in a dialog over
the inbox (#36), where Next steps to the item that took the
processed one's place. Batch 3 of #28 (items 8, 9 and 10) was not
yet split into tasks.

**Decision:**
- Fuller Organize is dropped, not built: the due date is on the
  row, and context and every other field are in the dialog, without
  leaving the inbox. Todoist has no Organize; its inbox is processed
  through the same two things (row actions and the task editor).
  The task is ticked in MILESTONES.md as dropped.
- Batch 3 becomes six M3.5 tasks, one pull request each, in this
  order: live navigation counts; a lighter navigation (menu and
  phone bottom bar); project pages in place; project rename, move
  and delete from its page; search; keyboard shortcuts. Counts come
  first, as #32 left them for this batch; shortcuts come last, as
  `/` needs search.
- Counts follow Todoist (`TODOIST-REFERENCE.md`): Inbox and Today,
  where Today counts overdue plus today, kept live as items change.
  Missed gets a count too and is highlighted when not zero (#28).
- Projects get rename, move under another project and delete, which
  the core and API already have. Archive is not added: the core has
  no such state, and adding one is its own decision.
- Not observed in Todoist and taken from general knowledge, to be
  checked against the web app when it is next open: search matches
  task names and descriptions; shortcuts `q` (quick add), `/`
  (search), Up and Down to move between rows, `e` (complete), `t`
  (date) and Enter (open); a phone shows a bottom bar. Each task's
  PR checks its part before building it, and records what it finds
  in `TODOIST-REFERENCE.md`.
- The landing page stays the Inbox until the navigation task, which
  decides it (Todoist opens on Today).

**Alternatives considered:** Building Fuller Organize as planned
(a second way to set fields that the dialog already sets, with
its own tests); one task per #28 item (items 8 and 9 each hold
two separable changes, and one PR per item would be large).

## 2026-12-07 Live counts in the navigation

**Context:** First task of #28's batch 3 (item 8). The Today link
had a count (#32), read as the page loaded: a page that updates in
place never redraws the static layout, so the count went stale
after a completion there. Todoist counts Inbox and Today and keeps
both live; #28 asked for a count on Missed too, highlighted when
not zero.

**Decision:**
- The navigation is a component of its own, `ViewsNav`, with counts
  beside Today (overdue plus today, as before), Inbox (the inbox
  page's rows) and Missed (the Missed page's reminders). A count of
  zero is not shown. Missed is in the danger colour, its count too,
  while it is not zero.
- On a page with a part that updates in place (Inbox, Next actions,
  Today, an item's page; marked `[UpdatesInPlace]`), the layout
  renders the navigation as Interactive Server, so it joins the
  circuit the page opens anyway. Every other page renders it static,
  counted as it loads: no page opens a circuit for the counts alone.
  The counts read for the first response are carried into the
  circuit (`[PersistentState]`), so they do not blink out.
- `WebWrites` raises a circuit-scoped `WriteSignal` after each write
  it carries out; the live navigation reads its counts again then.
  This covers every in-place write (lists, the item dialog, the item
  page, Undo) without the lists knowing about the navigation.
- Blazor keeps the live navigation from one such page to the next
  (enhanced navigation), so it takes the next page's counts as sent
  (`[PersistentState(AllowUpdates = true)]`). That is what brings in
  a write made by a posted form, such as the header's quick-add on
  Today, which raises no signal in the circuit: the navigation event
  comes as the form is sent, before the write, so counting again on
  it read the old numbers. A read still running when newer counts
  arrive this way is not shown.
- The not-found page at a missing item's address keeps the
  navigation static, as it opens no circuit.
- While live, it also reads them once a minute: a reminder that
  comes due, the day turning at midnight, and a change made in
  another tab or through the API then show within a minute. Reads
  run off the circuit's thread, in a scope of their own, and a
  failed read is logged and leaves the counts as they were.

**Alternatives considered:** Rendering the navigation interactive on
every page (a circuit, and its reconnect banner on a deploy, for
pages that are otherwise plain); having each list push its counts
to the navigation (every list, and the dialog, would need to know
what the counts are); a server-wide change feed so every open page
updates at once (more moving parts than a single user needs; the
minute's read covers it).

**Consequences:** Not tested: the minute's read (no test waits a
minute, and the interval has no test hook), and how it feels on a
phone. Lighter navigation (the next task) builds on `ViewsNav`.

## 2026-12-06 Lighter navigation

**Context:** Second task of #28's batch 3 (item 8): eight equal view
links, Changes beside Inbox, a bordered Sign out on every page, and
on a phone a link row that scrolled sideways, hiding Review, Missed
and Changes. #28 asked for Changes and Sign out in a small menu and
a bottom bar on a phone; the landing page was left to this task
("Fuller Organize dropped; batch 3 of #28 planned"). Looked
at in Todoist's web app (`TODOIST-REFERENCE.md`, Navigation).

**Decision:**
- Changes and Sign out move into a menu at the right of the header,
  a "Menu" button, as Todoist keeps its activity log and Log out in
  its account menu. Sign out is still a posted form.
- On a phone (40rem and narrower) the views are a bar fixed along
  the foot of the screen: Today, Inbox, Next, Projects, and More,
  which opens Waiting, Someday, Review and Missed in a panel above
  the bar. Todoist's web app has no bottom bar at phone width (it
  slides its sidebar over the page); its phone app has one, and
  #28 asked for one, so Nudge follows the phone app. The header is
  one row: brand, quick add, Menu.
- More is marked while one of its views shows, and stands out in
  the danger colour with Missed's count while a reminder is missed,
  so a missed reminder is not hidden behind it.
- Wider than a phone, More is hidden and its four views stand in the
  row as before (rendered once, `display: contents`).
- The site root shows Today, not the inbox, as Todoist opens on
  Today; Inbox is at `/inbox` only. Signing in still returns to `/`.
- A small script, `menus.js`, opens and closes both menus: one open
  at a time; Escape (focus back on its button), a click outside, or
  a link in it closes it. It listens on the document, so it serves
  the static header and the live navigation alike.
- On a phone the Undo bar, the build stamp and the end of the page
  are held above the bottom bar; the item dialog, full screen,
  covers it.

**Alternatives considered:** A sidebar behind a toggle, as Todoist's
web app does at phone width (two taps to any view, against #28's
ask); a `<details>` menu (works without script, but More's views
would have to be in the page twice, once for each layout); keeping
the inbox at the root (a GTD habit, but the standing rule is
Todoist's behaviour).

**Consequences:** Not tested on a real phone (only Chromium at
375x812), nor on the deployed app. Shortcuts for the menu are left
to the keyboard shortcuts task.

## 2026-12-06 Project pages in place

**Context:** Third task of #28's batch 3 (item 9): a project's page
posted a form for every action, had no way to add an item to the
project, and every row repeated the project's own name. Looked at in
Todoist's web app (`TODOIST-REFERENCE.md`, Project page).

**Decision:**
- The page's items are a live list (`ProjectLive`), as the inbox,
  next actions and Today are: complete, the quick date menu, Undo,
  and the item dialog, by list (Inbox, Next action, Waiting for,
  Someday) as before. The page is marked `[UpdatesInPlace]`, so the
  navigation's counts are live there too. The parent link and the
  list of projects in it stay static.
- Rows do not name the project (`ShowProject` on `LiveRow` and
  `ItemFacts`), as in Todoist's project view.
- A capture box at the end of the list ("New item", "Add to
  project"), as Todoist's "Add task" at the end of a project. It
  reads date words as the inbox's does, is not focused on arrival,
  and files the item into the project **as a next action**: added
  on the project's page, it is already sorted, as Todoist files it
  in the project rather than its inbox. Changing its list is one
  step in the dialog.
- The header's quick-add (to the inbox) is hidden there, as on the
  inbox, so the page has one capture.
- The live list is keyed by the project: an enhanced navigation to
  another project's page (a project in it) starts a new list rather
  than keeping the last project's.
- Tests that posted a project page's forms now post the waiting
  list's rows, as when the inbox went live (2026-11-29): the web
  form copy of the first named M1 regression test keeps its
  assertions word for word, with its setup moved to the waiting
  list; a browser test repeats it on the project's page.

**Alternatives considered:** The capture at the top, as on the
inbox (Todoist puts it at the end of the list); filing captures into
the inbox with the project set (the item would then show in the
inbox, waiting to be sorted, though it already is); one capture per
list group (more than #28 asked for).

**Consequences:** Not tried on a real phone or the deployed app.
Rename, move and delete stay for the next task.

---

## 2026-12-07 Rename, move and delete a project from its page

**Context:** Fourth task of #28's batch 3 (item 9). The core and API
could rename a project, move it under another and delete it with
everything under it, but the web UI had no way to do any of them.
Looked at in Todoist's web app (`TODOIST-REFERENCE.md`, Project
options).

**Decision:**
- A "Project options" button (…) beside the project's name opens a
  menu (`menus.js`) with Edit and Delete, as Todoist's project menu
  has. Archive is not added (see "Fuller Organize dropped").
- Edit opens a modal dialog, "Edit", with Name and Parent project, a
  select of "No parent" and every project indented as on the
  Projects page, without the project itself and those under it,
  which the core refuses. Save sends only what was changed (the
  API's `PATCH`), through `WebWrites.EditProjectAsync`; with nothing
  changed it just closes. Description, Access and Layout are left
  out, as Nudge has none of them; no length limit or counter on the
  name, as the core has none.
- Delete asks "Delete project?", naming the project and listing the
  projects under it that go too, as Todoist does. Unlike Todoist's,
  it says the deletion can be undone: it is one change, which one
  Undo brings back (see "Deleting marks a row"). Items are not
  counted. Afterwards the page goes to the parent's page, or to
  Projects for a project at the top, with `?change=`, so that the
  layout's notice offers the Undo.
- The page's head (the name, the parent link and the projects in it)
  moves into the live list (`ProjectHead` in `ProjectLive`), which
  reads the project tree with its items, so that a rename, a move
  or an Undo of either shows at once; the tab's title follows the
  name, as on the item page. Until the list has read the tree, the
  head shows what the page was sent with. The list reads again when
  an enhanced navigation brings the same project's page again, as
  after the notice's Undo, a posted form.
- The changes say what was done: "Renamed the project 'A' to 'B'",
  "Moved the project 'B' into 'C'" (or "to the top level"), both in
  one sentence when both changed, and "Deleted the project 'B'".

**Alternatives considered:** Keeping the head static and loading the
page again after each edit (the Undo bar would not take the edit
back in place); a separate rename field and move select on the page
(Todoist puts both in one dialog); staying on the deleted project's
page with the Undo bar (a page for something that is gone).

**Consequences:** Not tried on a real phone or the deployed app. The
dialogs need `showModal` (a small script, `ProjectHead.razor.js`).

---

## 2026-12-07 Search items by title and notes

**Context:** Fifth task of #28's batch 3 (item 10): Nudge had no way
to find an item but to open each list. Looked at in Todoist's web
app (`TODOIST-REFERENCE.md`, Search).

**Decision:**
- "Search" is the first link of the navigation, above Today, as in
  Todoist's sidebar. On a phone it stands in the bottom bar (Search,
  Today, Inbox, Next, Projects, More), as in Todoist's phone app.
- It opens a page, `/search`, not a box over the page: Nudge's
  header is static, and a box over every page would open a circuit
  on every page. The search box is focused on arrival. The page is
  `[UpdatesInPlace]`, so the navigation's counts are live there.
- Results come as you type, with no Enter (a short pause after the
  last key), and the query is kept in the address (`?q=`), so
  reloading or going back shows the same results. The box is a
  plain GET form too, so a page without its circuit still searches.
- An item matches when every word typed appears in its title or
  its notes, as part of a word, ignoring case (any letters, not only
  ASCII). Todoist matches by part of a word; whether it needs the
  words together was not seen, and words in any order finds more.
- Only open items are searched: done and deleted items are left
  out, as Todoist leaves out completed tasks. Searching done items
  waits for a use (Todoist keeps it behind a separate line).
- Projects whose names match come first, as links, in a "Projects"
  group above "Items", as Todoist groups them.
- Items are live rows, as on a project's page: complete, the quick
  date menu, Undo and the item dialog, every write through
  `WebWrites`. The row names its project. A completed item leaves
  the results, with the Undo bar to bring it back.
- The matched words are bold in the title, as in Todoist.
- Order: items whose title matches before those matched by notes
  alone, then by due date (undated last), then by title. Todoist's
  order was not seen.
- At most 50 items are shown, with a line saying so ("Showing the
  first 50 items. Type more to narrow them down.").
- With nothing typed the page shows only the box (Nudge keeps no
  "recently viewed"). With no match it says "No items match"
  and the query, where Todoist shows nothing: a blank list reads
  as broken.
- The `/` shortcut is left to the keyboard shortcuts task.

**Alternatives considered:** A box over the page as Todoist has (a
circuit on every page, or a script that talks to an API of its
own); search on Enter only (Todoist searches as you type); matching
the typed text as one phrase (misses words in another order).

**Consequences:** Matching is done in memory over the open items,
fine for one person's few thousand items. Not tried on a real phone
or the deployed app. As built: the pause is 250 ms; rows name their
list as well as their project, as on Today, since results come from
every list; "No items match" shows whenever no item matches, under
any matching projects; the address is replaced by a small script
(`SearchLive.razor.js`), not Blazor's navigation, which would load
the page again for each query. Text typed into the box before the
circuit is up is carried into the live box; that is not tested.

## 2026-12-07 Keyboard shortcuts

**Context:** Sixth and last task of #28's batch 3 (item 10):
capture, search, and moving between, completing, dating and opening
rows from the keyboard. Todoist's shortcuts could not be checked:
this session had no browser on the owner's machine, and Todoist's
help site is not reachable from the cloud session. The keys below
are the ones planned on 2026-12-07 from general knowledge of
Todoist ("Fuller Organize dropped"), still to be checked against
its web app.

**Decision:**
- One script, `wwwroot/shortcuts.js`, listening on the document, so
  that it works on static pages and on pages that update in place.
  The keys: `q` capture, `/` and `Ctrl K` search, Down or `j` and
  Up or `k` to move between rows, `e` complete, `t` the due date,
  Enter open, `?` the list of shortcuts.
- The row selected is the row holding the focus, on its title link.
  So Enter is the link's own: the item dialog where the list has
  one, else the item's page. Tab, a click and the dialog's return
  all select a row the same way. The selected row is tinted while
  its link shows keyboard focus.
- With nothing selected, Down or `j` takes the first row and Up or
  `k` the last; the ends of the list stop the selection, it does
  not wrap. The arrows move rows only from a row or from nowhere
  (the page's body), so they still scroll and work other controls;
  `j` and `k` work from anywhere but a field.
- `e` clicks the row's complete button. If the item is drawn again
  (a repeating item, maybe in another group of Today), it stays
  selected; if it leaves the list, the row now in its place (or the
  last row) is selected; unless the focus was put somewhere else
  meanwhile. The script watches the page for as long as the write
  takes, not for a fixed time, and stops on another page. During the second
  after a write, when the list's buttons are held (`InPlaceView`),
  `e` does nothing, as a click would do nothing.
- `t` opens the row's quick date menu with its first choice
  (Today) focused; the menu's own keys (Tab, Enter,
  Escape) then apply. Rows without a date menu (static lists) are
  left alone.
- `q` focuses the capture box in the page (the inbox's or a
  project's, which file where the page does), else the header's
  quick-add. Todoist's `q` opens a quick-add dialog; Nudge's box is
  already on the page.
- `/` follows the navigation's Search link (an enhanced
  navigation), where the box is focused on arrival; on the search
  page it focuses and selects the query. `Ctrl K` does the same, as
  Todoist shows `Ctrl K` beside its search.
- No shortcut acts while typing in a field (input, textarea,
  select, editable text), during an IME composition, with Alt,
  Meta or Ctrl held (but `Ctrl K`), while a dialog is open (the
  item dialog, a project dialog, the list of shortcuts), while the
  header's menu is open, or while a date menu is open.
- `?` opens a small dialog listing the shortcuts, also reachable as
  "Keyboard shortcuts" in the header's menu, so they can be found
  without knowing `?`. It is plain HTML in the layout, opened by
  the script, so it works on every signed-in page. Opened from the
  menu, closing it puts the focus on the Menu button, as the item
  that opened it is hidden with the menu. Its line for `t` says it
  works where the row has a date button.
- Not added: Todoist's `G` then letter navigation, priority keys and
  the like; they wait for a use.

**Alternatives considered:** A selection of its own, apart from the
focus (a second cursor that Tab and the dialog's return would have
to keep in step); keys handled by each list's component (a circuit
round trip per key, and nothing on static pages); wrapping at the
ends of the list.

**Consequences:** Not tried on the deployed app. Static lists
(Waiting for, Someday, Missed) move, open and complete with the
keys too (a completion there posts the page, as its button does),
but only the in-place lists are covered by browser tests. Todoist's
actual keys are still to be checked; where they differ, the keys
change in a later PR. `NavMenuTests` tabs through the header's menu,
which now has one more button, and was changed to match.
CodeRabbit's four findings on #43 (a repeating item moving group
selected the wrong row; a write slower than three seconds lost the
selection; the help's `t` line; the focus lost after closing the
help from the menu) are fixed, each with a browser test.

## 2026-12-07 Keyboard shortcuts checked against Todoist

**Context:** #43 chose its keys from general knowledge of Todoist.
Todoist's own list (`?` in its web app) and its behaviour were
observed afterwards (`TODOIST-REFERENCE.md`, Keyboard shortcuts).
`q`, `Ctrl K`, Up or `k`, Down or `j`, `e`, `t`, Enter and `?` all
match. Three differences were found.

**Decision:**
- Moving between rows wraps at the ends, as in Todoist: Down or `j`
  on the last row takes the first, Up or `k` on the first takes the
  last. Todoist passes through its "Add task" button below the
  list; Nudge has no such row, so it goes straight round.
- `t` keeps focusing the date menu's first choice. Todoist's `t`
  focuses its "Type a date" box; Nudge's quick date menu has no
  typed-date box (its date field is a native date input), so the
  first choice stays the nearest match.
- `/` stays as a second key for search. Todoist has no global `/`,
  but nothing else in Nudge uses it, and it is the common web key
  for search.
- Todoist's other keys (undo, `G` then a letter, priority, select
  and so on) are still not added; they wait for a use.

**Alternatives considered:** Keeping the stop at the ends (the
choice in #43, made before Todoist was observed).

**Consequences:** The arrows test in `ShortcutsTests` now checks
the wrap both ways, with `j`/`k` and the arrows.

## 2026-12-07 Todoist import: live account for state, export for history

**Context:** Todoist sent the owner a full export (a zip of JSON
files, made on 16 Nov 2026) because it is about to delete their old
history. It holds every task back to 2018 (most of them completed),
an activity log back to 2015 with each completion of a repeating
task, projects, labels, filters, reminders and comments. The API
cannot return that old history, but the export's open tasks are
weeks out of date: the live account has newer changes.

**Decision:**
- The M4 importer reads current state (projects, open items,
  recurrence, reminders, labels, priorities) from the live account
  through the Todoist API. It is the repeatable part.
- The export is read once, for history only: completed items and
  the activity log's `completed` events become `Completion` rows
  (PR #25). Each is matched to the imported item by Todoist id;
  completed items that no longer exist are imported as finished
  items so their completions have something to belong to. Nothing
  in the export creates or changes an open item.
- The export never enters the repository. Tests use invented files
  with the same layout (`items_0000.json`, `activities_*.json` and
  so on).

**Alternatives considered:** Importing everything from the export
(stale open items, and a second import would be needed anyway);
the API alone (the old history would be lost when Todoist deletes
it).

**Consequences:** The importer needs a Todoist id on imported items
(or a mapping table) so the two sources line up and a rerun does
not duplicate. The export's open items can be compared with the
live ones as a check. The owner must keep the zip until the
history import has run.

## 2026-12-07 Todoist importer design

**Context:** M4's plan (entry above) splits the import into current
state from the live account and history from the export. An
inspection of the export's structure and of the Todoist API v1
shaped the details. The owner does not answer per-PR design
questions, so these are settled here and listed in STATUS.md to
confirm.

**Decision:**
- Two server-side commands beside `token`, run over
  `fly ssh console`: `import todoist [--apply]` (live account,
  through `POST /api/v1/sync` with a personal token from
  `TODOIST_API_TOKEN` or a no-echo prompt, never a Fly secret) and
  `import todoist-history <zip> [--apply]` (the zip uploaded to
  `/tmp` and deleted afterwards). Dry run is the default. One run is
  one `Change` with source `import:todoist`, so it can be undone.
- Todoist ids live in a `TodoistLink` table (kind, Todoist id,
  Nudge id, the values the import last wrote), not in columns, so
  undoing an import removes its links too and a rerun recreates.
- A rerun applies Todoist's value to a field only if Nudge still
  holds what the import last wrote; otherwise Nudge's edit wins and
  is reported. An item gone from Todoist is completed or deleted
  only if unchanged in Nudge; otherwise reported.
- Mapping: sections become sub-projects; subtasks are flattened into
  their project with a "Subtask of" line in Notes; labels become
  contexts (matched by name, case ignored); Todoist priority 4, 3,
  2, 1 (p1 to p4) become High, Medium, Low, None; the Todoist inbox
  becomes the Inbox; everything else goes on Next actions unless a
  flag names projects or labels for Waiting for or Someday;
  descriptions and comments go into Notes; deadlines go into Notes
  and durations are dropped, both reported.
- Recurrence strings are translated by a new `TodoistRecurrence`;
  `every!` and `after` mean after-completion. An item whose string
  cannot be translated is imported with its due date, no rule, and
  the string in Notes and in the report.
- History: the export's `item/completed` activity events are the
  source; events undone by an `uncompleted` event are dropped,
  repeats of one item within 60 seconds are collapsed, and an item's
  `date_completed` is used only when no event lies within a day of
  it. Old events often lack the occurrence date, which stays null.
  Completions of items no longer in Todoist create finished items
  named from the event. A new `Item.RecordPastCompletion` adds the
  row without changing the item.
- The report (titles included) goes to standard output only, for
  the owner to save outside the repository; logs get counts only.
- Completions made in Todoist after the export (16 Nov 2026) are
  pulled from the live account in a later PR, so there is no gap.

**Alternatives considered:** A local tool calling the REST API
(hundreds of changes, and no endpoint can record past completions
or hold a Todoist id); an import endpoint (the 1 MiB body limit);
Todoist ids as columns on each table (an undone import would leave
deleted rows holding the ids).

**Consequences:** Four PRs: the recurrence translator; the state
import; past completions from the export; completions since the
export. Running the imports against the deployed app is the
owner's step (token, upload).

## 2026-12-07 State import details (#46)

**Context:** Building the state import settled points the design
left open, and an independent review found that Todoist's
single-task endpoint only answers for open tasks.

**Decision:**
- What became of a task gone from Todoist is asked before the
  import's transaction opens: its completions in the past 366 days
  (windows of at most 90 days, the most the API allows per request),
  then a lookup of each task not found there. Neither open nor
  completed in that time counts as deleted. If some of the
  completions cannot be read, a gone task already found completed
  keeps that fate (Todoist said so); every other gone task is
  "unknown" and left as it is.
- A repeating item's occurrence is placed on the rule's own day on
  or before Todoist's due date: an occurrence postponed in Todoist
  (every Monday, due Wednesday) keeps its place in the series, and
  completing it in Nudge goes on to the next Monday, as in Todoist.
  The same happens when a re-run brings in a due date Todoist moved
  on.
- A rule with no occurrence left on the due date (an `until` date
  already past) is not imported; the item keeps its due date and the
  Todoist wording in its notes, as for a string Nudge cannot read.
- A Nudge project with the same name and parent as a Todoist project
  (case ignored) is taken over rather than doubled, and keeps its
  Nudge name; so is a context with a label's name. Labels in
  Todoist's label list are linked by their id, so a label renamed
  there renames its context (unless another context has the new
  name; a change of case alone is ignored); a label seen only on
  tasks (shared by someone else) is linked by its name, unless it is
  a label linked before that has left Todoist's list but is still on
  tasks, which keeps its link. Labels linked before are handled
  first, so a rename happens before a new label of the old name
  looks for a context.
- `--waiting-for` and `--someday` must be given the same way on every
  run: an item no longer named moves back to Next actions unless it
  was moved by hand. A label they name moves a task in Todoist's
  inbox too.
- A field that could not be written (a project move that would make
  a loop, a due date Todoist dropped from an item still repeating
  here) is not recorded as imported, so the difference is reported
  again on the next run.

**Alternatives considered:** Treating a 404 for a single task as
deleted (it would delete tasks that were completed); asking for the
fates inside the transaction (it would hold SQLite's write lock while
Todoist answers).

**Consequences:** A task completed more than 366 days before a
re-run is taken as deleted. After a context is deleted in Nudge, the
next run writes one change that touches only the import's own links.

## 2026-12-07 State import: answers to CodeRabbit's review (#46)

**Context:** CodeRabbit's review of PR #50 raised 14 points; 13 were
fixed (above, and below). This records the ones that set behaviour.

**Decision:**
- A due date cleared in Nudge wins over a repeat rule Todoist added:
  a repeating item must have a due date, so the rule is not added,
  and it is reported on every run until one side changes. The same
  for a reminder relative to the due date, on an item with no due
  date here.
- A defer date is recorded when an item is made, but never brought
  in from Todoist (it has no such field). If it differs later, the
  item counts as changed here, and a task gone from Todoist does not
  complete or delete it.
- A gone task's fate is used only if its link still points to the
  item it pointed to when Todoist was asked.
- Not changed: when Todoist moves the due date of an interval rule
  ("every 2 days"), the series now runs from the new date. CodeRabbit
  asked to keep the old phase, but Todoist's help on recurring dates
  says the next recurrence is calculated from the rescheduled date.
  Rules naming a day ("every Monday") still keep their place.

**Alternatives considered:** Taking the old series phase for moved
interval rules (Nudge would then disagree with Todoist on the next
date).

**Consequences:** Imports made before this change were never run on
real data, so labels need no move from name links to id links.

## 2026-12-07 History import details (#47)

**Context:** Building `import todoist-history` against the shape of
the owner's export (structure only, no content read) settled points
the design left open.

**Decision:**
- It refuses to run until `import todoist --apply` has linked at
  least one task: without those links the completions of open tasks
  would land on finished copies.
- A task no longer linked (gone from Todoist, or open in the export
  but not in Nudge, which the report marks) becomes one finished,
  non-repeating item on Next actions, in the task's linked project
  if any, with its description as Notes; labels and priority are
  not brought in. Its last completion finishes it, so that one has
  no occurrence date; the others keep theirs. Its link has a kind of
  its own (`history`), so the state import never asks Todoist about
  it.
- About 1,400 old events (2015 to 2019) carry one all-digit number
  in place of the task id for some 55 tasks. Any all-digit id is
  taken as lost: those events are grouped by title (case ignored)
  and never matched to a link.
- A completion within a minute of one the item already has, and not
  of a different occurrence, is the same one. This makes a rerun add
  nothing, and keeps a task the state import completed (at
  Todoist's time) from being recorded twice. The same rule collapses
  repeats in the log, so two occurrences done seconds apart both
  count.
- An `uncompleted` event takes back the latest completion before it
  that still stands.
- The due date comes from `completed_due_date_local` on recent
  events. An older event's `due_date` (an instant at the end of the
  day) may be the next occurrence's for a task that repeated, and
  old events do not say whether it did, so it is used only for a
  task the export's tasks show with a due date that does not
  repeat. A due date given as an instant in UTC falls on the owner's
  day. The occurrence date is the due date when the event says the
  task repeated.
- Event ids are numbers of up to 37 digits, so they are kept as text
  and only order events of the same instant.
- The zip is not deleted by the command; the owner deletes it.

**Alternatives considered:** A link per imported completion (about
8,000 rows, for what the time rule already gives); matching lost ids
to tasks by title in the items file (titles repeat across tasks);
running without the state import (open tasks would be doubled).

**Consequences:** A dry run on the real export (on a scratch
database, with no tasks linked) read 7,919 completion events: 48
taken back, 73 repeats, plus 50 from completed tasks with no event,
7,848 in all, on 1,432 finished items. Once the state import has
run, the open tasks' completions go on their items instead. Two
different tasks of the same title under a lost id share one item.
Known gap, left for #48: the state import does not look for a
completion already recorded before completing a task gone from
Todoist, so a task completed in Todoist, brought in by a history
import and then found gone by the state import would be recorded
twice. This export predates every state import, so it cannot happen
with it; completions since the export (#48) must check.

## 2026-12-07 Completions since the export (#48)

**Context:** The export (16 Nov 2026) holds completions up to the day
it was made; the owner keeps using Todoist until cutover. The design
left "completions since the export" to its own PR. The Todoist API
offers two sources: the completed-tasks list (it does not say whether
each occurrence of a repeating task is listed) and the activity log
(`GET /api/v1/activities`), which logs every completion, the same
kind of record the export's history import already reads.

**Decision:**
- Every `import todoist` run also reads the activity log's
  `item:completed` and `item:uncompleted` events from 15 Nov 2026 (a
  day before the export, so nothing falls between) to now, and
  brings them in with the history import's rules: taken-back
  completions dropped, repeats within a minute counted once, a
  completion within a minute of one the item already has not
  recorded again, a task with no link given a finished item. A
  completion both the export and the log hold is recorded once.
- The log is read before the open tasks, and brought in after the
  state import, in the same change, seeing what the state import has
  added but not saved. So a task the state import completes (at
  Todoist's completion time) already has that completion, and the
  log's copy of it is not recorded again.
- On an item linked to a task that is not open and repeating in
  Todoist now, nothing new from the log is recorded (only counted
  and reported): that task was finished in Todoist, and completing
  its item records the completion, whether the state import does it
  or, when it leaves the item alone (changed here, Todoist could not
  say), the owner. This closes the gap noted in the #47 entry. The
  cost: occurrences completed since the last run (on the first run,
  since 15 Nov 2026) are not recorded for a repeating task that has
  since ended its series, lost its repeat, been deleted, or had its
  project archived in Todoist.
- A task with a finished item from an earlier run and an item now
  (reopened in Todoist) counts the finished item's completions as
  had, so none is recorded twice.
- The log is read a week at a time. Todoist says a date range
  changes its paging without saying how, so a full page (200) with
  no next page is read again in halves, down to a second; past that
  the log counts as unreadable.
- Two completions within a minute are of different occurrences
  only if no date of one (occurrence or due date) is a date of the
  other: an occurrence postponed in Todoist is placed on the rule's
  day here and on its due day in the log (from CodeRabbit's review).
  This applies to the export import too.
- A finished item made from the log knows only the title and
  project. When the export import later reaches the same task, it
  fills in the description if the notes are still empty, and the
  section's project if the item is still in the task's project or
  in none (from CodeRabbit's review).
- In the log, an id of digits alone is a real id; only the export
  has lost ones.
- If the log cannot be read, the rest of the import goes on and the
  run says so; the next run reads the whole range again.
- A completion taken back in Todoist after a run brought it in stays
  in Nudge: completions are only ever added.
- The report lines of this part start with `completions`, and
  standard error gives its counts.

**Alternatives considered:** A separate command (one more step for
the owner to remember on every run until cutover); the
completed-tasks list (may list a repeating task once, not each
occurrence); a second change in the same run (two undos for one
run); recording the log's completions on items still open here
(counted twice once the item is completed).

**Consequences:** Not yet run against the real API: the endpoint's
query form (`object_event_types` as a JSON array) and whether its
`extra_data` holds `is_recurring` and `completed_due_date_local` are
from the docs and the export, not tested. Without them, occurrence
and due dates of new completions are left empty, as for old export
events. The owner's dry run shows the counts first. The log is read
from 15 Nov 2026 on every run, so each run reads a little more until
cutover; the time rule keeps reruns from adding anything.

---

## 2026-12-08 Reminders alert in the web UI

**Context:** Until the phone app (M5), a reminder reached the owner
nowhere: the web UI only listed it on the Missed page, which has to
be opened. The owner asked for reminders to appear in the web site.
VISION.md said the phone is the only channel; the owner agreed to
change that line.

**Decision:** While a page of the web UI is open, a reminder that
comes due shows at the top of the page (every page, static or in
place), and as a browser notification when the owner has allowed
them and the page is not in front. Nothing reaches the owner when no
page is open: no Web Push, no service worker.
- `wwwroot/reminders.js` asks `GET /reminders/due` (owner only) for
  the Missed page's list and the instant the next reminder comes
  due, then asks again at that instant, every minute anyway (hidden
  tab or not), when the page is shown again, and after each enhanced
  page load (Undo, a posted form).
- Only firings from the last 24 hours alert, by the browser's clock;
  older ones stay on the Missed page, so a day away does not bring a
  wall of alerts.
- A firing is keyed by the reminder and the instant it fires, so
  the same reminder due again (next occurrence, new due date) is a
  new alert.
- Complete is a real write: `POST /reminders/complete`, the same
  write as a list's round button through `WebWrites` (change log,
  `web` source, idempotency key, the occurrence checked for a
  repeating item), then the page reloads with `?change=N` for Undo.
  It needs the owner, an antiforgery token (rendered with the
  alerts) and a key.
- Dismiss and Snooze (10 minutes, 1 hour, tomorrow 09:00) are kept
  in the browser's `localStorage` only, and write nothing. A snoozed
  firing comes back when the snooze ends and is shown for 24 hours
  from then, even past its first day. What is kept for a firing is
  dropped two days after it was last written once the firing is no
  longer due, not at once, so a look begun in one tab before another
  tab dismissed a new firing cannot take the dismissal away.
  Every change made from what was read (dismiss, snooze, notified,
  prune) holds a Web Lock named after the store, so one tab cannot
  write back a copy read before another tab's change. The alerts show
  only when signed in, and the owner cookie is Secure, so their pages
  are secure contexts and have Web Locks. A browser without them, or
  a refused lock, writes unguarded: a lost dismissal at worst.
- A reminder whose fire time cannot be represented (an offset past
  the last date of the calendar) does not fire, on the Missed page,
  in the navigation's count and in the alerts, rather than failing
  them (found by CodeRabbit on PR #53). The
  owner first chose a Snooze that adds a reminder to the item; that
  was changed because a fixed-instant reminder in the past counts as
  missed for as long as the item is open, so on a repeating item
  each snooze would stay on the Missed page for good.
- Desktop notifications are offered in the alerts ("Turn on") while
  the browser has not been asked; a browser asks only once. One per
  firing, tagged so that several tabs show one. Not in the account
  menu: whether it would show depends on the browser's state.

**Alternatives considered:** Web Push through a service worker, so a
reminder arrives with no page open (push keys, stored subscriptions
and a server scheduler; it overlaps M5's backup push). An
interactive Blazor component in the layout (a circuit on every page,
which static pages avoid on purpose). Snooze as a new reminder on
the item (see above).

**Consequences:** Dismiss and Snooze do not follow the owner to
another browser, and do not take a reminder off the Missed page; M5's
acknowledgements should replace them. A completion made in another
tab, or in a list on a page that updates in place, leaves its alert
up to a minute. A browser that allows notifications only from a
service worker (Chrome on Android) shows the alert in the page only.

## 2026-12-08 MCP server design

**Context:** M6 needs an MCP server whose tools "match the names
planning-agent already calls". A survey of planning-agent found it
does not use MCP at all: it imports a vendored copy of todoist-mcp's
functions and calls the Todoist API in process, through nine tools
(`get_task`, `find_tasks`, `find_tasks_by_date`, `get_projects`,
`add_task`, `update_task`, `complete_task`, `delete_task`,
`reschedule_tasks`) whose results are plain text the model reads.
Its context snapshot and nightly replan call Todoist directly. No
SDK, transport or host had been chosen. Made without the owner, as
the working mode since 2026-12-05 allows; to confirm.

**Decision:**
- Inside Nudge.Web at `/mcp`, with the official C# SDK
  (`ModelContextProtocol.AspNetCore`), Streamable HTTP, stateless
  (no sessions to lose on a restart). C# keeps to the 2026-11-12
  decision; planning-agent runs on Fly, so stdio would not reach it.
- Only API tokens are accepted (the API's scheme), never the owner's
  web sign-in cookie, so a page elsewhere cannot drive it. Changes
  are recorded as `api:<token name>`, as for the REST API.
- Every write goes through `WriteRunner.ExecuteAsync` with the same
  work, method, path and body as the matching REST call, as the web
  UI's `WebWrites` does: one write path, one set of checks. Each
  write sends a fresh key (`mcp-` and a GUID), as the 2026-11-15
  decision asks; a tool call the client retries is a new request.
- The nine tools keep planning-agent's names, parameters and text
  format (`[id] title | due: DATE (recurring) | p1 [contexts]`),
  with Nudge's ids; a list other than Next actions is added to the
  line. Errors come back as an MCP error result whose text starts
  `Error:`.
- Mappings: Todoist priority 4/3/2/1 (p1 to p4) is Nudge high,
  medium, low, none. Labels are contexts by name, ignoring case; an
  unknown name is refused with the known ones listed, rather than
  creating a context from a model's typo. `project_id` is a Nudge
  project id, or `inbox` for the inbox list; `get_projects` lists
  `[inbox] Inbox` first and nested projects as `Parent / Child`.
  `add_task` puts an item with a project on Next actions and one
  without in the inbox. `update_task`'s `labels` replace the item's
  contexts, one write per context added or removed, after every name
  is checked.
- `due_string` takes a date (`YYYY-MM-DD`, optionally with `HH:MM`),
  the web UI's date words, or a repeat in Todoist's words through
  the import's translator; anything else is refused.
- `reschedule_tasks` keeps the item's time when none is given (the
  web UI's variant of the REST reschedule, which reads the time
  inside the write's transaction) and keeps the repeat rule; it
  refuses a high-priority item with `PriorityProtectedError`, as
  planning-agent's p1 rule does; the prompts name that error. The
  same day without a time is left alone, as Todoist's code does.
- `find_tasks` searches open items. `query` takes a subset of
  Todoist's filter language: `today`, `tomorrow`, `overdue`,
  `no date`, `recurring`, `p1` to `p4`, `@context`, `#project`,
  `##project` (with sub-projects), `#inbox`, `due before: D`,
  `due after: D`, `due: D` / `due on: D`, `search: text`, joined
  with `&`, `|`, `,` (as or), `!` and parentheses. Anything else is
  refused with the supported list. All given parameters must match.
  A query over 1,000 characters is refused: the parser recurses,
  and a stack overflow would stop the whole app.
- Found by the independent review: writes refuse a finished item
  ("The task ... is completed."), as Todoist refuses a closed task;
  the line marks it `| completed`. An item with
  `doNotAutoReschedule` is marked `| no auto-reschedule`, where the
  agent used to see Todoist's `no_reschedule` label; it is not
  refused, as planning-agent's interactive reschedule did not refuse
  the label (only its nightly query left it out, #55, #56). An
  unexpected failure is answered `Error: internal error` and logged,
  and one broken `reschedule_tasks` entry is reported on its own
  line without stopping the others. `update_task` with nothing to
  change answers "No changes specified."; an empty `due_string` is
  no due date; both as planning-agent's tools do.

**Alternatives considered:** A separate Python server like
todoist-mcp (a third thing to deploy, against the C# decision). The
MCP layer calling the REST API over loopback HTTP (the same
contract, but a base address to configure and a second hop, while
`WriteRunner` already serves a non-HTTP caller). Creating contexts
for unknown labels, as Todoist does (a typo becomes a context).
Keys derived from the MCP request id (ids repeat across
connections).

**Consequences:** planning-agent still needs code changes to use it
(#55): an MCP toolset, and its snapshot and nightly replan moved off
Todoist. Todoist sections, comments, sub-tasks, favourites, durations
and deadlines have no tools. The import does not yet map the
`no_reschedule` label (#56).

## 2026-12-09 MCP server: answers to CodeRabbit's review (#54)

**Context:** CodeRabbit's review of PR #57 raised five points; all
five were fixed, each with a test. This records the ones that set
behaviour.

**Decision:**
- A write tool's refusals (a finished item; a p1 item for
  `reschedule_tasks`) are checked again inside the write's own
  transaction, on the item as it then stands, before the REST work
  runs. The earlier read still answers first, with the same text, so
  a refusal reads the same whichever check makes it. Another
  request may finish or raise an item between the two.
- `find_tasks` takes the day and the time from one clock reading.
- A context is found by its name with case ignored, as before. The
  database keeps names apart only in ASCII letters' case, so `été`
  and `ÉTÉ` can both exist: then the one of exactly the given name
  is meant, and a name matching several in another case (`Été`) is
  refused with their names.
- In a filter, only the syntax's words may be spaced any way
  (`no  date`, `due  before:`); a context, project or `search:`
  text after them keeps its inner spaces as written, as names keep
  theirs.

**Alternatives considered:** Refusing duplicate names that differ
only in non-ASCII case when contexts are made (a change to the
context API, and existing data may already have them).

**Consequences:** `@two words` no longer finds a context named
`two  words`.

## 2026-12-09 A weekly rule on another weekday shows as itself

**Context:** The owner saw an item repeating every week on Friday
shown under How often as Custom, with its raw RRULE, though the
summary read "Every week on Friday". The weekly presets offered only
the due date's weekday (today's when there is no due date), so a
weekly rule on any other day matched no preset. The RRULE field had
no help for someone who is not an iCalendar client.

**Decision:**
- When the item's rule is "every week" or "every 2 weeks" on a
  weekday other than the due date's, that preset is offered too,
  after the due day's own two, and is the one selected. The list
  otherwise stays as it was; choosing another preset drops it.
- The Custom rule field links to the RFC 5545 recurrence rule
  reference on icalendar.org (new tab) and names the parts Nudge
  reads: FREQ, INTERVAL, BYDAY, BYMONTHDAY, BYMONTH, UNTIL, WKST.

**Alternatives considered:** Always offering every weekday (fourteen
weekly options). Showing any rule that is no preset as an option in
its own words (covers more rules, but takes Custom's place for rules
the owner typed). Linking the RFC itself (dense to read).

**Consequences:** Custom now appears only for rules that are no
preset on any weekday.

## 2026-12-09 Date and time pickers

**Context:** The owner found the date and time fields "kind of bare
bones": they were the browser's own `<input type="date">` and
`<input type="time">`, and the due time showed a seconds field
(`step="1"`). Todoist's scheduler (TODOIST-REFERENCE.md, "Date picker"
and "Scheduler in detail") is the model.

**Decision:** A small in-house picker, no component library.
- `DateField` (a field's button and popover) and `DatePanel` (what
  is inside: a box for typed date words, Today, Tomorrow, This
  weekend, Next week, No date, and a month calendar) are used for the
  due date, Defer until (item and Organize), the repeat's Starting
  date, and the rows' quick date menu, whose "Pick a date" field and
  Set button the calendar replaces. `TimeField` holds a box for typed
  times, No time, and the times of the day every 15 minutes.
- Each keeps the field's form value (yyyy-MM-dd, HH:mm or HH:mm:ss)
  in a hidden input under the field's old name, and hands the same
  text to the same save as before (`SaveDueDateAsync`,
  `SaveDueTimeAsync`, `SaveDeferAsync`, the Organize form, the
  repeat's start, `DateMenu`'s write), so no write path changed.
- The popover is the browser's (`popover`), as the quick date menu
  already was: it opens, closes on Escape or a click outside, and
  sits over a modal dialog with no script. On a phone it is a sheet
  along the bottom, as the quick date menu is and as Todoist's is.
  Until the circuit is up the button is disabled, as the fields were.
- Typed dates (`DateText`): today, tod, tomorrow, tom, a weekday or
  its three letters (the next one, today included), "next <weekday>"
  (as quick add reads it), next week, this weekend, next month,
  "in N days|weeks|months", "12 jan", "jan 12" with an optional year
  (without one, the next such day, today included), yyyy-MM-dd, and
  no date / none. Numbers with slashes are read only when they cannot
  be taken either way (27/1 or 1/27); "3/4" is refused and asks for
  the month in words, since Nudge writes dates day first and Todoist
  reads them by the owner's settings. Enter applies; words it cannot
  read are refused under the box, and nothing changes.
  A weekday before a date must be that date's ("Mon 11 Dec 2026" is
  refused, since 11 Dec 2026 is a Friday); digits are 0 to 9 only.
- Choosing the date or time already set closes the picker and writes
  nothing, as the native fields only fired on a change (the time's
  save has no check of its own).
- Typed times (`TimeText`): 9, 9am, 9:30, 9.30pm, 21:30, 21:30:15,
  noon, midnight; like Todoist, "1300" without a colon is refused.
  Times are shown on the 24-hour clock, as the rest of Nudge shows
  them; seconds show only when a time has them, so a time of
  09:30:45 survives untouched unless another is chosen.
- The week starts on Monday (Next week is a Monday). Today is
  outlined, the chosen day filled, days before today dimmed but
  still choosable.
- Keyboard: the typed box takes the focus when a picker opens; Tab
  moves to the choices and the calendar; in the calendar the arrow
  keys move by a day or a week (into the next or previous month),
  Home and End to the week's ends, Page Up and Page Down by a month.
  A small script, `wwwroot/pickers.js`, moves the focus, keeps Enter in
  the typed box from submitting a form around it, and scrolls the
  time list to the chosen time; the rest is Blazor.
- The `t` shortcut now lands in the typed box, as Todoist's does.
  The 2026-12-07 shortcut decision kept it on the first choice only
  because the menu had no typed box then.

**Alternatives considered:** A component library (MudBlazor,
Radzen, Blazorise): a large dependency and its own look, for three
fields. A JavaScript date picker (flatpickr and the like): a second
way to hold state beside Blazor's. Keeping the native inputs and
only styling them: the browser's own calendar cannot be styled, and
the seconds field stays.

**Consequences:** The fields can no longer be typed into as dates
directly; the typed box is in the popover. Todoist's duration, time
zone and repeat words in the date box are not offered. bUnit is now a
test dependency (AngleSharp moved to 1.10.1 with it).

## 2026-12-11 Todoist's `no_reschedule` label becomes a flag (#56)

**Context:** planning-agent's nightly replan leaves alone Todoist
tasks labelled `no_reschedule`. Nudge has `doNotAutoReschedule` on
items for the same job, but the state import turned every label into
a context, so the flag would have arrived as a context the replan
does not read.

**Decision:**
- A task with the label `no_reschedule` (case ignored, whether the
  label is in the owner's list or only on the task) becomes an item
  with `doNotAutoReschedule` set. The label is not made a context;
  the report says so with a `note` line.
- The flag is one more field of the three-way merge (`noreschedule`,
  `true` or `false`): a label added or removed in Todoist sets or
  clears it, unless the flag was changed in Nudge too, where Nudge's
  value is kept.
- Links written before this field existed count it as `false`, the
  value every imported item had, so a flag set by hand in Nudge is
  seen as an edit and kept rather than cleared by the next import.

**Alternatives considered:** Keeping the context as well as setting
the flag: two things to keep in step, and a context nobody uses to
pick work.

**Consequences:** A `no_reschedule` context made by an import run
before this change stays (it is still linked). Items lose it on the
next import, as the label no longer maps to it, unless their
contexts were also changed in Nudge, where Nudge's contexts are kept
whole; the owner can delete the context by hand either way. The
history import is unchanged: it makes finished items only.

---

## 2026-12-11 Durations and deadlines

**Context:** A trial import of the owner's Todoist account found
tasks with a duration or a deadline, which the import could only
leave out or write into the notes. The owner decided Nudge needs
both as fields of their own before the real import.

**Decision:**
- `Item.Duration` is a whole number of minutes, 1 to 10080 (a week),
  or null. Anything else is refused by the item, the API (400 on
  `duration`) and a check constraint. It is not tied to the due time:
  rescheduling or moving a repeating item on to its next occurrence
  keeps it, as Todoist keeps a task's duration.
- `Item.Deadline` is a day, or null, apart from the due date:
  rescheduling, completing an occurrence (or `reschedule_tasks`) and
  finishing the item never change it.
- REST: `duration` and `deadline` in the item view, on create, and
  in PATCH, where null clears them (as `deferUntil`).
- MCP: task lines end with `| duration: 1h 30m` and
  `| deadline: 2026-12-20` (after the list, before a deferral).
  `add_task` and `update_task` take `duration` with `duration_unit`
  (`minute`, the default, or `day`) and `deadline_date`, Todoist's
  own names (planning-agent's tools have neither); in `update_task`,
  `duration` 0 and `deadline_date` "none" clear them.
- Web UI: the item page has a Deadline date field (the shared date
  picker) and a Duration text field that takes minutes ("45") or
  hours and minutes ("1h 30m", "1.5h", "90 min"); empty clears
  either. Rows show the duration as "1h 30m" and the deadline as
  "deadline Fri 20 Dec", red once it has passed (unless the item is
  finished), as Todoist flags a late deadline.
- Import: Todoist's duration in minutes is taken as is, in days as
  days × 1440 minutes with a `note` line; one outside 1 minute to a
  week is left out with a `note`. The deadline goes on the field
  (one that is not a plain date still goes into the notes). Both are
  fields of the three-way merge, and links made before them count
  them as empty, so a value set by hand in Nudge is kept. A
  "Deadline in Todoist: …" paragraph an earlier import put in the
  notes goes: with the notes as imported, by the normal merge; where
  the notes were edited here since, that one paragraph is taken out
  and the rest kept.

**Alternatives considered:** Duration as a TimeSpan or with a unit
(Todoist keeps minutes or days): minutes alone are simpler and a
week covers every real task. Deadline as an instant: Todoist's is a
day. Keeping the notes line: it would not show on rows or sort.

**Consequences:** Nothing sorts or filters by deadline yet (Todoist's
deadline views are not copied); the Agenda and Today views are
unchanged. The history import still makes finished items without
either field.

## 2026-12-12 Every browser and phone check runs in CI

**Context:** Firefox and phone checks ran only on the owner's
laptop, by hand, through a remote session. The laptop sleeps, so
work waited on it.

**Decision:** CI installs Chromium, WebKit and Firefox. The picker
in the item dialog is checked in all three engines. Every view at
phone size and the picker's phone sheet run on each of `Phones`: a
plain 375x812 Chromium phone, Playwright's iPhone 13 (WebKit) and
Pixel 7 (Chromium), and Firefox at 375x812 with touch (Playwright
has no mobile mode for Firefox).

**Alternatives considered:** Running every browser test in every
engine: about three times the run for little more cover, since most
tests check the app's behaviour, not layout. Keeping the laptop for
Firefox and phones: it is not always on.

**Consequences:** A PR's CI result is the cross-browser verdict; a
failure names the phone or engine in its message.

## 2026-12-12 Recurrence test cases are a shared data file

**Context:** The Android app (M5) applies changes offline, repeating
items included, so it needs a Kotlin recurrence engine that agrees
with the C# one day for day (VISION.md, "Offline and sync").

**Decision:** `testdata/recurrence-cases.json` holds the cases both
engines must pass: rules that parse (with their canonical text),
rules that are refused, `NextAfter` / `NextOnOrAfter` cases, and
`NextAfterCompletion` cases in both modes. Dates are ISO days;
`null` means the series has ended. `SharedRecurrenceCasesTests` in
`Nudge.Core.Tests` runs it; the Kotlin tests will read the same
file. The existing C# recurrence tests stay as they are, the named
M1 regression test included.

**Alternatives considered:** Generating the expected values from
the C# engine at build time: the file would then only say what C#
does, not what is right, and a C# bug would pass to Kotlin. A
separate copy per language: the two would drift.

**Consequences:** A recurrence behaviour change starts with a case
in the file, and both engines must follow. Item-level behaviour
(moving a due date, the repeat rule kept on a new date) is not in
the file yet; it may be added when the Kotlin item model exists.

## 2026-12-12 The Android app ships reminders first

**Context:** The Todoist import (M4) and the planning-agent switch
(M6) are done, so phone reminders are the last thing that keeps the
owner on Todoist. M5 as written builds sync, offline edits, quick
add, the Kotlin recurrence engine and alarms before the app is
usable.

**Decision:** The owner chose a reminders-first release: the app
reads everything from the server, shows the lists, schedules every
reminder as a local exact alarm, and offers Complete and Snooze from
the notification. Completions made offline are queued and replayed
with idempotency keys; the server's answer wins. The app signs in
with a Nudge API token. Offline editing, quick add, the Kotlin
recurrence engine, the delivery log, push and the health page come
after (MILESTONES.md M5).

**Alternatives considered:** The full M5 at once: the owner keeps
paying for Todoist months longer. Pausing Android for web work: the
web UI cannot alert with no page open.

**Consequences:** Until the Kotlin engine exists, completing a
repeating item offline shows it done on the phone and the next
occurrence arrives at the next sync. All M5 acceptance criteria
still stand for the milestone as a whole.

## 2026-12-12 Sync reads the change log

**Context:** The Android app keeps its own copy of the data and has
to catch up with what changed on the server (M5).

**Decision:** `GET /api/sync` without `after` returns every open
item (not finished, not deleted), every project and every context,
with `full` true and a `cursor`: the number of the last change. With
`after` set to that cursor it returns only the items, projects and
contexts that later changes wrote to, as they are now, and lists in
`itemsGone`, `projectsGone` and `contextsGone` the ones that are no
longer open. What a change touched is read from the rows its entries
name: an item from Items, ItemContexts, Completions and Reminders
(a changed reminder is looked up for its item), projects and
contexts from their tables. The cursor is read before the rows, so a
change saved meanwhile may be sent twice but never missed. A cursor
ahead of the server's (a restored database) gets a full answer.
Every answer also carries the owner's time zone and, for the items
it sends, `reminderTimes`: when each reminder fires, worked out by
the server's own `Reminder.FireTime`, so the phone does not have to
repeat the daylight-saving rules to schedule its alarms.

**Alternatives considered:** An updated-at column on each table:
needs a migration and every write to keep it, and clocks can go
backwards; the change log already numbers every save in order.
Sending the change entries themselves: the phone would have to
rebuild rows from column diffs.

**Consequences:** No schema change. Finished items are not synced,
so the phone has no history; the completion history stays on the
server. Pages of a very large delta are not split yet.

## 2026-12-12 The Android app keeps its copy in one JSON file

**Context:** M5 planned a local database on the phone. The first
release only reads: it holds the open items (about a hundred),
projects and contexts, replaced or patched by each sync.

**Decision:** The app (`android/`) keeps the last sync's result as
one JSON file in its private storage, written to a new file that
then replaces the old one. Lists are worked out from it in Kotlin.
The app signs in with a Nudge API token pasted into its settings
and kept in its private preferences. HTTP is OkHttp, JSON
kotlinx.serialization, background sync WorkManager every 15
minutes. CI (`.github/workflows/android.yml`) runs the unit tests
and keeps the APK as an artifact, signed with a key from repository
secrets when there is one.

**Alternatives considered:** Room now: a schema, migrations and an
annotation processor for data that is only ever replaced; it can
come with the offline change queue, which needs queries. Signing in
with Google on the phone: the API already takes tokens, and a token
can be revoked on its own.

**Consequences:** Until the signing-key secrets are added, CI builds
are signed with each runner's debug key and do not install over
each other.

## 2026-12-13 The Android app signs in with Google through the server

**Context:** Pasting an API token into the phone was a poor first
step (owner, 2026-12-13); he asked to sign in with his Google
account. The web UI already signs the owner in with Google and only
allows the configured account.

**Decision:** The app opens `/phone/signin?challenge=...` in the
browser, where the challenge is the S256 of a random verifier kept
on the phone (PKCE, RFC 7636). The page needs the owner's web
sign-in, names the account, and its button is an Android intent
address that gives a one-time code to package `nudge.android`
only. The app posts the code and the verifier to `/phone/token`
(anonymous, outside `/api`), which checks them and makes an API
token named `phone-<date>-<time>-<random>`. Codes are random 32
bytes, kept in memory for five minutes and used up by any attempt.
Pasting a token stays available.

**Alternatives considered:** Google's own sign-in on Android
(Credential Manager) with the server checking Google's id token: a
nicer account sheet, but it needs an Android OAuth client in the
Google Cloud project, tied to the signing key, which the owner
would have to make by hand. A custom-scheme or App Link redirect
without a confirming page: another app could claim the scheme, and
an App Link from a redirect may stay in the browser.

**Consequences:** Every sign-in makes a new token; old ones stay
until revoked. A restart of the server drops codes waiting to be
used, which only means signing in again.


## 2026-12-13 The rest of M5, in order

**Context:** The first release of the Android app is on the
owner's phone. The rest of M5 was planned for his go-ahead.

**Decision:** The owner chose this order: the delivery log and
Missed reminders; a health page; the recurrence engine in Kotlin;
offline edits through one change queue (schedule, quick add, an
item editor); push through Firebase Cloud Messaging (re-sync, and a
backup push 5 minutes after an unconfirmed reminder); then a
one-week soak with Todoist's reminders still on. Defaults taken
with the plan: the server wins when the phone and the server both
changed an item; re-notify stays every 10 minutes with no
escalation.

**Alternatives considered:** Offline edits first: more useful day
to day, but a missed reminder would go unnoticed until the log
exists. ntfy or UnifiedPush instead of Firebase: no Google, but
another app on the phone and another server to run.

**Consequences:** The owner makes a Firebase project before push.

## 2026-12-13 The delivery log is bookkeeping, outside the change log

**Context:** M5 asks the phone to record scheduled, fired, shown and
acknowledged for every reminder, and the server's Missed reminders
to follow from it. Every write of the API goes through the write
runner: logged as a change, undoable, with dry runs and
idempotency keys.

**Decision:** The phone keeps each event as an entry with an id of
its own and sends them in batches to `POST /api/deliveries`, which
stores each id once in a `Deliveries` table. Like API tokens and
idempotency records, entries are not in the change log; the
endpoint carries a bookkeeping mark instead of the runner's, and
the write guarantee tests list it by name as the one exception.
Kinds: scheduled, fired, shown, blocked (notifications off),
completed, snoozed (with until) and swiped. Entries are kept for
30 days from the firing. A firing is the reminder id and its fire
time, as `GET /api/sync` gives it. Missed reminders leave out a
reminder while the phone has it snoozed; a swipe after a snooze
brings it back. Each missed reminder says whether the phone showed
it, and a new page, `/deliveries`, lists the last 7 days. The app
gets a Missed tab worked out from its own firings.

**Alternatives considered:** Through the write runner: every sync
of the phone would be a change on the Changes page, and an undo
could take entries away. A page of its own outside `/api`: the web
side only takes the owner's cookie.

**Consequences:** A reminder the phone has not reported shows as
"not confirmed by the phone"; step 5's backup push will use the
same test. Missed still keeps a reminder until the item is
completed or rescheduled, as before.

## 2026-12-14 Push first, next dates from the server, Room before edits

**Context:** An architecture review of the rest of M5 raised three
points; the owner agreed with all of them.

**Decision:** Push ("sync now" after every change, and the backup
push) moves up to right after the delivery log, so a reminder set on
the web reaches the phone within seconds rather than at the next
15-minute sync. The phone does not get a recurrence engine of its
own: each sync sends a repeating item's next date, which the phone
uses to advance an item completed offline until the server answers.
The phone's JSON files give way to a Room database before offline
editing starts.

**Alternatives considered:** The order of 2026-12-13 ("The rest of
M5, in order"): reminders made on the web could wait up to 15
minutes, and the Kotlin engine would be a second copy of the
hardest code to keep right.

**Consequences:** VISION.md's "recurrence rules in Kotlin as well"
and the shared test cases run by both engines no longer describe
the plan; VISION.md is unchanged until the owner says otherwise.
The shared cases stay, run by the C# engine. An item completed
offline more than once before a sync advances only as far as the
dates the last sync sent.

## 2026-12-14 Sync cursors carry a check against restores

**Context:** A database restored from the Litestream backup loses
the changes made after the backup's last copy, and its next changes
take their numbers again. A phone whose cursor came from the lost
changes would then get a delta that skips the new changes up to its
cursor and keeps rows the lost changes wrote. A cursor ahead of the
server's was already answered in full, but only until new changes
pass it (architecture review, 2026-12-13).

**Decision:** Every sync answer carries `cursorCheck`: when the
change its cursor names was made, in ticks (null for cursor 0). The
app keeps it with the cursor and sends it back as `check`. If the
change numbered `after` was made at another time, the answer is
full. An app that sends no check is answered as before.

**Alternatives considered:** A database id kept in a table of its
own: needs a migration, and a restore brings the same id back, so
it would not tell a restored database apart. A cursor made of text:
breaks the apps already installed.

**Consequences:** No schema change. Two changes made in the same
100 ns would share a check; a restore cannot produce that.

## 2026-12-14 A phone sign-in revokes the earlier phone tokens

**Context:** Each Google sign-in of the app made a new API token
named `phone-...`, and the earlier ones stayed active for good.

**Decision:** `/phone/token` revokes every active token whose name
begins with `phone-` in the same save that makes the new one.
Tokens made with the token command line, under other names, are
untouched.

**Alternatives considered:** The app sending its old token to be
revoked: misses a token left by an app that was uninstalled. Token
expiry: the phone would have to sign in again from time to time.

**Consequences:** Only one phone can be signed in with Google at a
time. A second device needs a token made by hand.

## 2026-12-14 Push through FCM, settings from the server

**Context:** Step 2 of the rest of M5: pushes so changes reach the
phone at once, and a backup push for a reminder the phone has not
confirmed. The repository is public, and a google-services.json in
it would publish the Firebase project's keys. The owner agreed the
same day that VISION.md should say the server sends next dates;
it now does.

**Decision:** Firebase Cloud Messaging, HTTP v1 API, called by the
server with a JWT signed by the service account's key (no Google
SDK). Both Firebase files are Fly secrets (`Push__ServiceAccount`,
`Push__GoogleServices`, JSON or base64); the phone fetches the
app's values from `GET /api/push/config` and starts Firebase in
code, with no Google services Gradle plugin. A background service
looks at the change log every 3 seconds and sends a data push
"sync" to every phone after any change, whatever made it; once a
minute it sends "remind" for each firing on an open item that came
due between 5 minutes and a day ago with nothing from a phone but
"scheduled", once per firing, recorded in the delivery log as
"pushed" by the server. Push tokens live in a PushDevices table, one
per API token, outside the change log like the delivery log; POST
/api/push/devices is bookkeeping. On either push the phone syncs,
which sets the alarms again and shows what is due.

**Alternatives considered:** The google-services plugin with the
file kept in an Actions secret: one more secret for the owner to
paste, and a new build for any change. A save hook in
NudgeDbContext in place of watching the change log: an undo and
the importer save in other ways, and a hook would push from inside
a request.

**Consequences:** Without the two secrets push is off and nothing
changes. The first round after push comes on may send one "remind"
for firings of the last day that no phone logged. A push that
fails is not retried for the same firing; Missed still lists it.

## 2026-12-14 Today's week ahead shows deferred items, dimmed

**Context:** A task due Friday that cannot be done before Friday was
listed in Today's "Next seven days" as if it could be done now. The
owner wants it out of what is actionable but still visible when
planning the week. Nudge already had a defer date (`DeferUntil`),
which left such an item out of the Today view entirely.

**Decision:** No new field: the defer date is the start date. Today's
Overdue and Today groups and the Today count still leave out items
deferred past today. Its Next seven days group keeps them, by due
date, drawn dimmed with a dashed mark in place of the complete button
and "from <day>" first in the facts. Next actions and the other lists
are unchanged.

**Alternatives considered:** A separate start date beside the defer
date: two fields that mean the same in GTD. Hiding deferred items
from the week too (as before): the owner loses them when planning.

**Consequences:** No schema, API or sync change, so the phone app and
planning-agent are unaffected. Only the row loses its button: the
item's own page still offers everything, for a task done early.

## 2026-12-14 Reschedule and custom snooze on the reminder

**Context:** The notification offered Complete, 10 minutes and 1
hour. The owner wants what Todoist's reminder offers: Reschedule
right there, mostly to put a repeating chore (trash day) off until
it comes round again, and a snooze to a picked time (a pill at 7 am,
taken at 5 pm when home) that does not move the series.

**Decision:** Three buttons: Complete, Snooze and Reschedule. Snooze
opens a sheet (10 minutes, 1 hour, until a picked time) and moves
only that alarm on the phone, as the old buttons did. Reschedule
opens a sheet: "Next time it repeats" for a repeating item, then
tomorrow, a week later, next Monday, or a picked date. A day goes
through `PUT /api/items/{id}/due`, which moves one occurrence and
keeps the rule. The next occurrence goes through a new
`POST /api/items/{id}/skip`, which moves the item on by one
occurrence exactly as completing would, without recording a
completion; like Complete, it names the occurrence, so a repeat of
the request is refused rather than skipping two. Both are queued on
the phone with an idempotency key. The delivery log gets a
"rescheduled" answer.

**Alternatives considered:** Working out the next occurrence on the
phone: there is no recurrence engine in Kotlin (2026-12-14 plan), and
the server is the one that moves the series. Completing the
occurrence for "next time": it would count as done in the history.

**Consequences:** "Next time it repeats" shows no date on the sheet,
since the phone does not know it until the sync. Offline, a
rescheduled item keeps its old date in the lists until the change
reaches the server.

## 2026-12-14 The phone's Health page

**Context:** M5 needs a way to see, on the phone, why a reminder
might not arrive. Alarm firing on the owner's phone is still
unverified, and the owner prefers light checks to long manual tests.

**Decision:** A Health page in the app, from a button beside
Settings. It lists notifications (and whether the Reminders channel
is off), exact alarms, battery optimization, restricted background
use, the last sync and its error, push, the reminder alarms set and
when one last went off, what is waiting to be sent, and the version.
Each permission or device-setting problem has a Fix button to the
system screen. A Test button
sets an alarm one minute ahead through the same `setAlarmClock` path
as reminders, and the page reports how late it went off. The app
asks for `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`, so Fix can lift
battery optimization in one tap; Play policy limits that permission,
but the app is sideloaded.

**Alternatives considered:** Reporting health to the server for the
web app: more moving parts for one phone; the delivery log already
tells the server what it needs. A page on the server only: cannot
see the phone's permissions.

**Consequences:** No server change. The rows are worked out from a
plain snapshot, so they are tested off a phone; the Fix screens and
the test alarm are only checked on a real phone.

## 2026-12-15 The phone keeps its data in Room

**Context:** Step 4 of the rest of M5 (2026-12-14 "Push first, next
dates from the server, Room before edits"): the phone's five JSON
files give way to a database before offline editing, which needs a
change queue it can query and update in transactions.

**Decision:** One Room database, `nudge.db`, holds the synced copy,
the firings and the three queues (completions, reschedules, delivery
log). The copy's rows and the firings keep their JSON in one column
with a position, since the app loads and saves them whole; the queues
have a column per field and a unique key, so adding the same entry
twice adds it once. The stores keep their methods, so the rest of
the app is unchanged, and a database failure surfaces as the
IOException a failed file write gave. On first opening, the database
takes in any old JSON files and then deletes them. Main-thread
queries stay allowed, as the files were read there. Tests run Room on
the JVM with the bundled SQLite driver.

**Alternatives considered:** A column per field for items and
firings now: nothing queries them yet, and the change queue will
show which columns it needs. Robolectric for the database tests: its
Android jar is a large download that Maven Central refused from the
cloud machine (HTTP 429).

**Consequences:** Unit tests return default values from Android's
stub classes instead of throwing, which the in-memory database needs
for its unused Context. Moving reads off the main thread comes with
the screens that edit.

## 2026-12-19 Sync sends each repeating item's next dates

**Context:** Step 5 of the rest of M5: completing or skipping a
repeating item on the phone with no signal should move it on at
once, with no recurrence engine in Kotlin (2026-12-14). Where an
occurrence goes depends on the day it is done (late completions skip
the missed ones; "after completion" rules count from that day), so
one date per item is not enough.

**Decision:** GET /api/sync gains `nextOccurrences`: for each
repeating item it sends, the day its current occurrence moves to if
completed or skipped on each of the owner's next 14 days, today
first, as runs of days with the same answer (`from`, `through`,
`next`; `next` null when the series ends, so completing finishes
it). The server works it out with the same code as Complete. A
fixed-schedule item is usually one run; an after-completion one is
one run a day.

**Alternatives considered:** A single "next if done today" date: it
goes stale the next day while the phone is offline. A longer window:
more to send for after-completion items. The delta only resends
items that changed, so the windows of the rest age: the phone is to
ask for its copy in full once a day (PR #91 does).

**Consequences:** A phone that has been offline past the window, or
holds a copy from before this change, does not know the next date:
it hides the item until the server answers, as before.

## 2026-12-19 One change queue on the phone, shown at once

**Context:** Step 5 of the rest of M5: edits made on the phone with
no signal. The phone had two queues (completions, then reschedules,
sent in that order), and hid an item while its change was waiting.
Edits of many kinds need one order, and should show at once.

**Decision:** One table, `pending_changes`, holds every change in
the order made; the Room database goes to version 2 and moves the
old queues into it. The copy the lists and alarms use is the synced
copy with the waiting changes applied on top (`Overlay`): repeating
items move to the next date the server sent (`nextOccurrences`),
relative reminders follow a new due date. A change the server took
stays, marked sent, until a sync that started after it is saved, and
applying it again to a copy that has it changes nothing, so the item
never shows its old state in between. The sync asks for everything
once a day, keeping next dates fresh. The lists open a sheet per
item: Complete, or the Reschedule choices.

**Alternatives considered:** Removing a change as soon as it is
sent, as before: the copy then shows the old state until the sync,
and an alarm of the old occurrence could be set again. Keeping two
queues: a move and a completion of the same item would go in the
wrong order.

**Consequences:** A new kind of change (quick add, edits) adds a
kind to the table, a request in the worker and a rule in Overlay.

## 2026-12-19 The phone names the items it adds

**Context:** Quick add on the phone with no signal (step 5 of the
rest of M5). The item shows at once and can be completed or moved
before the server has it, so those changes need its id.

**Decision:** `POST /api/items` takes an optional `id`. The phone
makes a random UUID for each item it adds, and every later change
names it. An id any item has or had (deleted ones included, as an
undo could bring them back) is refused with 409; an empty one with
400. Without `id` the server makes one, as before. The phone's
change queue gains a body column (Room version 3) for the request.

**Alternatives considered:** A temporary id on the phone, swapped for
the server's when the create is sent: every waiting change, firing
and screen would need rewriting at that moment, and a lost answer
would leave the swap undone.

**Consequences:** Items added on the phone have version 4 UUIDs
rather than the server's version 7, so they do not sort by creation
time; nothing sorts by id for that. Quick add on the phone does not
read date words in the title as the web does; it offers no date,
today or tomorrow.

## 2026-12-20 Two step-5 review points left as they are

**Context:** The step-5 reviews raised two more points after the
refused-changes list and the occurrence on moves (PR #94) were done.

**Decision:** Neither is worth changing. The phone does not read the
item back from a write's answer: the worker syncs right after
sending, and one item alone would leave its reminder times and next
dates stale until that sync anyway. Occurrences stay compared by
date: an after-completion series completed early can come back on
the same date, but a repeated Complete that day is already caught
(completed earlier today changes nothing), so only a stale move or
skip could land on the new occurrence, which is what the owner asked
for on that date anyway.

**Alternatives considered:** An occurrence id kept by the server for
each occurrence; a larger change for a case not seen in use.

**Consequences:** STATUS.md no longer lists them as open.

## 2026-12-20 Several phones can be signed in at once

**Context:** The owner wants the app on more than one phone. Since
2026-12-14 a Google sign-in revoked every other `phone-` token, so a
second phone signed the first one out.

**Decision:** Supersedes "A phone sign-in revokes the earlier phone
tokens". `/phone/token` no longer revokes other phones. The app
sends the token it held before (`replaces`), and the server revokes
that one only if it is an active `phone-` token; holding it is the
proof it is this phone's. The app also sends `Build.MODEL`
(`device`), which goes into the token's name. The web app's Phones
page (Menu > Phones) lists active phone tokens and signs one out,
which also drops its push token; `token revoke` drops it too. A push
token left under a new API token is removed from any other row, so a
phone that signed in again before this change is not pushed twice. A
phone token is told by its whole generated name (prefix, model,
time, random end), and `token create` refuses such names, so the
Phones page lists only phones. Pushes go only to rows whose token is
active.

**Alternatives considered:** A device id made by the app: the old
token already identifies the phone, and needs no new column. Token
expiry: a phone would have to sign in again now and then.

**Consequences:** A token left by an uninstalled app stays active
until signed out on the Phones page. Every signed-in phone sounds the
alarm for each reminder; the delivery log shows each phone's reports.

## 2026-12-21 Capture reads Todoist's Quick Add words

**Context:** The owner wants the web capture box and the phone's
quick add to read a line as Todoist's Quick Add does: `#` and `@`
special, `p1` for priority, and the like. Captures already read
date words at the start or the end of the line.

**Decision:** A capture reads tokens anywhere in the line, each
starting the line or after a space or tab and ending the line or
before one: `#name` (project), `@name` (context), `p1` to `p4`
(high, medium, low, none, as Todoist numbers them) and `{day}`
(deadline, with the date words a due date takes: today, tomorrow,
a weekday, next weekday). A name may hold spaces: the longest
project or context name that follows the mark is read. A name no
project or context has stays in the title; nothing is created. The
last project, priority or deadline wins; every token is cut from
the title. The date words are then read from the line with the
tokens cut out, so "call mom tomorrow #Home" is due tomorrow. A
line left with no title keeps all its words. An item with a
project goes in as a next action, as a capture on a project's page
already did (Todoist files it in the project, not its inbox). While
`#` or `@` is typed, the web box lists the names that fit (arrows,
Enter or Tab, Escape). `testdata/capture-cases.json` holds cases
the server and the Android app must both pass.

**Alternatives considered:** Creating an unknown `@context` as
Todoist creates a label: a phone with no signal cannot make one,
and a typo would leave a stray context. Sections (`/`), assignees
(`+`) and reminders (`!`): Nudge has no sections or assignees, and
reminders are set in the editor. Reading date words anywhere in
the line, and month-day dates: left for later.

**Consequences:** "fix p1 bug" loses "p1" to the priority, as in
Todoist. A dismissal (Backspace after date words) still covers only
date words; tokens are removed by editing the text.

## 2026-12-21 The phone edits repeat rules and reminders

**Context:** The phone's editor changed everything but the repeat
rule and reminders. Both have to work with no signal and show, and
set alarms, at once.

**Decision:** Four more kinds of change in the phone's queue: set the
rule, stop repeating, add a reminder, remove one. A reminder may be
given its id (`id` in `POST /api/items/{id}/reminders`, and in the
reminders of a new item), as items may since 2026-12-19: the phone
sets the alarm under that id before the server has the reminder, so
the same alarm is not rung again under another id after the sync. An
id in use is refused with 409. `PUT /repeat` is sent without `start`,
so the series starts from the due date the server has. The phone
works out the first day only for the rules its editor makes
(`Repeats.firstDay`: an interval, and weekdays); this is not a
recurrence engine, and next dates still come from the server. Rules
are made from choices (every N days, weeks on chosen days, months,
years), not typed as RRULE; one made elsewhere is shown in the web's
words and kept unless changed.

**Alternatives considered:** Hiding an item with a new rule until the
server answers: it would vanish just after being edited. An RRULE
field as on the web: too much to type on a phone.

**Consequences:** Completing an item with no signal right after
changing its rule hides it until the server answers, as its next
dates are not known. Rules such as "the last day of the month" and a
start date other than the due date are still set on the web.
If the server refuses a new date, a rule waiting behind it is not
sent, as it was to start from that date. A removed reminder's id can
be used again; the phone makes a random one each time, so the server
does not keep a list of old ones. The phone does not check that the
server knows the new kinds of change: both come from the same push to
main.

## 2026-12-22 The Android app updates itself in place

**Context:** The Update button opened the APK's address in the
browser. Each update meant a download, the browser's warnings,
Android's install question and Play Protect.

**Decision:** The button downloads the APK inside the app into a
`PackageInstaller` session and commits it, asking for no user action
(`UPDATE_PACKAGES_WITHOUT_USER_ACTION`), which Android 12 and later
allow an app that updates itself. The owner allows installs from
Nudge once, in the system settings. When Android asks anyway, its
question is shown. The update still starts from a tap, never by
itself: replacing the app closes it. A dialog covers the screen
meanwhile, so nothing is typed that would be lost (it can be hidden,
and says so), and a notification from the new version opens the app,
as Android does not let it open itself. The
browser download stays as the way out when this fails. The app does
not check the file itself: Android refuses one signed with another
key, or older than the installed one.

**Alternatives considered:** Installing in the background with no
tap: it could close the app in use or miss a reminder that comes due
in that moment. Google Play's internal testing track: no warnings,
but a paid account and a review for a one-person app. An app store
client such as Obtainium: another app to set up for the same result.

**Consequences:** The app holds the right to install apps. Play
Protect's own scan or warning is outside the app's control. Android's
developer verification (global in 2027) may still stop unregistered
sideloaded apps, however they are installed.

---

## 2026-12-22 Projects on the phone's app icon

**Context:** Todoist lets you add to a project by long-pressing the
app icon, picking the project and typing, with no due date to set or
clear. The phone's + always added to the Inbox,
and chose Today when opened from the Today tab.

**Decision:** Any project can be put on the app icon with a button
on its page, up to four (about what launchers show). They are
Android dynamic shortcuts named by project id, and Android's list is
the only record of them. Tapping one opens the project with the add
sheet up, "No date" chosen. The sheet adds to the project whose page
it was opened from, shortcut or +, as a next action, as the web's
project page does; a `#project` in the line still wins. Each sync
gives the shortcuts new names and drops those of deleted projects.

**Alternatives considered:** A shortcut fixed to a project called
Grocery: it breaks on a rename and puts one list's name in the code.
Offering recently used projects by itself: the list would shift from
day to day. A choice kept on the server for every phone: more to
build, for a setting made once per phone.

**Consequences:** Each phone has its own set, and a reinstall loses
it. Groceries are next actions, so they also show under Next.

---

## 2026-12-22 The server moves from Chicago to Virginia

**Context:** Fly waives a monthly bill under $5 and charges a larger
one in full. The one always-on 512 MB machine is nearly all of the
bill, and in Chicago (`ord`) it came to $4.77 per 31 days by itself.

**Decision:** Run in Virginia (`iad`), where the same machine is
$3.83. The move was made with the "Move region" workflow
(`scripts/move-region.sh`): stop the old machine, copy its volume,
start a clone on the copy, check it, remove the old machine. The two
never run together, as both would write to one Litestream backup.

**Alternatives considered:** Newark (`ewr`): the same price. Letting
the machine sleep: the server sends the phones their pushes, and
their 15-minute syncs would keep waking it. A 256 MB machine: it uses
about 240 MB at its peak, so it needs tuning first. (Both were done
later the same day; see the next entry.)

**Consequences:** About 100 seconds offline, once. The old volume
stays in `ord` for a few days as a way back, and is then deleted by
hand.

---

## 2026-12-22 The server sleeps when idle, on 256 MB

**Context:** After the move to Virginia the whole Fly bill is about
$4.30 a month, which the owner finds too close to the $5 line. He
chose to halve the memory and let the machine sleep.

**Decision:** Fly stops the machine after a few minutes with no
requests, and the next request starts it. It has 256 MB of memory
with 512 MB of swap, and .NET is set to keep its heap small. The
phones sync in the background every hour instead of every 15
minutes, since each sync wakes the server; pushes still bring a
change within seconds, because any change comes in a request, which
means the server is awake. The push loop reads its starting point
before the app takes requests, so a change in the very request that
woke it is pushed too.

**Alternatives considered:** Fly's "suspend", which wakes faster: it
does not work with swap. Longer than an hour between syncs: a missed
push would go unnoticed for longer.

**Consequences:** The first page or sync after a quiet spell waits
for the machine to start: 14 seconds when first measured, so the app
is now compiled ahead of time (ReadyToRun), which took a third off
the start in a test. The backup push for a reminder no phone confirmed is
late, by about an hour at most, if the server is asleep when it falls
due. If Android puts the phone's syncs off, it waits longer, and after
a day with no request at all it is not sent. A web page left
open keeps the server awake. About $1 to $1.50 a month in all,
estimated from list prices.

---

## 2026-12-22 Asleep means paused, on 512 MB

**Context:** Asleep on 256 MB, the machine was stopped, and waking it
is a full start: the first request waited 14 and 16 seconds in two
measurements. Compiling ahead of time did not help.

**Decision:** Fly pauses ("suspends") the machine instead, keeping
its memory on disk, and resumes it on the next request. That is not
possible with swap, which 256 MB needs, so it has 512 MB again and no
swap.

**Alternatives considered:** Staying on 256 MB with a 15-second wait
after every quiet spell. Finding what makes the start slow: worth
less now, as only a deploy or a lost pause leads to a full start.

**Consequences:** About 30 cents a month more, estimated, since
memory costs money only while the machine is awake. A full start
still happens now and then, so callers must still allow for it. The
clock can be a few seconds behind just after a resume.

---

## 2026-12-23 The Android app is io.github.kpanko.nudge

**Context:** From 2027 Android will refuse to install or update
sideloaded apps whose package name is not registered with Google. The
free account for hobbyists registers only names never seen on a phone,
so it refused `nudge.android`.

**Decision:** The application id becomes `io.github.kpanko.nudge`,
signed with the same key; the code's namespace stays `nudge.android`.
To Android it is another app: it is installed next to the old one,
signed in, and the old one is removed. It is published on a new
release, `android-app`, so that the old app does not offer an update
that Android would refuse. The server hands sign-in codes and Firebase
settings to the new name only.

**Alternatives considered:** A full account (25 dollars and a
government ID), which might take the old name. Not registering: each
phone then needs Android's one-time setting for unregistered apps,
with a day's wait.

**Consequences:** Nothing moves from the old app but what it has sent
to the server. With both installed, each reminder rings twice. The
Firebase project needs the new app, and the server's
`Push__GoogleServices` a file that names it, before the server is
deployed, or push is off. Registering is not known to stop Play
Protect's warnings.

---

## 2026-12-25 Adding by voice

**Context:** Adding to a shopping list by voice, from a smart speaker
or an Android phone.

**Decision:** A button on the phone's home screen, for any project,
that listens and adds each thing said straight to that project. The
app uses the phone's speech service itself (`SpeechRecognizer`), so
nothing passes through another list. (On a Pixel that speech service
is Google's.)

**Alternatives considered:** Google Tasks or Keep in the middle, with
Nudge reading from there: the owner does not want the detour. The
speakers: no way was found for them to hand free words to another
service since Google ended Conversational Actions in June 2023; smart
home devices and routines only take phrases fixed beforehand. Gemini
on the phone, through a custom app and Nudge's MCP server: Google
says it asks before every write, it is unclear which accounts get
custom apps, and Nudge would need OAuth. Android AppFunctions: Gemini
calls only apps in Google's preview programme.

**Consequences:** It takes a tap; "Hey Google" does not reach it, and
neither do the speakers. The app asks for the microphone at first
use. Two things said in one breath become one item. Look at Gemini
again if it stops asking about each item, or opens AppFunctions to
any app.

**Withdrawn the same day:** the owner did not find the button useful, so
it was taken out. The findings above about the other ways still stand.

---

## 2026-12-25 A project can be a checklist

**Context:** Each item on a shopping list is a task, so one trip
looked like ten finished tasks, and the list filled Next. Any later
count or ranking of tasks would be wrong because of it (IDEAS.md,
idea 1).

**Decision:** A project has an on/off setting, Checklist, in its Edit
dialog on the web. Its items stay on the Next actions list in the
data, but every view leaves them out of Next and out of the counts:
Today's, the inbox's, and the project's own number of open items. The
trip is an ordinary task that the owner adds; Nudge does not offer
one. On the phone the setting is under the gear on the project's page
(added the same day, at the owner's asking), and goes through the
change queue, so it needs no signal.

- An item given a due date still shows under Today, uncounted: a date
  was put there to be seen.
- Reminders ring and count as missed as for any item, since they must
  not go unseen.
- The setting is the project's own. Projects under it are not
  checklists unless set too.

**Alternatives considered:** A fifth list for such items: every client
would need to know it, and moving an item would change what it is.
Offering a trip when the list has items on it: one more thing that
asks, before anyone has missed it.

**Consequences:** Anything new that counts or ranks tasks must leave
out items whose project is a checklist, past completions included.
planning-agent is not told which projects are checklists; it sees
only their dated items.

---

## 2026-12-26 Every action says what it did

**Context:** Reschedule on a phone reminder closed without a word (PR
#124), and an audit found the same elsewhere. The owner: "Everything
should give some feedback."

**Decision:** No action, on the phone or the web, ends without saying
what came of it, a failure included. The forms:

- **Phone, a reminder's sheet** (Snooze, Reschedule): the sheet turns
  into the outcome and closes by itself when all went well.
- **Phone, a button on the notification itself** (Complete): the
  notification turns into the outcome for six seconds. A toast would
  be hidden behind the open shade.
- **Phone, a screen that closes** (the item menu, the editor): a toast
  over what shows next. Completing always offers Undo in the lists.
- **Web:** the Undo bar, in words that name the item and the place. A
  capture is "Added 'milk' to the inbox", which replaces the "Create
  item" kept for the time being on 2026-12-05.
- **Web, reminder alerts:** a line where the alert was, with Undo.

**Consequences:** A new action needs its words from the start
(`Feedback.kt`, `ChangeWords.cs`).

---

## 2026-12-26 Undo on the phone holds the change back

**Decision:** Complete and Reschedule on a reminder, a new date from an
item's menu, and Save and Delete in the editor offer Undo. The change
is queued and shown at once as before, but `CompleteWorker` waits up to
12 seconds, or until the offer goes, before sending it. Undo takes it
off the queue and puts the reminders back as they were.

**Why:** The server never hears of an undone change, so Undo works with
no signal and cannot be refused. Asking the server to undo
(`/api/changes/{id}/undo`) would need the change's number, a signal,
and a way to show a refusal. The holds are in memory only: if Android
ends the app, the change is sent, so nothing done is ever lost.
Its delivery log entries are saved at once too, and only wait for the
hold; Undo removes them, the queued change and the reminders' new state
in one transaction. A reminder snoozed or swiped after the change keeps
that answer when the change is undone.

This replaces the toasts of the entry above for the menu and the editor
with the lists' Undo bar, and the notification's outcome now stays for
ten seconds, with Undo.

**Limits:** Only the latest change of an item can be undone, and not
once the item has been changed again. Later undos stay on the web's
Changes page.

---

## 2026-12-26 A reminder answered in one place is quiet everywhere

**Context:** Snooze and Dismiss on the web were kept in that browser
only, so the phone went on ringing for what was dealt with at the desk.

**Decision:** The web alerts still act at once in the browser, and also
send the answer to `POST /reminders/answer`. It is stored in the
delivery log, where the phone's own answers are, with device `web`
(`Dismissed` is new there, and only the web writes it). It is
bookkeeping, not a change: nothing in the change log, no Undo number.
`PushSignal` asks `PushService` for a "sync" push, since the change log
does not move.

`GET /api/sync` has `answers`, always whole: every firing whose latest
answer, on any device, is a snooze or a dismissal. The phone follows one
given after its own last answer (`Firings.answered`): dismissed takes
the notification down and leaves the reminder in Missed; snoozed rings
again at its end. Undo on the web deletes the entry, and a phone that
followed it rings again. With no connection the browser keeps the
answer and says that the phone may still ring.

**Consequences:** A snoozed reminder leaves the Missed page until it is
back, wherever it was snoozed. Replaces "kept in this browser only" of
the reminder alerts' entry. A phone hears of another phone's snooze at
its next sync, as only the web's answers ask for a push.

**Which answer is the latest:** the one given last, by the server's
clock for the web (the page says how long it was held up) and by the
phone's own for the phone. This takes the phone's clock to be right,
as its alarms and the delivery log already do. An answer is given for
30 days from the firing; a phone takes a younger one that is missing
for an Undo. The browser sends an Undo again until the server has it.
A push that Google refuses is not sent again, as for any change: the
phone's hourly sync brings the answer.

## 2026-12-26 A reminder stays until it is answered

**Decision:** A swiped phone reminder comes back after one minute (it
was ten), every time, until the item is completed, snoozed or
rescheduled. A reminder on the phone no longer goes by itself after a
day. One that is new to the phone and more than a day old is still not
rung, so that signing in does not ring everything in Missed.

**Why:** The owner: a swipe may be a slip, so it should come back soon,
and keep coming back until he chooses to do something. This replaces
"re-notify stays every 10 minutes" of the M5 plan, which had no reason
recorded.

## 2026-12-26 No click on a complete button is dropped

**Context:** The owner had to click twice to complete a task on the
web, and the first click showed nothing. A row's complete button was
disabled for a second after every write (the hold of 2026-11-29) and
until the circuit was up, and a click on it then was dropped. One sent
on a connection that had died was lost too.

**Decision:** The complete buttons are never disabled. `LiveRow.razor.js`
fills the ring as soon as one is clicked, until the row goes, moves to
its next occurrence or shows an error. It keeps a click made before the
circuit is up and makes it again once it is, and does the same after a
reconnect. On the server a completion waits its turn behind a running
write (`CompleteInTurnAsync`), and is for the occurrence that was drawn
when it was clicked, taken once.

The hold guarded against the second click of a double click landing on
the row that moved up. The script does that now: a click in the same
place as the last one is ignored within 500 ms of it, or within 400 ms
of the list being drawn again. A click on any other row counts at once.

**Not changed:** Undo, the date menus and the inbox's Organize still
wait out the hold, disabled. A page that could not reconnect and is
reloaded forgets the click; its row then shows an empty ring.

## 2026-12-26 An open page shows changes made elsewhere

**Context:** A task completed on the phone stayed on an open web list
until a reload or a write on that page. Only the header's counts caught
up, within a minute. The owner wants the list to follow.

**Decision:** `WriteRunner`, which every write goes through (web, REST,
MCP, undo), raises `ChangeFeed`, a plain C# event, once a change is
committed. The pages that update in place (Today, Inbox, Next, a
project, Search, an item and its dialog) listen, and read again what
they show over the connection they already have. The header's counts
listen too, in place of the per-page `WriteSignal`. It is in memory
only, which is enough while Nudge runs as one process. It carries
nothing about the change, so a page never has to work out whether it is
concerned. Nothing polls.

A page does not redraw in the middle of what the owner is doing. It
asks the browser first (`live.js`), which answers after 0.4 s without
moving, typing or scrolling, with no date menu or project dialog open
and no unsaved text in an item's editor. If a row still moves just as a
click lands, a click on a complete button that was not there before the
redraw is ignored for 0.4 s: this is the one exception to "No click on a
complete button is dropped", as the click was meant for another row.

**Alternatives considered:** Polling: slower to show, and more work for
the same result. SignalR of our own, Redis or a queue: needed only with
more than one server. Sending what changed: every list would need rules
for whether the item belongs on it, which its query already has.

Waiting for, Someday, Missed, Projects, Changes and the weekly review
stay static pages, whose rows post forms or are only read. There a small
component (`LiveSignal`) listens and tells the browser, and `live.js`
fetches the page again and puts in only the new list (the element marked
`data-live-region`), so text typed elsewhere on the page is kept. They
now hold a connection as the others do, and the header's counts on them
are live. An open page kept the server awake already.

**Not covered:** An import or a token command runs in a process of its
own and is not seen until the next change. After a lost connection an
open page catches up within about 15 seconds of its return.

## 2026-12-27 Nudge gives a connected Claude its planning method

**Context:** The owner is trying weekly planning in Claude itself,
connected to Nudge's MCP server, next to planning-agent. The method was
in planning-agent's prompts. The owner wants it to come over the
connection Claude already has, and nothing about himself on GitHub.

**Decision:** `/mcp` serves two skills through MCP's Skills extension
(`io.modelcontextprotocol/skills`), with the C# SDK's own package:
`plan-my-week` and `replan-today`. They hold the method only and tell
Claude to read the owner's rules from planning-agent's notes, over a
connection of its own. A new tool, `get_planning_guide`, gives the same
text, because chats with some models do not load skills and a new skill
can take a day to appear in Claude. `reschedule_tasks` refuses more
than 8 tasks in one call, whoever calls it, as planning-agent does;
the web and the REST API have no such limit.

The skill files are `.txt`, built into the app: CI skips a change to
Markdown files alone, so an edited `.md` skill would not be deployed.
Asking before a change is left to Claude's own setting per tool
("Always ask") and the skill's words; Nudge cannot see whether the
owner was asked.

**Alternatives considered:** A skill saved in Claude: a second copy to
keep up by hand. The notes in Nudge's database now: planning-agent
would have to read them from there too, or the two copies would drift
apart. If planning-agent is retired, they move here first.

## 2026-12-27 The owner manages API keys on the web

**Context:** Keys for programs could be made only with the `token`
command line on the server, so that no request could make one. The owner
finds that hard to use.

**Decision:** Menu > API keys (`/keys`) makes, lists and revokes them.
Making or revoking one needs the owner signed in with Google and the
page's antiforgery token; an API key still opens no page and has no
endpoint for keys, so a key cannot make another. The new key is in the
answer to the form only, never in an address or stored: only its hash
is kept. So the answer is not a redirect, and the browser sends the form
once, as the answer to a second click would hide the key. Revoking asks
first, since it cannot be undone. Names stay unique for good; spaces
typed in one become dashes. Phones are not listed: they are on the
Phones page. "Last change" comes from the change log, so a key used only
for reading shows none. The command line stays.

**Alternatives considered:** Recording each key's last use: a write on
every request, for little more. Renaming keys: the change log holds the
name, so older changes would seem to be another key's.

## 2026-12-28 The phone's Missed tab is now Notifications

**Context:** After installing a new version of the phone app, the owner
could not tell whether a snoozed reminder was still going to ring.
Snoozes did survive (they are in the phone's database, and the alarms
are set again when the app is replaced), but no screen showed them:
Missed left them out.

**Decision:** The tab is called Notifications and lists every reminder
that has come due on an open item, in three groups: Active (showing, or
swiped and about to return), Snoozed (with the time it rings again, the
next to ring first) and Missed (no answer, and not going to ring again
on this phone). The number on the tab leaves out the snoozed ones, as
they want nothing yet. The screen follows a reminder that rings or is
snoozed while it is open. The web app's Missed page is unchanged.

**Alternatives considered:** A Snoozed list beside Missed: two places to
look for one question. Listing reminders still to come too: Today shows
the items they belong to.

## 2026-12-28 The web's Missed page is Notifications too

**Context:** The owner asked for the web to match the phone's new
Notifications tab.

**Decision:** `/notifications` replaces `/missed`, which leads there.
It has the phone's three groups. The server goes by the delivery log:
Snoozed while a snooze runs; Missed when dismissed on the web, or last
due over a day ago with no phone having shown it; Active otherwise. The
menu's number leaves out the snoozed, as before. The page also reads
again once a minute, so that a snooze that ends moves to Active. What
shows as an alert at the top of a page is unchanged.

**Alternatives considered:** Counting every old reminder as missed: the
phone keeps one up until it is answered, so it is still active there.
