# shellcheck shell=bash
#
# The invented data that /verify drives on: 29 items, 5 projects and
# 4 contexts, written by nv_seed through the app's own REST API, right
# after the doctor. Sourced by lib.sh; see SKILL.md, "Seed", and
# seed-data.md for what it holds.
#
# Every write goes through the API, so it is checked, logged in the
# change log and stored as the app stores it today, whatever the
# schema. Every date is counted from the owner's today in the app's
# zone, so the Today view has overdue rows, rows for today and rows
# for the next seven days whatever day it runs.

NV_SEED_KEY=nudge-seed

# The owner's today in NV_TIME_ZONE, as YYYY-MM-DD.
_nv_zone_today() {
    case "$NV_TIME_ZONE" in
        Etc/UTC | UTC | Etc/GMT | GMT)
            date -u +%F
            return
            ;;
    esac
    if [ -e "/usr/share/zoneinfo/$NV_TIME_ZONE" ]; then
        TZ=":$NV_TIME_ZONE" date +%F
        return
    fi
    # Windows has no zoneinfo files; .NET in PowerShell 7 reads IANA.
    if command -v pwsh > /dev/null 2>&1; then
        NV_ZONE=$NV_TIME_ZONE pwsh -NoProfile -NonInteractive -Command '
            [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId(
                [DateTime]::UtcNow, $env:NV_ZONE).ToString("yyyy-MM-dd")' \
            | tr -d '\r'
        return
    fi
    return 1
}

# _nv_day N: the seed's today plus N days (N may be negative). By
# whole days from noon UTC, so no clock change can skip or repeat one.
_nv_day() {
    date -u -d "@$((NV_SEED_NOON + $1 * 86400))" +%F
}

# _nv_byday N: the RRULE weekday (MO to SU) of the seed's today plus N.
_nv_byday() {
    local days=(MO TU WE TH FR SA SU) n
    n=$(date -u -d "@$((NV_SEED_NOON + $1 * 86400))" +%u)
    printf '%s\n' "${days[n - 1]}"
}

# _nv_seed LABEL STATUS METHOD PATH [JSON]: one write. It carries an
# Idempotency-Key made of the seed's day and the label, so that a seed
# cut short and run again on the same day is answered from the app's
# records instead of being carried out twice.
_nv_seed() {
    local label=$1 want=$2
    NV_HEADERS=(-H "Idempotency-Key: $NV_SEED_KEY-$NV_SEED_TODAY-$label")
    nv_api "seed-$label" "$3" "$4" "${5-}"
    if [ "$NV_STATUS" = "$want" ]; then
        NV_SEED_WRITES=$((NV_SEED_WRITES + 1))
        return 0
    fi
    _nv_record FAIL "seed: $label" "$want" "$NV_STATUS"
    NV_SEED_FAILED=1
    return 1
}

# _nv_seed_new VAR LABEL PATH JSON: creates one thing and keeps its id
# in VAR. If that fails, VAR holds a marker that makes every later
# write using it fail instead of going somewhere else.
_nv_seed_new() {
    if _nv_seed "$2" 201 POST "$3" "$4"; then
        nv_capture "$1" data.id && return 0
    else
        printf -v "$1" 'NV-CAPTURE-FAILED-%s' "$1"
    fi
    NV_SEED_FAILED=1
    return 1
}

# _nv_seed_item VAR LABEL JSON-FIELDS: an item, from the fields that
# follow its title.
_nv_seed_item() {
    _nv_seed_new "$1" "$2" /api/items "{$3}" || return 1
    NV_SEED_IDS+=("${!1}")
}

# The seeded items' ids as a JSON array, for SQL that must count the
# seed's rows only: ... WHERE upper(Id) IN
# (SELECT upper(value) FROM json_each(?)) with this as the parameter.
nv_seed_ids_json() {
    local ids
    ids=$(printf '"%s",' "${NV_SEED_IDS[@]}")
    printf '[%s]\n' "${ids%,}"
}

