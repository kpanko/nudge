# The web UI in place

The signed-in pages, as M3.5 left them. On the launched app they are
locked, so they are proven only on the test host (see "What this
cannot prove" in [../SKILL.md](../SKILL.md)).

## Sub-features

- Lists that update in place: Inbox, Next and Today rows complete,
  move, and undo with no page load
- Inbox processing: Organize on demand, one row at a time
- Item details edited in place, field by field
- Capture and quick add: date words at the start or at the end of a
  line, highlighted as typed, dismissed with a backspace
- The Undo bar: plain past-tense words, one entry per write

## How to get to it

As the owner, in the browser:

- **Quick add** in the header, on every view but the Inbox; the Inbox
  (`/` or `/inbox`) has its own **Capture**. Date words are read at
  the start ("tomorrow call mom", "every week call mom") or at the
  end ("call mom tomorrow", "pay rent on friday", "plan next
  friday"). The words are highlighted while typed; a backspace right
  after them keeps them as text.
- An inbox row's chevron, **Organize '<title>'**, opens its List,
  Project and Defer form below the row.
- A title opens its item page (`/items/{id}`): each field saves on
  its own (selects, dates and the checkbox on change; the title on
  blur or Enter; notes on blur). Repeat has presets and Custom.
- After a write the Undo bar at the bottom says what was done to which
  item: "Completed 'Water the houseplants'; next on Wed 9 Dec",
  "Changed the due date of 'Order paint samples' to Mon 7 Dec". An
  undo says "Undid: " and those words; taking it back says "Redid: ".

As an API client none of this exists: the API never reads date words,
and its changes keep their endpoint's description ("Complete item";
an undo through the API is "Undo change", with `undoes` set).

## Driving it

### What the API does not do

```bash
nv_api words-api POST /api/items '{"title":"Invented call mom tomorrow"}'
nv_expect "words: created" 201 "$NV_STATUS"
nv_expect "words: the API keeps the title whole" \
    "Invented call mom tomorrow" "$(nv_get data.title)"
nv_expect "words: and sets no date" null "$(nv_get data.due)"
nv_expect "words: an API change keeps its endpoint's words" \
    "Create item" "$(nv_get change.description)"
nv_capture WORDS change.id
nv_api words-undo POST "/api/changes/$WORDS/undo"
nv_expect "words: undo accepted" 200 "$NV_STATUS"
nv_expect "words: an API undo keeps its endpoint's words" \
    "Undo change" "$(nv_get change.description)"
nv_expect "words: and names the change it took back" "$WORDS" \
    "$(nv_get change.undoes)"
```

### The pages in the browser (test host, fake Google)

```bash
PAGES=
for CLASS in InPlaceTests ItemDetailsTests CaptureHighlightTests \
    QuickAddTests VisibleUndoTests InboxDisclosureTests \
    ChangesElsewhereTests; do
    PAGES="$PAGES${PAGES:+|}FullyQualifiedName~$CLASS"
done
nv_ui_smoke "$PAGES"
```

Today's rows (complete, move, undo in place) are in
[today-and-quick-dates.md](today-and-quick-dates.md), with
`TodayTests`. Pick the classes the change touches:

| Class | Covers |
| --- | --- |
| `InPlaceTests` | inbox capture, complete and undo with no page load; a repeating item advanced once; double clicks; lost connection |
| `ChangesElsewhereTests` | every open list, project page, search or item dialog follows a change made through the API or in another tab; typing, an open date menu and a click about to land are not disturbed |
| `InboxDisclosureTests` | Organize on demand, one row open at a time, processing |
| `ItemDetailsTests` | every field of the item page, refusals under their field, Undo bar entries |
| `CaptureHighlightTests` | date words at the end; the highlight agrees with the server; dismissal |
| `QuickAddTests` | quick add from other views, refusals, double clicks |
| `VisibleUndoTests` | the Undo bar stays in sight |
| `NavCountTests` | the navigation's Today, Inbox and Notifications counts follow in-place writes, the item dialog and the header's quick-add |
| `ShortcutsTests` | keyboard shortcuts: rows by arrows and `j`/`k`, `e`, `t`, Enter, `q`, `/` and `Ctrl K`, `?`; none while typing |
| `PhoneLayoutTests`, `PlainLanguageTests` | every view at phone width; repeat presets |
| `SmokeTests` | the owner's day: capture, process, complete, undo, every view |

`nv_ui_smoke` with no filter runs all of them.

## End state

- The API item is deleted again by the undo: its row has `DeletedAt`
  set.
- The browser tests use their own host and database, so the scratch
  database does not change.

## Gotchas

- The browser tests use the test host's small data set, not the seed.
  Nothing here shows the seeded data in the signed-in pages.
- Words that read the date are checked on the server too: the page's
  highlight is a pattern the server renders (`data-capture` and
  `data-capture-end`), so `Highlight_AgreesWithTheServer` is the
  test to run after changing either.
- The Changes page (`/changes`) shows web changes in plain words and
  API changes by endpoint. Older changes keep their old words.
