# Todoist reference

How Todoist's web app behaves, observed on 2026-12-05 (a Saturday) in
the owner's account, to settle UX questions without asking the owner.
Only behaviour is recorded here, never task content.

The owner's standing rule: when a UX question comes up, do what
Todoist does unless VISION.md or an earlier decision says otherwise,
record the call in DECISIONS.md, and move on. Todoist is a reference
for polish, not a template: Nudge's own concepts (lists, contexts,
defer, Organize) have no Todoist twin and are decided on their merits.

## Quick add: date words

- A date phrase at the end of the title is read: "Plan for Monday"
  saves "Plan for", due Monday. The words are highlighted and a date
  chip appears under the box.
- Numbers before the phrase stay in the title: "pay 3.5 friday" keeps
  "pay 3.5", due Friday.
- "next friday" is read, as the Friday of next week: typed on a
  Saturday (Dec 5) it gave Dec 18, not Dec 11.
- Only one date phrase is taken. "tomorrow Call mom every week" read
  "every week" (the end) and left "tomorrow" in the title.
- Backspace just deletes a character: once the phrase no longer
  matches ("Monda") the highlight and chip go away. There is no
  "first backspace dismisses" step. A phrase is dismissed by clicking
  the highlight or the chip's X.
- Quick add opened from Today defaults the date to Today.

## Rows

- A round check circle, coloured by priority. Title, then an optional
  one-line description, then one quiet line of facts: date (red when
  late, with a repeat icon), time, comment count, labels; the project
  sits at the right of that line.
- On hover the row shows icon buttons: Edit, Date, Comment, More.
  Clicking the title opens the task editor.

## Date picker (row button and editor share it)

- A text box at the top holding the current date in words (for a
  repeating item, "every day starting on <date>"), selected so typing replaces it.
- Choices, each with its day on the right: Today (Sat), Tomorrow
  (Sun), Next week (Mon Dec 7), Next weekend (Sat Dec 12, because
  today was already a weekend day), Postpone (repeating items only:
  shown with today's date), No Date (shown on a repeating item too).
- A month calendar below, then a Time button.
- Escape closes it with no change.

## Scheduler in detail (2026-12-09)

The owner's Todoist session in the built-in browser had expired (it
showed the login page), so this comes from Todoist's own help page,
"Schedule a date and time for your Todoist tasks" (read 2026-12-09),
with general knowledge marked as such. Look again once the owner signs
in.

- Typed words: the box at the top takes natural language; Enter
  schedules it. "no date" (or "no due date") typed there removes the
  date. Words it reads include: today / tod, tomorrow / tom, a
  weekday (the next one to occur), "next friday" (the one in the
  following week), next week (Monday by default), this weekend (the
  coming Saturday), next month (same day a month on), "in 5 days",
  "in 3 weeks", "jan 27" or "27 jan", numeric dates such as 27/1 or
  2023-01-27, "end of month", "next year" (Jan 1), and times with a
  date ("tomorrow at 16:00", "Fri 7pm").
- The calendar: pick a day by clicking it; it scrolls through the
  months. From general knowledge: today is marked in the accent
  colour, the chosen day is filled, days before today are dimmed but
  still choosable, and weeks start on the day set in the owner's
  settings.
- Time: a Time button opens a small form with a time field, then
  Save (and Cancel). The help page says it does not read military
  time without a colon: "1300" fails, "13:00" works. From general
  knowledge: the field offers a list of times in 15-minute steps
  and takes typed times such as "9am", plus a duration and a time
  zone, which Nudge has no use for.
- Colours of a date in a list: red overdue, green today, brown
  tomorrow, purple within 7 days, none after.
- Keyboard (general knowledge, not checked): the typed box has the
  focus when the scheduler opens, Enter applies it, Escape closes it.
- Phone (general knowledge, not checked): the same scheduler as a
  sheet from the bottom: the typed box, the quick choices, a month
  calendar, and Time and Repeat buttons.

## Today view

- "Overdue" section first, with a Reschedule action in its header,
  then a "Dec 5 · Today · Saturday" section.
- Within a day, items with a time come first in time order, then
  items without a time.
- The sidebar shows counts on both Inbox and Today; Today's counts
  overdue plus today. Counts update as tasks change.

## Task editor

- Opens as a large dialog over the list (the URL becomes
  `/app/task/<slug>`); Escape closes it and the list is where it was.
- Header: the project as a breadcrumb, up and down arrows to step to
  the previous or next task in the list, More, Close.
