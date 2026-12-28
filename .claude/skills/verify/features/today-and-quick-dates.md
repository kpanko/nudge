# Today and quick dates

## Sub-features

- The Today view: open items due before today (Overdue), today
  (Today) and on the seven days after (Next seven days)
- What it leaves out: Someday, items done, and from Overdue and
  Today, items deferred past today. Next seven days keeps those,
  dimmed, with no complete button and "from <day>" first in the facts
- The Today link's count: overdue and due today
- Quick dates on every row: Today, Tomorrow, This weekend, Next week,
  Pick a date, and Clear on an item that does not repeat
- A quick date on a repeating item moves that occurrence only

## How to get to it

As the owner, in the browser: **Today** (`/today`), first in
`nav.views`, with a count in `.count`. Each group is a `section` with
an `h2` (Overdue, Today, Next seven days); groups with no rows are
left out, and an empty view says so once. Rows are the same as on
Next: a round complete box named `Complete '<title>'`, the title as a
link to the item, and a date button that opens the quick date menu (a
native popover). A choice that changes the item is one write with
one Undo bar entry; choosing the day it already has changes nothing
and adds no entry.

As an API client there is no Today endpoint: the view is
`UiQueries.AgendaOf` over the items. A quick date choice is the item
page's write: `PUT /api/items/{id}/due` with the new date and the
item's current `time`, or `DELETE /api/items/{id}/due` for Clear. The
web UI keeps the time itself; the API clears a time left out.

## Driving it

Needs `nv_seed`: these journeys act on the seeded items, and count
days from the seed's today (`$NV_SEED_TODAY`, in the app's zone).

### The seed's agenda

The view's rules as SQL, over the seeded rows only (journeys run
before this one may have items due this week): proves that every
group has rows whatever day the run is on. The view itself is proven
by the browser tests below.

```bash
T=$NV_SEED_TODAY
nv_sql today-groups "SELECT CASE WHEN DueDate < ? THEN 'overdue'
        WHEN DueDate = ? THEN 'today' ELSE 'week' END, count(*)
    FROM Items WHERE DeletedAt IS NULL AND CompletedAt IS NULL
        AND State <> 'Someday'
        AND (DeferUntil IS NULL OR DeferUntil <= ? OR DueDate > ?)
        AND DueDate IS NOT NULL AND DueDate <= ?
        AND upper(Id) IN (SELECT upper(value) FROM json_each(?))
    GROUP BY 1 ORDER BY 1" "$T" "$T" "$T" "$T" "$(_nv_day 7)" \
    "$(nv_seed_ids_json)"
nv_expect "today: seed has overdue, today and week rows" \
    "overdue|2 today|3 week|9" "$(printf '%s' "$NV_ROWS" | tr '\n' ' ')"
nv_sql today-deferred "SELECT count(*) FROM Items
    WHERE DueDate <= ? AND DeferUntil > ? AND CompletedAt IS NULL
        AND upper(Id) IN (SELECT upper(value) FROM json_each(?))" \
    "$(_nv_day 7)" "$T" "$(nv_seed_ids_json)"
nv_expect "today: one dated item is deferred, shown dimmed in the week" \
    1 "$NV_ROWS"
```

### Quick dates: the write each choice sends

```bash
T=$NV_SEED_TODAY
TOMORROW=$(_nv_day 1)
nv_api qd-tomorrow PUT "/api/items/$NV_SEED_TAP/due" \
    "{\"date\":\"$TOMORROW\"}"
nv_expect "quick date: Tomorrow accepted" 200 "$NV_STATUS"
nv_expect "quick date: due tomorrow" "$TOMORROW" "$(nv_get data.due.date)"
nv_expect "quick date: logged as a reschedule" "Reschedule item" \
    "$(nv_get change.description)"
nv_capture MOVE change.id

nv_api qd-repeat-before GET "/api/items/$NV_SEED_RECYCLING"
nv_capture OCCURRENCE repeat.occurrence
nv_capture RULE repeat.rule
nv_api qd-repeat PUT "/api/items/$NV_SEED_RECYCLING/due" \
    "{\"date\":\"$T\"}"
nv_expect "quick date: Today on a repeating item accepted" \
    200 "$NV_STATUS"
nv_expect "quick date: this occurrence is due today" "$T" \
    "$(nv_get data.due.date)"
nv_expect "quick date: the occurrence stays" "$OCCURRENCE" \
    "$(nv_get data.repeat.occurrence)"
nv_expect "quick date: the rule stays" "$RULE" "$(nv_get data.repeat.rule)"
nv_expect "quick date: the reminder stays" 420 \
    "$(nv_get data.reminders.0.offsetMinutes)"
nv_sql qd-repeat-row "SELECT DueDate, OccurrenceDate, RecurrenceRule
    FROM Items WHERE upper(Id) = upper(?)" "$NV_SEED_RECYCLING"
nv_expect "quick date: row moved the due date only" \
    "$T|$OCCURRENCE|$RULE" "$NV_ROWS"

nv_api qd-clear DELETE "/api/items/$NV_SEED_CLEANING/due"
nv_expect "quick date: Clear accepted" 200 "$NV_STATUS"
nv_expect "quick date: no due date" null "$(nv_get data.due)"

nv_api qd-undo POST "/api/changes/$MOVE/undo"
nv_expect "quick date: undo accepted" 200 "$NV_STATUS"
nv_api qd-undone GET "/api/items/$NV_SEED_TAP"
nv_expect "quick date: undo puts the old day back" "$(_nv_day -3)" \
    "$(nv_get due.date)"
```

### The view in the browser (test host, fake Google)

```bash
nv_ui_smoke "FullyQualifiedName~TodayTests|FullyQualifiedName~LightRowTests"
```

`TodayTests` completes, reschedules and undoes rows in place at phone
and desktop widths, and checks the focus and the empty view.
`LightRowTests` covers the round check, the one line of facts and the
quick date menu (keyboard, Escape, a click outside, a double click,
the owner's today). They run on the test host's own small data set,
not the seed.

## End state

- The tap is due three days ago again, after the undo; the recycling
  is due today with its occurrence, rule and reminder as before; the
  dry cleaning has no due date.
- `Changes` has one row per write, and one for the undo.

## Gotchas

- Today is the owner's, from `OwnerTimeZone`. The skill runs the app
  in `Etc/UTC`, and the seed counts from the same day.
- The weekly review's lists differ on purpose: its week is today to
  today+6, and its Overdue includes Someday and deferred items.
- The Today, Inbox and Notifications counts are drawn when a page loads.
  On a page that updates in place they also change after each write,
  made there or elsewhere, and once a minute (`NavCountTests`,
  `ChangesElsewhereTests`).
- Clear is not offered on a repeating item, since a rule needs a date.
- A run that crosses midnight in the app's zone can see the seed's
  dates one day off. Run again.
