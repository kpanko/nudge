#!/usr/bin/env bash
# Moves the app's one machine and its volume to another Fly region:
#   scripts/move-region.sh <app> <from> <to>
# The old machine is stopped before its volume is copied, so nothing
# written is missed and two machines never write to the one backup.
# If a step fails before the new machine answers, the old one is
# started again. The old volume is always kept, as the way back.
set -euo pipefail

app=$1 from=$2 to=$3
url=${HEALTH_URL:-https://$app.fly.dev/healthz}
pause=${PAUSE:-5}
old="" new="" stopped="" done=""

machines() { flyctl machine list -a "$app" --json; }
volumes() { flyctl volumes list -a "$app" --json; }
fail() { echo "::error::$*"; exit 1; }

undo() {
    local code=$?
    if [ -n "$done" ] || [ -z "$stopped" ]; then
        exit "$code"
    fi
    set +e
    echo "Going back to the machine in $from."
    # By region, as a failed clone may not have given its id. The old
    # machine is started only when no new one is left to write.
    for id in $(machines | jq -r --arg r "$to" \
        '.[] | select(.region == $r) | .id'); do
        flyctl machine destroy "$id" -a "$app" --force
    done
    left=$(machines | jq --arg r "$to" \
        '[.[] | select(.region == $r)] | length')
    if [ "$left" != 0 ]; then
        fail "A machine may be left in $to: remove it, then" \
            "uncordon and start $old by hand."
    fi
    flyctl machine uncordon "$old" -a "$app"
    flyctl machine start "$old" -a "$app"
    echo "::error::The move failed; the machine in $from was started."
    exit 1
}
trap undo EXIT

list=$(machines)
[ "$(jq length <<<"$list")" = 1 ] || fail "Expected exactly one machine."
[ "$(jq -r '.[0].region' <<<"$list")" = "$from" ] \
    || fail "The machine is not in $from."
old=$(jq -r '.[0].id' <<<"$list")
volume=$(jq -r '.[0].config.mounts[0].volume // empty' <<<"$list")
path=$(jq -r '.[0].config.mounts[0].path // empty' <<<"$list")
[ -n "$volume" ] && [ -n "$path" ] || fail "The machine has no volume."

# Cordoned, so that a request does not start it again.
stopped=yes
flyctl machine cordon "$old" -a "$app"
flyctl machine stop "$old" -a "$app" --wait-timeout 60s
state=$(machines | jq -r --arg id "$old" '.[] | select(.id == $id) | .state')
[ "$state" = stopped ] || fail "The old machine is $state, not stopped."

copy=$(flyctl volumes fork "$volume" -a "$app" --region "$to" --json \
    | jq -r .id)
[ -n "$copy" ] && [ "$copy" != null ] || fail "The volume was not copied."
for _ in $(seq 60); do
    state=$(volumes | jq -r --arg id "$copy" \
        '.[] | select(.id == $id) | .state')
    [ "$state" = created ] && break
    sleep "$pause"
done
[ "$state" = created ] || fail "The new volume is $state, not ready."

# Waits for the health check.
flyctl machine clone "$old" -a "$app" --attach-volume "$copy:$path"
new=$(machines | jq -r --arg r "$to" '.[] | select(.region == $r) | .id')
[ -n "$new" ] || fail "There is no machine in $to."
flyctl machine uncordon "$new" -a "$app"

for _ in $(seq 24); do
    if curl -fsS --max-time 10 "$url"; then
        done=yes
        break
    fi
    sleep "$pause"
done
[ -n "$done" ] || fail "The site does not answer."
echo

flyctl machine destroy "$old" -a "$app"
echo "Moved to $to. The old volume $volume is kept in $from."
