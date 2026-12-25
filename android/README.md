# Nudge for Android

The phone app (milestone M5), native Kotlin with Jetpack Compose. It
is built in stages; this first one signs in to the server with an
API token, keeps a copy of the open items, projects and contexts,
syncs it in the background, and shows Today, Inbox and Next actions.
Reminders (exact alarms with Complete and Snooze) come next; see
MILESTONES.md M5 and DECISIONS.md, 2026-12-12 "The Android app ships
reminders first".

It is a standalone Gradle project, outside `Nudge.sln`. The server's
build and CI never see it; `.github/workflows/android.yml` builds and
tests it.

## How it syncs

`GET /api/sync` (DECISIONS.md, 2026-12-12 "Sync reads the change
log"): the first sync asks for everything, later ones send the
cursor of the last answer and get only what changed. The copy is kept
in the app's Room database (`nudge.db`, see "The phone's database"),
replaced whole in one transaction on each save so that a crash cannot
leave half of it. A sync runs
when the app opens, from the Sync button, and every hour in
the background while there is a network (WorkManager). Changing the
server or the token starts the copy over.

## Delivery log and Missed reminders

For every reminder the phone records when it set the alarm, when the
alarm went off, when the notification showed (or could not, with
notifications off), and how it was answered: completed, snoozed
until when, or swiped. Entries wait in the database and go to
`POST /api/deliveries` as soon as there is a network (DECISIONS.md,
2026-12-13 "The delivery log is bookkeeping, outside the change
log"). The web app's Missed reminders page says for each reminder
whether the phone showed it, and `/deliveries` lists the last 7
days. The Missed tab lists reminders that came due with no answer,
leaving out snoozed ones until they come back.

## Answering a reminder

Tapping a reminder's notification opens the item's editor; closing it
leaves the app on the page it last showed, the lists if it was not
running. A tap is not an answer: the notification stays up until it is
answered or its day has passed.

A reminder's notification has three buttons (DECISIONS.md,
2026-12-14 "Reschedule and custom snooze on the reminder"):

- **Complete**, as before.
- **Snooze** opens a sheet: 10 minutes, 1 hour, or until a time
  picked on the clock. Only that alarm moves; the item and its other
  reminders stay as they are.
- **Reschedule** opens a sheet: the next time it repeats (repeating
  items only, `POST /api/items/{id}/skip`), today (unless it is due
  today), tomorrow, a week later, next Monday, or a date picked on the calendar
  (`PUT /api/items/{id}/due`, at the item's due time). Either way the
  repeat rule is kept.

## Changes made on the phone

The box above the lists adds an item to the Inbox, with no date,
today or tomorrow. The phone picks the new item's id (the server
takes it in `POST /api/items`), so changes made to it before it
reaches the server can name it.

On a project's page (the Projects tab) the + button adds to that
project instead, as a next action. **Put on app icon**, in the menu
behind the page's gear, adds the project to the menu a long press on
the app icon opens (DECISIONS.md,
2026-12-22 "Projects on the phone's app icon"): tapping it opens the
project with the add sheet up and no date chosen, so a list such as
groceries takes a tap, the words and Done for each item. Up to four
projects fit.

**Microphone on home screen**, in the same menu, puts a button on the
home screen that adds to the project by voice (`VoiceActivity`;
DECISIONS.md, 2026-12-25 "Adding by voice"). It listens as soon as it
opens. Each thing said is one item, taken word for word (no dates or
#names), and it listens for the next until nothing is said. A
misheard one is taken back with its X. The words are recognized by
the phone's own speech service, which may need a connection; the
item itself waits in the queue as any other.

Tapping an item in Today, Inbox, Next or Missed opens the same
sheet as a reminder's Reschedule, with Complete at the top and
Edit at the bottom. The editor changes the title, notes, list,
project, contexts, due date, deadline, repeat rule and reminders, or
deletes the item. Saving queues one change per request (`PATCH
/api/items/{id}` for the fields, the contexts, due date, repeat and
reminders endpoints for the rest). A new repeat rule starts from the
due date. The rules the editor makes (the web app's choices, or every
so many days, weeks on chosen days, months or years) show their first
day at once; for any other rule the due date stands until the server
answers. A new reminder has an id the phone picked, so its alarm is
the same one before and after the server has it (for a due time in
whole seconds, the only kind the apps set). A rule waiting behind a
new date the server refuses is dropped with it, and listed too. Every
change made on the phone, from a notification or from the lists,
goes into one queue in the database (`pending_changes`), in the
order made (DECISIONS.md, 2026-12-19 "One change queue on the
phone, shown at once"):

- The lists and the alarms show it at once, signal or not. A
  completed item that does not repeat goes; a repeating one moves to
  the next date the server sent for that day in `nextOccurrences`
  (see the server's DECISIONS.md entry of 2026-12-19); a new due
  date replaces the old, and reminders relative to the due date
  follow it. When the phone does not know where a repeating item
  goes (offline for more than two weeks), it hides the item until
  the server answers.
- It is sent with an idempotency key as soon as there is a network,
  oldest first; one the server refuses for good is dropped, and
  listed at the top of the main screen with the server's reason
  (with a notification) until dismissed. Moving a repeating item
  names the occurrence it moves, as completing and skipping do, so
  a move made for an occurrence finished elsewhere meanwhile is
  refused rather than dragging the next one back.
- A sent change stays in the queue, still shown, until a sync that
  started after it is saved, so the item never flicks back to how it
  was. Showing it again on a copy that already has it changes
  nothing: completing and skipping name their occurrence.
- Once a day the sync asks for everything rather than what changed,
  so every repeating item's next dates are fresh.

## The phone's database

Everything the app keeps, apart from its settings, is in one Room
database, `nudge.db` (DECISIONS.md, 2026-12-15 "The phone keeps its
data in Room"): the synced copy, the alarms it set (firings), and the
changes and delivery log entries waiting for the server. Version 2
moved the completions and reschedules of version 1 into the one
change queue. Rows the app only loads and saves whole (an item, a firing)
keep their JSON in one column; the queues have a column per field.
Each version's schema is kept in `app/schemas/`, so a later version
can add a migration checked against it.

Versions before the database kept these in JSON files (`copy.json`,
`firings.json`, `completes.json`, `reschedules.json`,
`deliveries.json`). The first time the new version opens the
database it moves their contents in and deletes them, so nothing
waiting is lost in the update.

## Health page

The Health button shows whether this phone can be trusted with
reminders (DECISIONS.md, 2026-12-14 "The phone's Health page"):
notifications (and the Reminders channel), exact alarms, battery
optimization, restricted background use, the last sync and its error,
push (registered, last received), how many reminder alarms are set,
the next one and when one last went off, what is waiting to be sent
(every kind of change, and delivery log entries), and the app version. A permission or device-setting problem has a
Fix button that opens the system screen for it. Test sets an alarm a minute ahead, the same way
reminders are set, and the row then says how late it went off.

## Pushes

When the server has Firebase set up, it pushes to the phone
through Firebase Cloud Messaging (DECISIONS.md, 2026-12-14 "Push
through FCM, settings from the server"):

- **sync**, a few seconds after any change on the server (web UI,
  API, MCP, import, undo), so a reminder added on the web reaches
  the phone at once instead of at the next hourly sync;
- **remind**, once per firing, when a reminder came due 5 minutes
  ago and no phone has logged it as fired, shown or answered. The
  delivery log shows it as "the server sent a backup push". The
  server sleeps when idle, so this waits for its next request: about
  an hour at most with a phone's hourly syncs, longer if Android puts
  them off to save battery. After a day it is not sent at all.

Either way the phone syncs, sets its alarms again and shows what is
due. The app gets the Firebase settings from `GET /api/push/config`
and starts Firebase in code, so there is no `google-services.json`
in the repository; it leaves its push token at
`POST /api/push/devices`. Without push on the server, the app syncs
every hour.

Setting it up, once: make a Firebase project, add an Android app
with package `io.github.kpanko.nudge`, download its `google-services.json`,
and under Project settings, Service accounts, generate a private
key. Then give both files to the server as secrets. Each secret
holds the file's JSON or, easier to pass through a shell, base64 of
it. In PowerShell, in the folder with the two files:

```
$a = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD\service-account.json"))
$g = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD\google-services.json"))
flyctl secrets set -a nudge-gtd Push__ServiceAccount=$a Push__GoogleServices=$g
```

In bash: `flyctl secrets set -a nudge-gtd
Push__ServiceAccount="$(base64 -w0 service-account.json)"
Push__GoogleServices="$(base64 -w0 google-services.json)"`.

The server logs "Push: on" when it starts, or why push is off.

## Installing and updating

Each signed build from main replaces `nudge.apk` and `latest.json`
on the `android-app` release, so the newest build is always at

https://github.com/kpanko/nudge/releases/download/android-app/nudge.apk

Open that on the phone to install. The first time, Android asks to
allow installs from the browser. After that the app checks
`latest.json` when it opens; when a newer build is out it shows
"Version ... is ready" with an Update button, which updates the app
in place (`AppUpdate`): it downloads the APK into one of Android's
install sessions and commits it. The first time, Android asks to
allow installs from Nudge. On Android 12 and later an app may then
replace itself without a question; Android may still ask, or Play
Protect may want to scan the build. The app closes when it is
replaced, and a notification opens the new version. If updating in
place fails, the reason shows with a button that downloads the APK in
the browser instead.

(Until 2026-12-23 the app was `nudge.android`, published on the
`android-latest` release. That release is left as it is: Android sees
the two as different apps, so the old one cannot update into the
new.)

Every run of the Android workflow, pull requests included, also
keeps its APK as the `nudge-apk` artifact (a zip holding
`app-release.apk`).

Until the repository has a signing key (below), each CI build is
signed with that runner's own debug key, so a new build will not
install over the last one: uninstall first, then sign in again.

## Signing in

In the app, open Settings, keep the server
(`https://nudge-gtd.fly.dev`) and tap **Sign in with Google**. The
browser opens the server's own Google sign-in (the web app's,
allowing only the owner's account), then a page that names the
account with a **Sign in this phone** button. The button hands a
one-time code to this app by package name; the app trades it, with
a verifier it never sent anywhere else, for an API token of its own
named `phone-<model>-<date>-<time>-<random>` (see `PhoneSignIn` on
both sides). Any number of phones can be signed in at once; signing
in again on one phone signs out only that phone's earlier token. The
web app's **Menu > Phones** lists the signed-in phones, each with a
**Sign out** button, for a lost or retired phone. Every signed-in
phone sounds the alarm for each reminder.

An API token made by hand still works: **Use an API token instead**
in Settings.

```bash
flyctl ssh console --app nudge-gtd -C "dotnet /app/Nudge.Web.dll token create phone"
```

## A signing key of its own

So that updates install over each other, give the workflow one key.
Make it once, on any machine with a JDK:

```bash
keytool -genkeypair -keystore nudge.jks -alias nudge \
  -keyalg RSA -keysize 4096 -validity 36500 -dname "CN=Nudge"
base64 -w0 nudge.jks
```

Then add these repository secrets (Settings, Secrets and variables,
Actions): `NUDGE_ANDROID_KEYSTORE_B64` (the base64 text),
`NUDGE_ANDROID_KEYSTORE_PASSWORD`, `NUDGE_ANDROID_KEY_ALIAS` (`nudge`)
and `NUDGE_ANDROID_KEY_PASSWORD`. Keep `nudge.jks` somewhere safe and
never commit it. Builds signed with it will not install over a
debug-signed one: uninstall that once.

## Build

Needs a JDK 17 or later and the Android SDK (platform 35,
build-tools 35), with `ANDROID_HOME` set or a `local.properties`
holding `sdk.dir`. From this folder:

```bash
./gradlew testReleaseUnitTest assembleRelease
```

The APK is `app/build/outputs/apk/release/app-release.apk`.

## Tests

JVM unit tests only (no emulator): the sync answer read and applied
to the copy, the database (on the JVM's own SQLite, bundled with
`androidx.sqlite`, so no emulator), the lists, and the HTTP client against
a mock server. `src/test/resources/server-sync-*.json` are answers
the real server gave on the verify skill's invented seed data, so a
change to the server's answer that the app cannot read fails here.