- Left: check circle, title, description, "Add sub-task", comments.
- Right column, one line each: Project, Date (with repeat icon and a
  clear X), Deadline, Priority, Labels, Reminders, Location. Each opens
  its own small picker; empty ones show a "+".

## Navigation (observed 2026-12-06, a Sunday)

- The sidebar's top: an account menu (the owner's name) and a
  sidebar toggle. The account menu holds Settings, Reporting (the
  activity log), Print, What's new, Sync, Log out, and the version.
- Below it: Add task, Search, Inbox, Today, Upcoming, Filters &
  Labels, Reporting, then Favorites and the projects, each with a
  count.
- The web app opened at `/app/today`.
- At phone width (375 px) the web app has no bottom bar: the sidebar
  is hidden behind a toggle at the top left and slides over the page.
  The bottom bar (Today, Upcoming, Search, Browse) is Todoist's
  native phone app, from general knowledge, not observed here.
- The account menu lists keyboard shortcuts beside its items:
  `O` then `S` for Settings, `G` then `A` for Reporting.

## Project page (observed 2026-12-06)

- Header: a breadcrumb of the parent projects, then Share, Display,
  Comments and a More menu. The project's name, then "Add a
  description".
- Rows do not name the project. Projects inside it are not listed on
  the page (only in the sidebar).
- "Add task" at the end of the list opens an inline editor that adds
  to this project; "Add section" below it.

## Project options (observed 2026-12-07)

- The project page's "Project options" menu has Edit, Add to
  favorites, Add section, Copy link, Archive and Delete, among
  others.
- Edit opens a modal dialog, "Edit": Name (with a 120 character
  counter), Description, Parent project (a combobox; this is how a
  project is nested or moved), Access and Layout; Cancel and Save.
- Delete asks "Delete project?": the project and all its tasks will
  be permanently deleted, and this cannot be undone. It names the
  project and lists the sub-projects deleted with it. Cancel and
  Delete.

## Search (observed 2026-12-07, a Monday)

- Search is the first item in the sidebar, above Inbox. It opens a
  box over the page, "Search or type a command…", with `Ctrl K`
  shown beside it; the page behind stays as it was.
- With nothing typed it lists "Recently viewed" (tasks and views)
  and "Navigation" commands (Go to home, Inbox, Today and so on,
  each with a `G` then letter shortcut).
- Results come as you type, with no Enter: a "Projects" group
  (matching project names) above a "Tasks" group. Matching is by
  part of a word and ignores case: "clean" found "Clean windows".
  The matched part is bold. A task result has its check circle and
  the project at the right; the first result is the active one.
- Completed tasks are not in the results: a "Search completed
  tasks" line below the groups looks for them on request.
- A query with no matches shows no message, only that line.
- Escape closes the box and leaves the page as it was.
- Not observed: whether a description alone makes a task match
  (no harmless query could show it), how results are ordered, and
  how many are shown.

## Keyboard shortcuts (observed 2026-12-07, a Monday)

`?` opens a "Keyboard Shortcuts" dialog listing them all. The ones
Nudge has an equivalent for:

- `Q` add task (opens the quick-add dialog); `Ctrl K` Quick Find.
  There is no `/` for search: `/` only picks a section inside quick
  add, and `G` then `/` opens a section.
- Up or `K`, Down or `J` "move focus" between tasks. With nothing
  focused, Down or `J` takes the first task. The ends wrap: Up from
  the first task goes to the "Add task" button below the last task,
  and Down from there to the first task.
- Enter opens the task view; `E` completes the focused task; `T`
  opens the date picker (as the row's date button does) with the
  focus in its "Type a date" box; Escape closes it with no change.
- `?` shows the list; Esc dismisses or cancels.

Others, with no Nudge equivalent yet: `Z` or `Ctrl Z` undo; `M`
the sidebar; `X` select, with `Shift` and the arrows to extend and
`Ctrl A` for all; `Shift T` remove date; `D` and `Shift D`
deadline; `Y` priority; `L` labels; `V` move to; `C` comment;
`Ctrl E` edit; `.` more actions; `Shift Delete` delete; `A` and
`Shift A` add a task at the bottom or top of the list; `G` then a
letter to go to a view (`I` Inbox, `T` Today, `U` Upcoming, `V`
Filters & Labels, `A` reporting, `P` a project, `L` a label);
`O` then a letter to open settings, notifications and the like;
`Shift Space` to pick up a task and move it with the arrows.

## Not observed

Completing, undoing and moving tasks were not tried, to leave the
owner's data alone. From general knowledge: completing shows a toast
"1 task completed" with Undo, and a moved task leaves the list at
once.