# The data. Everything here is invented. Item ids are kept in
# NV_SEED_* so that journeys can act on them.
_nv_seed_data() {
    local t=$NV_SEED_TODAY
    local home computer errands phone
    local shed reunion paint kitchen tiles

    _nv_seed_new home context-home /api/contexts '{"name":"home"}'
    _nv_seed_new computer context-computer /api/contexts \
        '{"name":"computer"}'
    _nv_seed_new errands context-errands /api/contexts \
        '{"name":"errands"}'
    _nv_seed_new phone context-phone /api/contexts '{"name":"phone"}'

    _nv_seed_new shed project-shed /api/projects \
        '{"name":"Repaint the garden shed"}'
    _nv_seed_new reunion project-reunion /api/projects \
        '{"name":"Plan the family reunion"}'
    _nv_seed_new paint project-paint /api/projects \
        '{"name":"Learn watercolour painting"}'
    _nv_seed_new kitchen project-kitchen /api/projects \
        '{"name":"Kitchen refresh"}'
    _nv_seed_new tiles project-tiles /api/projects \
        "{\"name\":\"Choose the splashback tiles\",
          \"parentId\":\"$kitchen\"}"

    # Inbox.
    _nv_seed_item NV_SEED_LIBRARY inbox-library \
        '"title":"Look up the library holiday opening hours"'
    _nv_seed_item NV_SEED_HERBS inbox-herbs \
        '"title":"Idea: grow herbs on the balcony"'
    _nv_seed_item NV_SEED_NEWSLETTER inbox-newsletter \
        "\"title\":\"Reply to the residents' newsletter\",
         \"due\":{\"date\":\"$t\"}"
    _nv_seed_item NV_SEED_KETTLE inbox-kettle \
        '"title":"Receipt for the new kettle",
         "notes":"Keep it for the two-year warranty."'

    # Next actions, by context and project.
    _nv_seed_item NV_SEED_TAP next-tap \
        "\"title\":\"Fix the dripping bathroom tap\",
         \"list\":\"nextAction\",\"priority\":\"high\",
         \"due\":{\"date\":\"$(_nv_day -3)\"},
         \"contextIds\":[\"$home\"]"
    _nv_seed_item NV_SEED_VENUE next-venue \
        "\"title\":\"Call the venue about the reunion date\",
         \"list\":\"nextAction\",\"projectId\":\"$reunion\",
         \"due\":{\"date\":\"$(_nv_day -1)\",\"time\":\"14:30\"},
         \"contextIds\":[\"$phone\"],
         \"reminders\":[{\"offsetMinutes\":-30}]"
    _nv_seed_item NV_SEED_SAMPLES next-samples \
        "\"title\":\"Order paint samples\",
         \"list\":\"nextAction\",\"projectId\":\"$shed\",
         \"due\":{\"date\":\"$t\",\"time\":\"10:00\"},
         \"contextIds\":[\"$computer\"]"
    _nv_seed_item NV_SEED_CLEANING next-cleaning \
        "\"title\":\"Pick up the dry cleaning\",
         \"list\":\"nextAction\",\"due\":{\"date\":\"$t\"},
         \"contextIds\":[\"$errands\"]"
    _nv_seed_item NV_SEED_DENTIST next-dentist \
        "\"title\":\"Book a dentist check-up\",
         \"list\":\"nextAction\",\"priority\":\"medium\",
         \"due\":{\"date\":\"$(_nv_day 1)\"},
         \"contextIds\":[\"$phone\",\"$computer\"],
         \"reminders\":[{\"offsetMinutes\":540}]"
    _nv_seed_item NV_SEED_SANDPAPER next-sandpaper \
        "\"title\":\"Buy sandpaper and brushes\",
         \"list\":\"nextAction\",\"projectId\":\"$shed\",
         \"due\":{\"date\":\"$(_nv_day 2)\"},
         \"contextIds\":[\"$errands\"],
         \"reminders\":[{\"at\":\"$(_nv_day 2)T12:00:00Z\"}]"
    _nv_seed_item NV_SEED_INVITATION next-invitation \
        "\"title\":\"Draft the reunion invitation\",
         \"list\":\"nextAction\",\"projectId\":\"$reunion\",
         \"due\":{\"date\":\"$(_nv_day 5)\"},
         \"contextIds\":[\"$computer\"]"
    _nv_seed_item NV_SEED_TILES next-tiles \
        "\"title\":\"Compare splashback tile samples\",
         \"list\":\"nextAction\",\"projectId\":\"$tiles\",
         \"due\":{\"date\":\"$(_nv_day 6)\"},
         \"contextIds\":[\"$errands\"]"
    _nv_seed_item NV_SEED_WINDOW next-window \
        "\"title\":\"Measure the kitchen window\",
         \"list\":\"nextAction\",\"projectId\":\"$kitchen\",
         \"contextIds\":[\"$home\"]"
    _nv_seed_item NV_SEED_LEMONS next-lemons \
        "\"title\":\"Sketch a bowl of lemons\",
         \"list\":\"nextAction\",\"priority\":\"low\",
         \"projectId\":\"$paint\",\"contextIds\":[\"$home\"]"
    _nv_seed_item NV_SEED_GREENS next-greens \
        "\"title\":\"Read the chapter on mixing greens\",
         \"list\":\"nextAction\",\"projectId\":\"$paint\""

    # Repeating: a fixed weekly one, one after completion, a monthly
    # one.
    _nv_seed_item NV_SEED_RECYCLING repeat-recycling \
        "\"title\":\"Put the recycling out\",
         \"list\":\"nextAction\",\"due\":{\"date\":\"$(_nv_day 1)\"},
         \"repeat\":{\"rule\":\"FREQ=WEEKLY;BYDAY=$(_nv_byday 1)\",
                    \"mode\":\"fixedSchedule\"},
         \"contextIds\":[\"$home\"],
         \"reminders\":[{\"offsetMinutes\":420}]"
    _nv_seed_item NV_SEED_PLANTS repeat-plants \
        "\"title\":\"Water the houseplants\",
         \"list\":\"nextAction\",\"due\":{\"date\":\"$(_nv_day -1)\"},
         \"repeat\":{\"rule\":\"FREQ=DAILY;INTERVAL=3\",
                    \"mode\":\"afterCompletion\"},
         \"contextIds\":[\"$home\"]"
    _nv_seed_item NV_SEED_BILL repeat-bill \
        "\"title\":\"Pay the water bill\",
         \"list\":\"nextAction\",\"due\":{\"date\":\"$(_nv_day 4)\"},
         \"repeat\":{\"rule\":\"FREQ=MONTHLY\",
                    \"mode\":\"fixedSchedule\"},
         \"contextIds\":[\"$computer\"],
         \"reminders\":[{\"offsetMinutes\":540}]"

    # Waiting for.
    _nv_seed_item NV_SEED_QUOTE waiting-quote \
        "\"title\":\"Quote from the kitchen fitter\",
         \"list\":\"waitingFor\",\"projectId\":\"$kitchen\",
         \"due\":{\"date\":\"$(_nv_day 3)\"}"
    _nv_seed_item NV_SEED_PARCEL waiting-parcel \
        '"title":"Parcel from the garden centre","list":"waitingFor"'
    _nv_seed_item NV_SEED_COUSINS waiting-cousins \
        "\"title\":\"Replies from the cousins about the date\",
         \"list\":\"waitingFor\",\"projectId\":\"$reunion\""

    # Someday/maybe.
    _nv_seed_item NV_SEED_SOURDOUGH someday-sourdough \
        '"title":"Learn to bake sourdough","list":"someday"'
    _nv_seed_item NV_SEED_LIGHTHOUSE someday-lighthouse \
        '"title":"Visit the lighthouse museum","list":"someday"'
    _nv_seed_item NV_SEED_BIRDBOX someday-birdbox \
        '"title":"Build a bird box","list":"someday"'

    # Deferred: hidden from the action lists until their day. The
    # passport is due within the week but deferred past today, so the
    # Today view shows it dimmed in Next seven days, with no complete
    # button.
    _nv_seed_item NV_SEED_BEDS deferred-beds \
        "\"title\":\"Plan the spring vegetable beds\",
         \"list\":\"nextAction\",\"deferUntil\":\"$(_nv_day 10)\",
         \"contextIds\":[\"$home\"]"
    _nv_seed_item NV_SEED_PASSPORT deferred-passport \
        "\"title\":\"Renew the passport\",
         \"list\":\"nextAction\",\"deferUntil\":\"$(_nv_day 3)\",
         \"due\":{\"date\":\"$(_nv_day 5)\"},
         \"contextIds\":[\"$computer\"]"

    # Done, so that completion history and the change log have them.
    _nv_seed_item NV_SEED_BOOKS done-books \
        "\"title\":\"Return the library books\",
         \"list\":\"nextAction\",\"contextIds\":[\"$errands\"]"
    _nv_seed done-books-complete 200 POST \
        "/api/items/$NV_SEED_BOOKS/complete"
    _nv_seed_item NV_SEED_GUTTERS done-gutters \
        "\"title\":\"Clear the leaves from the gutters\",
         \"list\":\"nextAction\",\"contextIds\":[\"$home\"]"
    _nv_seed done-gutters-complete 200 POST \
        "/api/items/$NV_SEED_GUTTERS/complete"
    _nv_seed_item NV_SEED_DATE done-date \
        "\"title\":\"Choose a date for the reunion\",
         \"list\":\"nextAction\",\"projectId\":\"$reunion\",
         \"contextIds\":[\"$computer\"]"
    _nv_seed done-date-complete 200 POST \
        "/api/items/$NV_SEED_DATE/complete"
    # One occurrence of the plants, due yesterday, done today: the next
    # is three days from today in the app's own zone.
    _nv_seed repeat-plants-complete 200 POST \
        "/api/items/$NV_SEED_PLANTS/complete" \
        "{\"occurrence\":\"$(_nv_day -1)\"}"
    NV_SEED_PLANTS_NEXT=$(nv_get data.due.date)
}

