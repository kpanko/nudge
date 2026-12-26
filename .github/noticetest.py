"""Fake Nudge server (invented data): each Reschedule choice on a real
notification, with the server answering, refusing or out of reach."""
import datetime as d, http.server, json, re, subprocess, threading, time
P = "io.github.kpanko.nudge"
now = d.datetime.now(d.timezone.utc)
today = now.date()
day = lambda n: (today + d.timedelta(days=n)).isoformat()
fmt = lambda n: (today + d.timedelta(days=n)).strftime("%a %-d %b") + (
    "" if (today + d.timedelta(days=n)).year == today.year
    else (today + d.timedelta(days=n)).strftime(" %Y"))
calls = []
MODE = {"write": 200}
cursor = 1
NEXT = {"next": 7}
def item(i, title, repeat, due=0):
    r = dict(id=i, title=title, list="nextAction",
             due=dict(date=day(due), time="00:01:00"),
             reminders=[dict(id="r" + i, at=now.isoformat()[:19] + "Z")])
    if repeat:
        r["repeat"] = dict(rule="FREQ=WEEKLY", mode="fixedSchedule",
                           start=day(due), occurrence=day(due))
    return r
CASES = [("next", True), ("day", False), ("pick", False), ("last", True),
         ("unknown", True), ("refuse", True), ("offline", True)]
ITEMS = {i: item(i, "Item " + i, r) for i, r in CASES}
nexts = [dict(itemId=i, **{"from": day(-1), "through": day(5)},
              next=None if i == "last" else day(7))
         for i, r in CASES if r and i != "unknown"]
def sync():
    global cursor
    cursor += 1
    return dict(cursor=cursor, full=True, timeZone="UTC",
        items=list(ITEMS.values()),
        reminderTimes=[dict(itemId=i, reminderId="r" + i,
            fireAt=now.isoformat()[:19] + "Z")
            for i, v in ITEMS.items() if v["reminders"]],
        nextOccurrences=nexts, projects=[], contexts=[], itemsGone=[],
        projectsGone=[], contextsGone=[])
class H(http.server.BaseHTTPRequestHandler):
    def go(self):
        n = int(self.headers.get("Content-Length") or 0)
        body = self.rfile.read(n).decode()
        code, out = 200, {}
        m = re.search(r"/items/(\w+)/(due|skip)", self.path)
        if m:
            calls.append((self.command, self.path, body, MODE["write"]))
            code = MODE["write"]
            if code == 409: out = dict(title="It has moved on.", detail="It has moved on.")
            if code == 200:
                v = ITEMS[m[1]]
                to = day(7) if m[2] == "skip" else json.loads(body)["date"]
                v["due"]["date"] = to; v["reminders"] = []
                if "repeat" in v: v["repeat"]["occurrence"] = to
        elif self.path.startswith("/api/sync"): out = sync()
        out = json.dumps(out).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers(); self.wfile.write(out)
    do_GET = do_POST = do_PUT = do_PATCH = do_DELETE = go
    def log_message(self, *a): pass
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8000), H)
threading.Thread(target=srv.serve_forever, daemon=True).start()

def adb(*a):
    r = subprocess.run(["adb", *a], capture_output=True, text=True)
    return r.stdout + r.stderr
def sh(c): return adb("shell", c)
def nodes():
    sh("uiautomator dump /sdcard/u.xml")
    return re.findall(r"<node [^>]*>", sh("cat /sdcard/u.xml"))
def attr(n, k): return re.search(rf' {k}="([^"]*)"', n).group(1)
def find(pred, what, tries=15):
    for _ in range(tries):
        for n in nodes():
            if pred(n): return n
        time.sleep(1)
    dbg()
    print("texts:", [attr(n, "text") for n in nodes() if attr(n, "text")])
    raise SystemExit("NOT FOUND " + what)
def tap(pred, what):
    b = list(map(int, re.findall(r"\d+", attr(find(pred, what), "bounds"))))
    sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}")
