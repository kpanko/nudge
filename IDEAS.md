# Ideas

Ideas for Nudge that are not planned work yet. Nothing here is
decided.

**Adding one:** a few lines under a new number: the problem, the
change, and what is still open.

**Using it:** one idea per session. Settle its open questions, put
the decision in `DECISIONS.md`, build it, then delete the idea from
this file. Delete ideas that turn out not to be worth it too.

The first five come from a conversation on 2026-12-24 about Nudge
learning two things it does not know: what matters more than what,
and how long things take. The rule for all of them is to learn from
what the owner already does, and hardly ever ask.

**What is already there:** the change log records every create, edit,
move, completion and delete, with the time, the source and the
values before and after, and is never pruned. `Completions` holds
when each occurrence was due and done. So ideas 2 to 4 start with
reading data Nudge already has, not with a new log.

## 1. A shopping trip is one task, not ten

**Problem:** Each grocery item is a task. One trip completes five to
ten of them at once, which looks like a very productive day. They
also show under Next. Any count or ranking below would be wrong
because of this, so it comes first.

**Change:** A project can be marked as a checklist. Its items can be
added and ticked as now, but stay out of Next and out of every count.
The trip is an ordinary task, and that is what counts as done.

**Open:**
- Is the trip a task the owner adds, or does Nudge offer one when the
  checklist has items on it?
- Later, perhaps: suggest items that are bought at a regular
  interval.

## 2. Learn priorities from what gets put off

**Problem:** With a long list and little urgency, it is hard to know
what to pick first. Rating every task by hand is tedious, and ratings
say less than choices do.

**Change:** Read choices from the change log. When two tasks are due
the same day and one is done while the other is moved, that is one
vote for the first. Start with something smaller: a read-only list of
the tasks moved to a later day most often. A task moved five times
either does not matter or needs breaking down.

**Open:**
- Which moves count? The source tells the web from an API token, but
  a move the owner confirmed in planning-agent looks the same as one
  it made by itself.
- An easy task done first is not always the more important one.

## 3. Learn how long things take

**Problem:** Nudge does not know how long tasks really take, so a
day's plan is a guess.

**Change:** `Duration` already holds the guess. Compare it with the
real time, and once there is enough data, correct new guesses by the
usual factor (for example, "takes 1.5 times the guess").

**Open:**
- Nothing records when a task was started. The time since the last
  completion is free but rough; a Start button is exact but one more
  thing to press.
- A completion is stamped when the server gets it. One made on the
  phone with no signal gets the time it was sent, not the time it was
  done. The phone would have to send its own time.

## 4. Score the plan, not the amount done

**Problem:** Counting finished tasks rewards cramming more in. The
trap is wanting to do too many things.

**Change:** Compare what was planned for the day with what got done
from that plan. Planned five and did three: suggest four tomorrow.
Did all four: try five. The aim is a list that can be finished, and
learning what a real day holds.

**Open:**
- What counts as the plan: everything due today, or a short list
  picked in the morning? Due dates are already logged, but they are
  not the same as a choice.
- Does a task added during the day count?

## 5. At most one question a day

**Problem:** Some things cannot be read from the log, but an app that
keeps asking gets ignored.

**Change:** One short question a day at most, only when the answer
would change something, and always easy to skip. A choice between two
tasks ("which of these first?") rather than a rating.

**Open:**
- Where does it show? Not as a reminder: those must stay for things
  that cannot be missed.
- Wait until 2 and 3 show what the log cannot answer.