# The writes above, counted: 4 contexts, 5 projects, 29 items, 4
# completions.
NV_SEED_EXPECTED_WRITES=42

# What the data must come to, read back from the scratch database.
_nv_seed_check() {
    nv_expect "seed: every write answered" 0 "${NV_SEED_FAILED:-0}"
    nv_expect "seed: the app's today is the seed's (plants, 3 days on)" \
        "$(_nv_day 3)" "$NV_SEED_PLANTS_NEXT"
    nv_sql seed-lists "SELECT State, count(*) FROM Items
        WHERE DeletedAt IS NULL AND CompletedAt IS NULL
        GROUP BY State ORDER BY State"
    nv_expect "seed: open items by list" \
        "Inbox|4 NextAction|16 Someday|3 WaitingFor|3" \
        "$(printf '%s' "$NV_ROWS" | tr '\n' ' ')"
    nv_sql seed-done "SELECT count(*) FROM Items
        WHERE CompletedAt IS NOT NULL"
    nv_expect "seed: items done for good" 3 "$NV_ROWS"
    nv_sql seed-completions "SELECT count(*) FROM Completions"
    nv_expect "seed: completion history" 4 "$NV_ROWS"
    nv_sql seed-repeating "SELECT count(*) FROM Items
        WHERE RecurrenceRule IS NOT NULL"
    nv_expect "seed: repeating items" 3 "$NV_ROWS"
    nv_sql seed-two-contexts "SELECT count(*) FROM (SELECT ItemId
        FROM ItemContexts GROUP BY ItemId HAVING count(*) = 2)"
    nv_expect "seed: one item under two contexts" 1 "$NV_ROWS"
    nv_sql seed-shape "SELECT (SELECT count(*) FROM Projects),
        (SELECT count(*) FROM Projects WHERE ParentId IS NOT NULL),
        (SELECT count(*) FROM Contexts), (SELECT count(*) FROM Reminders)"
    nv_expect "seed: projects, nested, contexts, reminders" \
        "5|1|4|5" "$NV_ROWS"
    nv_sql seed-changes "SELECT count(*) FROM Changes"
    nv_expect "seed: one change per write" \
        "$NV_SEED_EXPECTED_WRITES" "$NV_ROWS"
}