def text(t): return lambda n: attr(n, "text") == t
def desc(t): return lambda n: attr(n, "content-desc") == t
def dbg(): print(sh("dumpsys activity activities | grep -E 'ResumedActivity'"))
def lists(): find(text("Inbox"), "lists")
def shot(name):
    open(f"shots/{name}.png", "wb").write(subprocess.run(
        ["adb", "exec-out", "screencap", "-p"], capture_output=True).stdout)
def texts(): return [attr(n, "text") for n in nodes() if attr(n, "text")]
def open_sheet(i):
    """The sheet as the notification's button opens it (same extras)."""
    print(sh(f"am start -W -f 0x10008000 -n {P}/nudge.android.ReminderActivity "
       f"--es firing_key '{KEYS[i]}' --es sheet reschedule")[-120:])
def open_from_shade(i):
    """The notification's own Reschedule button intent, by its key."""
    title = "Item " + i
    sh("cmd statusbar expand-notifications"); time.sleep(2)
    for _ in range(25):
        ns = [n for n in nodes() if attr(n, "package") == "com.android.systemui"]
        at = [k for k, n in enumerate(ns) if attr(n, "text") == title]
        if at:
            for n in ns[at[0]:]:
                if attr(n, "text").startswith("Item ") and attr(n, "text") != title: break
                if attr(n, "text") == "Reschedule":
                    # Until the shade has stopped moving.
                    time.sleep(1)
                    if n not in nodes(): break
                    b = list(map(int, re.findall(r"\d+", attr(n, "bounds"))))
                    sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}"); return
            # collapsed: open it with its arrow
            for n in ns[max(0, at[0]-4):at[0]+5]:
                if attr(n, "resource-id").endswith("expand_button"):
                    b = list(map(int, re.findall(r"\d+", attr(n, "bounds"))))
                    sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}"); break
            time.sleep(1)
        else:
            sh("input swipe 540 1500 540 1100 300"); time.sleep(1)
    print(texts()); shot("lost-" + i); raise SystemExit("NO ROW " + title)
def expect(name, *want, t=12):
    end = time.time() + t
    while time.time() < end:
        got = texts()
        if all(any(w in g for g in got) for w in want):
            shot(name); print("PASS", name, [g for g in got if len(g) > 3][:9], flush=True); return
    shot("FAIL-" + name); print("FAIL", name, want, got, calls[-2:], flush=True); FAILS.append(name)
FAILS = []
import os; os.makedirs("shots", exist_ok=True)
print(adb("install", "android/app/build/outputs/apk/release/app-release.apk"))
adb("root"); time.sleep(3); adb("wait-for-device")
adb("reverse", "tcp:8000", "tcp:8000")
sh(f"pm grant {P} android.permission.POST_NOTIFICATIONS")
sh(f"am start -W -n {P}/nudge.android.MainActivity"); time.sleep(4)
sh(f"am force-stop {P}")
D = f"/data/data/{P}"
open("/tmp/nudge.xml", "w").write(
    '<map><string name="server_url">http://127.0.0.1:8000</string>'
    '<string name="api_token">invented</string></map>')
print(sh(f"mkdir -p {D}/shared_prefs"))
adb("push", "/tmp/nudge.xml", f"{D}/shared_prefs/nudge.xml")
print(sh(f"chown -R $(stat -c %u:%g {D}) {D}/shared_prefs; "
         f"chmod 771 {D}/shared_prefs; chmod 660 {D}/shared_prefs/*; "
         f"restorecon -R {D}; ls -lZ {D}/shared_prefs"))

sh("settings put global window_animation_scale 0")
sh(f"am start -W -n {P}/nudge.android.MainActivity"); lists()
for _ in range(20):
    if sh("dumpsys notification --noredact").count("Item offline"): break
    time.sleep(1)
