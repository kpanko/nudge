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
CASES = [("snooze", False), ("menu", True), ("move", False), ("edit", False),
         ("gone", False), ("once", False), ("ring", True)]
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
        elif self.command != "GET": calls.append((self.command, self.path, body, 200))
        c = re.search(r"/items/(\w+)/complete", self.path)
        if c and c[1] in ITEMS:
            v = ITEMS[c[1]]
            if "repeat" in v:
                v["due"]["date"] = v["repeat"]["occurrence"] = day(7); v["reminders"] = []
            else: del ITEMS[c[1]]
        c = re.search(r"/items/(\w+)$", self.path)
        if c and self.command == "DELETE": ITEMS.pop(c[1], None)
        if c and self.command == "PATCH": ITEMS[c[1]].update({k: v for k, v in json.loads(body).items() if k == "title"})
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
    if sh("dumpsys notification --noredact").count("Item gone"): break
    time.sleep(1)
def gone(i):
    end = time.time() + 15
    while time.time() < end:
        t = texts()
        if "Rescheduled" not in t and "Not rescheduled" not in t:
            print("PASS closed by itself", i, flush=True); return
    FAILS.append("closed " + i); print("FAIL still open", i, texts())
sh("input keyevent HOME")
KEYS = {i: f"r{i}@{now.isoformat()[:19]}Z" for i, _ in CASES}
print("keys", KEYS)

def button(i, label):
    """Taps a button of the item's own notification in the shade."""
    title = "Item " + i
    sh("cmd statusbar expand-notifications"); time.sleep(2)
    for _ in range(25):
        ns = [n for n in nodes() if attr(n, "package") == "com.android.systemui"]
        at = [k for k, n in enumerate(ns) if attr(n, "text") == title]
        if at:
            for n in ns[at[0]:]:
                if attr(n, "text").startswith("Item ") and attr(n, "text") != title: break
                if attr(n, "text") == label:
                    time.sleep(1)
                    if n not in nodes(): break
                    b = list(map(int, re.findall(r"\d+", attr(n, "bounds"))))
                    sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}"); return
            for n in ns[max(0, at[0]-4):at[0]+5]:
                if attr(n, "resource-id").endswith("expand_button"):
                    b = list(map(int, re.findall(r"\d+", attr(n, "bounds"))))
                    sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}"); break
            time.sleep(1)
        else:
            sh("input swipe 540 1500 540 1100 300"); time.sleep(1)
    print(texts()); FAILS.append("no button " + i)
def notif(i): return [l for l in sh("dumpsys notification --noredact").splitlines() if "android.title=" in l and i in l]
def toast(name, want):
    end = time.time() + 5
    while time.time() < end:
        t = "\n".join(l for l in sh("dumpsys notification --noredact").splitlines() if "oast" in l)
        if want in t:
            shot(name); print("PASS toast", name, want, flush=True); return
    shot(name); print("LOOK toast", name, want, t[-300:], flush=True); LOOK.append(name)
LOOK = []
# Snooze
sh(f"am start -W -f 0x10008000 -n {P}/nudge.android.ReminderActivity --es firing_key '{KEYS['snooze']}' --es sheet snooze"); tap(text("10 minutes"), "10 minutes")
expect("snoozed", "Snoozed", "Until Today", "Only this reminder moves"); 
end = time.time() + 15
while "Snoozed" in texts() and time.time() < end: pass
print("PASS closed" if "Snoozed" not in texts() else FAILS.append("snooze stays"))
# Complete from the shade
for i, more in (("ring", "Next: " + fmt(7)), ("once", "")):
    for _ in range(3):
        button(i, "Complete")
        if notif("Completed: Item " + i): break
        print("again", i, flush=True)
    expect("done-" + i, "Completed: Item " + i, more, t=5)
    end = time.time() + 20
    while notif("Item " + i) and time.time() < end: time.sleep(1)
    if notif("Item " + i): FAILS.append("still up " + i); print("FAIL", notif("Item " + i))
    else: print("PASS went away by itself", i)
sh("cmd statusbar collapse")
sh(f"am start -W -n {P}/nudge.android.MainActivity"); lists()
has = lambda t: (lambda n: t in attr(n, "text"))
# The menu of a row: Complete with Undo, then a move
tap(text("Today"), "today"); tap(text("Item menu"), "row"); tap(text("Complete"), "Complete")
expect("menu-done", "Completed: Item menu", "Next: " + fmt(7), "Undo", t=5)
tap(text("Undo"), "Undo"); expect("undone", "Item menu")
tap(text("Item move"), "row"); tap(lambda n: attr(n, "text").startswith("Tomorrow ("), "Tomorrow")
toast("moved", "Rescheduled to Tomorrow, " + fmt(1))
# The editor
tap(text("Item edit"), "row"); tap(text("Edit…"), "edit"); tap(text("Save"), "save"); toast("unchanged", "Nothing was changed.")
time.sleep(4); lists()
tap(text("Item edit"), "row"); tap(text("Edit…"), "edit"); tap(text("Item edit"), "title"); sh("input text x")
sh("input keyevent BACK"); tap(text("Save"), "save"); toast("saved", "Saved.")
time.sleep(4); lists()
# The add sheet
tap(desc("Add to Inbox"), "+"); time.sleep(2); sh("input text milk"); tap(text("Add"), "Add")
expect("added", "Added to Inbox: milk, due Today, " + fmt(0), t=6)
print("calls", calls, "LOOK", LOOK)
import base64
from PIL import Image
for n in ("snoozed", "done-ring", "menu-done", "moved", "saved", "added"):
    if not os.path.exists(f"shots/{n}.png"): n = "FAIL-" + n
    if not os.path.exists(f"shots/{n}.png"): continue
    im = Image.open(f"shots/{n}.png").convert("RGB"); im = im.resize((540, im.height * 540 // im.width))
    im.save("/tmp/x.jpg", quality=70)
    print(f"IMG {n} " + base64.b64encode(open("/tmp/x.jpg", "rb").read()).decode(), flush=True)
print(adb("logcat", "-d", "-b", "crash")[-1500:])
raise SystemExit("FAILED " + str(FAILS) if FAILS else 0)
