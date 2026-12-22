#!/usr/bin/env bash
# Moves the app's one machine and its volume to another Fly region:
#   scripts/move-region.sh <app> <from> <to>
# The old machine is stopped before its volume is copied, so nothing
# written is missed and two machines never write to the one backup.
# If a step fails before the new machine passes its health check, the
# old one is started again. After that the new one may hold changes
# the old one lacks, so nothing is undone and a failure is left to be
# looked at by hand. The old volume is always kept.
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
    # Fly sends requests only to a machine that passes its checks, so
    # one that never did has taken no changes.
    if ! list=$(machines) || jq -e --arg r "$to" 'any(.[];
        .region == $r and any(.checks[]?; .status == "passing"))' \
        <<<"$list" > /dev/null; then
        echo "::error::A machine in $to may be in use. Nothing was undone."
        exit 1
    fi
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
    if flyctl machine uncordon "$old" -a "$app" \
        && flyctl machine start "$old" -a "$app"; then
        fail "The move failed; the machine in $from was started."
    fi
    fail "The move failed, and $old did not start:" \
        "uncordon and start it by hand."
}
trap undo EXIT

[ "$from" != "$to" ] || fail "The two regions are the same."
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

# Waits for the health check. From here the new machine is the live one.
flyctl machine clone "$old" -a "$app" --attach-volume "$copy:$path"
done=yes
new=$(machines | jq -r --arg r "$to" '.[] | select(.region == $r) | .id')
[ -n "$new" ] || fail "There is no machine in $to."
# In case the clone was made cordoned; the site check decides.
flyctl machine uncordon "$new" -a "$app" || true

answers=""
for _ in $(seq 24); do
    if curl -fsS --max-time 10 "$url"; then
        answers=yes
        break
    fi
    sleep "$pause"
done
[ -n "$answers" ] || fail "The site does not answer. Nothing was undone."
echo

flyctl machine destroy "$old" -a "$app"
echo "Moved to $to. The old volume $volume is kept in $from."