def gone(i):
    end = time.time() + 15
    while time.time() < end:
        t = texts()
        if "Rescheduled" not in t and "Not rescheduled" not in t:
            print("PASS closed by itself", i, flush=True); return
    FAILS.append("closed " + i); print("FAIL still open", i, texts())
sh("input keyevent HOME")
adb("pull", f"{D}/databases", "/tmp/dbs")
import sqlite3, glob
KEYS = {}
for f in glob.glob("/tmp/dbs/*"):
    if f.endswith(("-wal", "-shm", "-journal", ".lck")): continue
    c = sqlite3.connect(f)
    for (t,) in c.execute("select name from sqlite_master where type='table'").fetchall():
        cur = c.execute(f'select * from "{t}"')
        cols = [x[0] for x in cur.description]
        if "itemId" in cols and "key" in cols and "firing" in t.lower():
            for row in cur: r = dict(zip(cols, row)); KEYS[r["itemId"]] = r["key"]
print("keys", KEYS)
open_sheet("next"); expect("next-menu", f"Next time it repeats ({fmt(7)})")
tap(lambda n: attr(n, "text").startswith("Next time it"), "next")
expect("next-done", "Rescheduled", fmt(7) + " at 00:01", "Synced."); gone("next")
open_sheet("day"); tap(lambda n: attr(n, "text").startswith("Tomorrow"), "tomorrow")
expect("day-done", "Rescheduled", "Tomorrow, " + fmt(1), "Synced."); gone("day")
open_sheet("pick"); tap(lambda n: attr(n, "text").startswith("Pick a date"), "pick")
tap(text("OK"), "picker OK")
expect("pick-done", "Rescheduled", "Today, " + fmt(0), "Synced."); gone("pick")
n0 = len(calls)
open_sheet("last"); tap(text("Next time it repeats"), "last")
expect("last-done", "Not rescheduled", "does not repeat again")
time.sleep(8); expect("last-stays", "Not rescheduled")
assert len(calls) == n0; tap(text("OK"), "OK")
MODE["write"] = 200
open_sheet("unknown"); tap(text("Next time it repeats"), "unknown")
expect("unknown-done", "Rescheduled", fmt(7), "Synced."); gone("unknown")
MODE["write"] = 409
open_sheet("refuse"); tap(lambda n: attr(n, "text").startswith("Next time it"), "refuse")
expect("refuse-done", "Not rescheduled", "It has moved on")
sh("settings put system accelerometer_rotation 0"); sh("settings put system user_rotation 1"); time.sleep(3)
expect("refuse-turned", "Not rescheduled", "It has moved on")
sh("settings put system user_rotation 0"); time.sleep(3); tap(text("OK"), "OK")
MODE["write"] = 200
adb("reverse", "--remove-all"); sh("svc wifi disable; svc data disable")
open_from_shade("offline"); tap(lambda n: attr(n, "text").startswith("Next time it"), "offline")
expect("offline-first", "Rescheduled", fmt(7), "Syncing", t=5)
expect("offline-late", "Rescheduled", fmt(7), "not synced yet"); gone("offline")
adb("reverse", "tcp:8000", "tcp:8000"); sh("svc wifi enable; svc data enable")
for _ in range(60):
    if "offline" in calls[-1][1]: break
    time.sleep(1)
print("PASS sent once back" if "offline" in calls[-1][1] else "NOTE not sent within 60 s", calls[-1])
print("calls", calls)
import base64
from PIL import Image
for n in ("next-menu", "next-done", "refuse-done", "offline-late"):
    if not os.path.exists(f"shots/{n}.png"): continue
    im = Image.open(f"shots/{n}.png").convert("RGB"); im = im.resize((540, im.height * 540 // im.width))
    im.save("/tmp/x.jpg", quality=70)
    print(f"IMG {n} " + base64.b64encode(open("/tmp/x.jpg", "rb").read()).decode(), flush=True)
print(adb("logcat", "-d", "-b", "crash")[-1500:])
raise SystemExit("FAILED " + str(FAILS) if FAILS else 0)