# nv_seed: fills the scratch instance with the invented data. Only
# after nv_launch and a doctor that passed, on an empty database; on
# one this seed filled before it writes nothing. Records FAIL on any
# refusal or failed write.
nv_seed() {
    if [ "${NV_STOPPED:-1}" != 0 ] || [ "${NV_DOCTOR_PASSED:-0}" != 1 ]
    then
        _nv_die "seed: run nv_launch and a passing nv_doctor first"
        # With no launched run there is no evidence to record it in.
        if [ "${NV_STOPPED:-1}" = 0 ]; then
            _nv_record FAIL "seed: after a doctor that passed" passed \
                not-passed
        fi
        return 1
    fi
    if ! _nv_guard_connection "$NV_CONNECTION" \
        || ! [[ $NV_BASE =~ ^http://127\.0\.0\.1:[0-9]+$ ]]; then
        _nv_record FAIL "seed: target is this run's scratch app" ok refused
        return 1
    fi
    _nv_seed_run
}

# The seed itself, once the caller has proved where it writes: nv_seed
# for a launched run, nv_look_seed for the look-around host.
_nv_seed_run() {
    NV_SEED_TODAY=$(_nv_zone_today)
    if ! [[ $NV_SEED_TODAY =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]]; then
        _nv_record FAIL "seed: today in $NV_TIME_ZONE" a-date \
            "${NV_SEED_TODAY:-unknown}"
        return 1
    fi
    NV_SEED_NOON=$(date -u -d "$NV_SEED_TODAY 12:00" +%s)

    local data today any changes before
    nv_sql seed-before "SELECT (SELECT count(*) FROM Items)
        + (SELECT count(*) FROM Projects) + (SELECT count(*) FROM Contexts)"
    data=$NV_ROWS
    nv_sql seed-before-changes "SELECT count(*) FROM Changes"
    changes=$NV_ROWS
    nv_sql seed-before-today "SELECT count(*) FROM IdempotencyRecords
        WHERE Key LIKE ?" "$NV_SEED_KEY-$NV_SEED_TODAY-%"
    today=$NV_ROWS
    nv_sql seed-before-any "SELECT count(*) FROM IdempotencyRecords
        WHERE Key LIKE ?" "$NV_SEED_KEY-%"
    any=$NV_ROWS
    if ! [[ "$data$today$any$changes" =~ ^[0-9]+$ ]]; then
        _nv_record FAIL "seed: read the database first" counts \
            "$data/$today/$any/$changes"
        return 1
    fi
    # Every seed write made one change and kept one record, so a
    # database that holds a change more than today's records has been
    # written by something else: refused before any write.
    if [ "$today" != 0 ] && [ "$changes" != "$today" ]; then
        _nv_record FAIL "seed: database holds only the seed's changes" \
            "$today" "$changes"
        return 1
    fi
    if [ "$data" != 0 ] && [ "$today" = 0 ]; then
        if [ "$any" != 0 ]; then
            # Only a second nv_seed in a run that crossed midnight gets
            # here. Journeys count from the day the data was made.
            _nv_record UNVERIFIED "seed: already seeded on another day" \
                - "nothing sent; dates count from ${NV_SEED_DONE_DAY:-?}"
            NV_SEED_TODAY=${NV_SEED_DONE_DAY:-$NV_SEED_TODAY}
            NV_SEED_NOON=$(date -u -d "$NV_SEED_TODAY 12:00" +%s)
            return 0
        fi
        _nv_record FAIL "seed: database is empty" 0 "$data rows"
        return 1
    fi

    NV_SEED_WRITES=0
    NV_SEED_FAILED=0
    NV_SEED_IDS=()
    before=$(grep -c '^FAIL' "$NV_EVIDENCE/results.tsv")
    _nv_seed_data
    if [ "$data" = 0 ]; then
        _nv_seed_check
    else
        # A second seed the same day: every write was answered from the
        # records, so nothing may have been added.
        nv_sql seed-again "SELECT count(*) FROM Changes"
        nv_expect "seed: the database holds one seed, whole" \
            "$NV_SEED_EXPECTED_WRITES" "$NV_ROWS"
    fi
    # A check that failed fails the seed, and so the launch line.
    if [ "$(grep -c '^FAIL' "$NV_EVIDENCE/results.tsv")" != "$before" ]; then
        NV_SEED_FAILED=1
    fi
    [ "$NV_SEED_FAILED" = 0 ] || return 1
    NV_SEED_DONE_DAY=$NV_SEED_TODAY
    printf 'verify: seeded %s writes for %s (%s)\n' \
        "$NV_SEED_WRITES" "$NV_SEED_TODAY" "$NV_TIME_ZONE"
}

# --- Look-around ------------------------------------------------------

# nv_look_seed: the same data, for the look-around host that
# `dotnet run --project tests/Nudge.Web.UiTests` starts (the browser
# tests' host, with its fake Google). That program runs look.sh, which
# calls this, with NUDGE_LOOK_BASE (the host's plain HTTP address on
# 127.0.0.1), NUDGE_LOOK_DIR (its folder: scratch/nudge.db is its
# database, evidence/ is for this), NUDGE_LOOK_TIME_ZONE (its zone),
# and NUDGE_LOOK_TOKEN and NUDGE_LOOK_TOKEN_NAME (a token it made in
# that database). Before any write it proves, as the doctor does, that
# the server reads that database: the token exists only there.
nv_look_seed() {
    local dir=${NUDGE_LOOK_DIR-}
    NV_BASE=${NUDGE_LOOK_BASE-}
    NV_TOKEN=${NUDGE_LOOK_TOKEN-}
    NV_TOKEN_NAME=${NUDGE_LOOK_TOKEN_NAME-}
    NV_TIME_ZONE=${NUDGE_LOOK_TIME_ZONE-}
    unset NUDGE_LOOK_TOKEN
    if ! [[ $NV_BASE =~ ^http://127\.0\.0\.1:[0-9]+$ ]] \
        || [ -z "$NV_TOKEN" ] || [ -z "$NV_TOKEN_NAME" ] \
        || [ -z "$NV_TIME_ZONE" ] || [ -z "$dir" ]; then
        _nv_die "look: run by the look-around host, not by hand"
        return 1
    fi
    [ "$NV_OS" = windows ] && dir=$(cygpath -u "$dir")
    NV_SCRATCH=$dir/scratch
    NV_EVIDENCE=$dir/evidence
    NV_STEP=0
    NV_RECORD_FAILED=0
    if [ ! -f "$NV_SCRATCH/nudge.db" ] || ! mkdir "$NV_EVIDENCE"; then
        _nv_die "look: no database, or the evidence folder exists"
        return 1
    fi
    : > "$NV_EVIDENCE/results.tsv"
    _nv_find_python || return 1

    nv_sql look-application-id "PRAGMA application_id"
    nv_expect "look: the host's file is a Nudge database" \
        1314210887 "$NV_ROWS"
    nv_sql look-token-row \
        "SELECT count(*) FROM ApiTokens WHERE Name = ?" "$NV_TOKEN_NAME"
    nv_expect "look: the host's database holds its token" 1 "$NV_ROWS"
    NV_ANON=1 nv_api look-no-token GET /api/contexts
    nv_expect "look: API refuses a request with no token" 401 "$NV_STATUS"
    nv_api look-with-token GET /api/contexts
    nv_expect "look: server accepts the host's token" 200 "$NV_STATUS"
    if grep -q '^FAIL' "$NV_EVIDENCE/results.tsv" \
        || [ "$NV_RECORD_FAILED" = 1 ]; then
        _nv_die "look: the host is not the one that made the token"
        return 1
    fi
    _nv_seed_run
}
