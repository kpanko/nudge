#!/usr/bin/env bash
#
# Seeds the look-around host with the verify skill's invented data
# (seed.sh, listed in seed-data.md). Run by that host, which passes
# where to write in NUDGE_LOOK_* variables; not meant to be run by
# hand. Start the host with:
#
#     dotnet run --project tests/Nudge.Web.UiTests
#
# See SKILL.md, "Looking around".

# shellcheck source=lib.sh
. "$(dirname "${BASH_SOURCE[0]}")/lib.sh" || exit 1
nv_look_seed
