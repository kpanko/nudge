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

## Keyboard shortcuts (not observed)

Todoist's shortcuts were not looked at: on 2026-12-07 no browser
signed in to Todoist was at hand, and its help site was out of the
cloud session's reach. From general knowledge, to be checked: `q`
quick add, `/` search (`Ctrl K` is observed beside Search, above),
Up and Down (or `j` and `k`) to move between tasks, `e` complete,
`t` schedule, Enter open, `?` the list of shortcuts, `G` then a
letter to go to a view (observed in the account menu and search,
above).

## Not observed

Completing, undoing and moving tasks were not tried, to leave the
owner's data alone. From general knowledge: completing shows a toast
"1 task completed" with Undo, and a moved task leaves the list at
once.
