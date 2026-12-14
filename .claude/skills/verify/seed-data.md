# The seeded data

What `nv_seed` ([seed.sh](seed.sh)) writes, all invented. Days are
counted from the owner's today in the app's zone, `$NV_SEED_TODAY`
(T below); `_nv_day N` gives T+N. Each item's id is in the variable
named, for journeys to act on. The look-around host (SKILL.md,
"Looking around") is filled with the same data, by the same code,
in the machine's zone instead of the skill's.

## Contexts and projects

Contexts: `home`, `computer`, `errands`, `phone`.

Projects: Repaint the garden shed; Plan the family reunion; Learn
watercolour painting; Kitchen refresh, with Choose the splashback
tiles under it.

## Items

| Variable | Title | List | Details | Today view |
| --- | --- | --- | --- | --- |
| `NV_SEED_LIBRARY` | Look up the library holiday opening hours | Inbox | | |
| `NV_SEED_HERBS` | Idea: grow herbs on the balcony | Inbox | | |
| `NV_SEED_NEWSLETTER` | Reply to the residents' newsletter | Inbox | due T | Today |
| `NV_SEED_KETTLE` | Receipt for the new kettle | Inbox | notes | |
| `NV_SEED_TAP` | Fix the dripping bathroom tap | Next | home, high, due T-3 | Overdue |
| `NV_SEED_VENUE` | Call the venue about the reunion date | Next | phone, reunion, due T-1 14:30, reminder 30 min before: **missed** | Overdue |
| `NV_SEED_SAMPLES` | Order paint samples | Next | computer, shed, due T 10:00 | Today |
| `NV_SEED_CLEANING` | Pick up the dry cleaning | Next | errands, due T | Today |
| `NV_SEED_DENTIST` | Book a dentist check-up | Next | **phone and computer**, medium, due T+1, reminder 09:00 | Week |
| `NV_SEED_SANDPAPER` | Buy sandpaper and brushes | Next | errands, shed, due T+2, reminder at T+2 12:00 UTC | Week |
| `NV_SEED_INVITATION` | Draft the reunion invitation | Next | computer, reunion, due T+5 | Week |
| `NV_SEED_TILES` | Compare splashback tile samples | Next | errands, tiles (nested), due T+6 | Week |
| `NV_SEED_WINDOW` | Measure the kitchen window | Next | home, kitchen | |
| `NV_SEED_LEMONS` | Sketch a bowl of lemons | Next | home, watercolour, low | |
| `NV_SEED_GREENS` | Read the chapter on mixing greens | Next | watercolour, no context | |
| `NV_SEED_RECYCLING` | Put the recycling out | Next | home, **every week** on T+1's weekday, fixed, from T+1, reminder 07:00 | Week |
| `NV_SEED_PLANTS` | Water the houseplants | Next | home, **every 3 days after completion**; due T-1, done today, so due T+3 | Week |
| `NV_SEED_BILL` | Pay the water bill | Next | computer, **every month**, fixed, from T+4, reminder 09:00 | Week |
| `NV_SEED_QUOTE` | Quote from the kitchen fitter | Waiting | kitchen, due T+3 | Week |
| `NV_SEED_PARCEL` | Parcel from the garden centre | Waiting | | |
| `NV_SEED_COUSINS` | Replies from the cousins about the date | Waiting | reunion | |
| `NV_SEED_SOURDOUGH` | Learn to bake sourdough | Someday | | |
| `NV_SEED_LIGHTHOUSE` | Visit the lighthouse museum | Someday | | |
| `NV_SEED_BIRDBOX` | Build a bird box | Someday | | |
| `NV_SEED_BEDS` | Plan the spring vegetable beds | Next | home, deferred to T+10 | |
| `NV_SEED_PASSPORT` | Renew the passport | Next | computer, deferred to T+3, due T+5 | Week, dimmed: deferred |
| `NV_SEED_BOOKS` | Return the library books | Next | errands, **done** | |
| `NV_SEED_GUTTERS` | Clear the leaves from the gutters | Next | home, **done** | |
| `NV_SEED_DATE` | Choose a date for the reunion | Next | computer, reunion, **done** | |

So the Today view has 2 overdue rows, 3 for today and 9 in the next
seven days (one of them deferred, so dimmed), and its count is 5. Open items: Inbox 4, Next 16, Waiting
3, Someday 3. Completion history has 4 rows (three items done for
good, one occurrence of the plants). The change log has 42 changes,
all from the run's token.

Journeys that count rows by the Today view's rules, or any rule that
items of their own could also meet, count the seed's rows only:
`upper(Id) IN (SELECT upper(value) FROM json_each(?))` with
`"$(nv_seed_ids_json)"` as the parameter.

## Rules for changing it

- Invented content only, never anything from the owner's lists.
- Write through the API only (`_nv_seed`, `_nv_seed_item`), never into
  the database: the point is that every row is one the app made.
- Keep every date relative to T, and keep at least one row in each of
  the Today view's groups.
- Update `NV_SEED_EXPECTED_WRITES` and `_nv_seed_check` with the data,
  and this table. Journeys that count rows depend on it.
- Labels are part of the idempotency keys: renaming one makes a
  same-day rerun write that item again. Labels stay unique.
