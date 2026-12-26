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
CASES = [("menu", True), ("edit", False), ("gone", False),
         ("swipe", False), ("sheetb", False), ("sheet", True), ("once", False), ("ring", True)]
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
def dumped(i):
    t = sh("dumpsys notification --noredact").split("Notification List")[-1]
    return [l.strip() for l in t.splitlines()
            if re.search(r"android\.(title|text|bigText|subText)=", l) and i in l or "Back because" in l]
import atexit
NAMES = ("done-ring", "undone-ring", "swiped", "swiped-toast", "back", "back-again", "held", "sheet-undone", "moved", "discard", "deleted")
def pics():
  import base64
  from PIL import Image
  for n in NAMES + tuple(f[:-4] for f in os.listdir("shots") if f.startswith(("FAIL","lost"))):
    if not os.path.exists(f"shots/{n}.png"): n = "FAIL-" + n
    if not os.path.exists(f"shots/{n}.png"): continue
    im = Image.open(f"shots/{n}.png").convert("RGB"); im = im.resize((540, im.height * 540 // im.width))
    im.save("/tmp/x.jpg", quality=70)
    print(f"IMG {n} " + base64.b64encode(open("/tmp/x.jpg", "rb").read()).decode(), flush=True)
atexit.register(pics)
def check(name, ok, *more):
    shot(name); print("PASS" if ok else "FAIL", name, *more, flush=True)
    if not ok: FAILS.append(name)
def sent(i): return [(c[0], c[1]) for c in calls if f"/items/{i}" in c[1]]
def until(f, t=12):
    end = time.time() + t
    while time.time() < end:
        if f(): return True
        time.sleep(.3)
    return False
def sheet(i, choice):
    sh(f"am start -W -f 0x10008000 -n {P}/nudge.android.ReminderActivity --es firing_key '{KEYS[i]}' --es sheet reschedule")
    tap(lambda n: attr(n, "text").startswith(choice), choice)
def undo_in_shade():
    for n in nodes():
        if attr(n, "text") == "Undo":
            b = list(map(int, re.findall(r"\d+", attr(n, "bounds"))))
            sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}"); return True
    return False
# Complete in the shade, then Undo there
button("ring", "Complete"); until(lambda: dumped("Completed: Item ring"), 6)
time.sleep(.7); shot("done-ring"); tapped = undo_in_shade(); print("undo tapped", tapped)
check("undone-ring", until(lambda: dumped("Item ring") and not dumped("Completed: Item ring"), 4), dumped("Item ring"))
time.sleep(14); check("ring-not-sent", not sent("ring") and bool(dumped("Item ring")), sent("ring"))
# Complete without it is sent
button("once", "Complete"); check("once-sent", until(lambda: sent("once"), 30), sent("once"))
# Swipe: the toast, then why it came back
sh("cmd statusbar expand-notifications"); time.sleep(2)
for _ in range(4):
    row = [n for n in nodes() if attr(n, "text") == "Item swipe"]
    if not row: break
    b = list(map(int, re.findall(r"\d+", attr(row[0], "bounds")))); y = (b[1]+b[3])//2
    sh(f"input swipe 200 {y} 1050 {y} 200"); time.sleep(1)
    if not dumped("Item swipe"): break
time.sleep(.8); check("swiped", until(lambda: not dumped("Item swipe"), 5), len(row))
sh("cmd statusbar collapse"); time.sleep(1); shot("swiped-toast")
sh("settings put global auto_time 0"); later = int(sh("date +%s")) + 65
print("clock", sh("date"), sh(f"date @{later}"), sh("date")); until(lambda: dumped("Item swipe"), 20)
sh("cmd statusbar expand-notifications"); time.sleep(2)
check("back", any("Back because" in l for l in dumped("Item swipe")), dumped("Item swipe"))
for _ in range(10):
    row = [n for n in nodes() if attr(n, "text") == "Item swipe"]
    if not row:
        sh("input swipe 540 1500 540 1100 300"); time.sleep(1); continue
    b = list(map(int, re.findall(r"\d+", attr(row[0], "bounds")))); y = (b[1]+b[3])//2
    sh(f"input swipe 200 {y} 1050 {y} 200"); time.sleep(1)
    if not dumped("Item swipe"): break
check("swiped-again", until(lambda: not dumped("Item swipe"), 5), len(row))
later = int(sh("date +%s")) + 65; sh(f"date @{later}"); until(lambda: dumped("Item swipe"), 20)
check("back-again", any("Back because" in l for l in dumped("Item swipe")), sh("date"))
sh("cmd statusbar collapse")
# The Reschedule sheet with Undo, then without
sheet("sheet", "Tomorrow"); expect("held", "Rescheduled", "Undo", "Saved on this phone", t=5)
tap(text("Undo"), "Undo"); expect("sheet-undone", "Undone. The reminder is showing again.", t=4)
time.sleep(14); check("sheet-not-sent", not sent("sheet") and bool(dumped("Item sheet")), sent("sheet"))
sheet("sheetb", "Tomorrow"); expect("synced", "Synced.", t=20); print(sent("sheetb"))
# The lists
sh(f"am start -W -n {P}/nudge.android.MainActivity"); lists()
has = lambda t: (lambda n: t in attr(n, "text"))
tap(text("Today"), "today"); tap(text("Item menu"), "row"); tap(lambda n: attr(n, "text").startswith("Tomorrow ("), "Tomorrow")
expect("moved", "Rescheduled to Tomorrow", "Undo", t=4); tap(text("Undo"), "Undo"); time.sleep(14)
check("move-not-sent", not sent("menu"), sent("menu"))
def editor():
    tap(text("Item edit"), "row"); tap(text("Edit\u2026"), "edit"); find(text("Save"), "save")
editor(); sh("input keyevent BACK"); lists(); print("PASS back with nothing changed")
editor(); tap(text("Item edit"), "title"); sh("input text x"); sh("input keyevent BACK"); time.sleep(1); sh("input keyevent BACK")
expect("discard", "Discard your changes?", "Keep editing", t=5)
tap(text("Keep editing"), "keep"); find(lambda n: "x" in attr(n, "text") and attr(n, "text").startswith("Item"), "draft kept")
tap(desc("Cancel"), "X"); tap(text("Discard"), "discard"); lists()
check("nothing-saved", not sent("edit"), sent("edit"))
editor()
for _ in range(4):
    if any(attr(n, "text") == "Delete" for n in nodes()): break
    sh("input swipe 540 1700 540 500 200")
tap(text("Delete"), "delete"); time.sleep(1)
last = [n for n in nodes() if attr(n, "text") == "Delete"][-1]
b = list(map(int, re.findall(r"\d+", attr(last, "bounds")))); sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}")
expect("deleted", "Deleted: Item edit", "Undo", t=4); tap(text("Undo"), "Undo"); expect("delete-undone", "Item edit", t=4)
time.sleep(14); check("delete-not-sent", not sent("edit"), sent("edit"))
later = int(sh("date +%s")) + 25 * 3600; sh(f"date @{later}"); time.sleep(5)
sh(f"am start -W -n {P}/nudge.android.MainActivity"); time.sleep(10)
check("after-a-day", bool(dumped("Item swipe")) and bool(dumped("Item ring")), sh("date"))
print("calls", [c[:2] for c in calls if "deliveries" not in c[1]])
print(adb("logcat", "-d", "-b", "crash")[-1500:])
raise SystemExit("FAILED " + str(FAILS) if FAILS else 0)
