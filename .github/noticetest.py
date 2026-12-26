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
CASES = [("edit", False), ("undated", False)]
def plain(i, title, lst, due=None, proj=None, notes=""):
    r = dict(id=i, title=title, list=lst, notes=notes, projectId=proj, reminders=[])
    if due is not None: r["due"] = dict(date=day(due))
    return r
ITEMS = {"edit": plain("edit", "Item edit", "nextAction", 1, "p1"),
  "u": plain("u", "No date here", "nextAction"),
  "late": plain("late", "Water the ferns", "inbox", -3),
  "w1": plain("w1", "Parcel of bulbs", "waitingFor", 2, "p2"),
  "w2": plain("w2", "Quote for the fence", "waitingFor"),
  "s1": plain("s1", "Learn to sail", "someday", None, None, "a fence by the sea"),
  "s2": plain("s2", "Build a pond", "someday")}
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
        nextOccurrences=nexts, projects=[dict(id="p1", name="Garden", parentId=None), dict(id="p2", name="Fence and porch", parentId=None)], contexts=[], itemsGone=[],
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
                v["due"] = dict(date=to, time=json.loads(body).get("time"))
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
        if c and self.command == "PATCH": ITEMS[c[1]].update({k: v for k, v in json.loads(body).items() if k in ("title", "priority")})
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
    n = find(pred, what); b = list(map(int, re.findall(r"\d+", attr(n, "bounds"))))
    if not any(b) and attr(n, "text") in TABS:
        # Android 12's uiautomator loses the tabs' places.
        b = [TABS.index(attr(n, "text")) * 216 + 108, 2140] * 2
    sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}")
TABS = ["Today", "Inbox", "Next", "Projects", "Missed"]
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
            if re.search(r"android\\.(title|text|bigText|subText)=", l) and i in l or "Back because" in l]
import atexit
NAMES = ("menu", "search", "search-nokb", "search-none", "waiting", "someday-ticked", "review", "review2", "editor", "clock", "time-set", "saved")
def pics():
  import base64
  from PIL import Image
  for n in NAMES + tuple(f[:-4] for f in os.listdir("shots") if f.startswith("FAIL")):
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

sh(f"am start -W -n {P}/nudge.android.MainActivity"); lists()
has = lambda t: (lambda n: t in attr(n, "text"))
tap(desc("Search"), "search"); time.sleep(1); sh("input text fence")
expect("search", "Fence and porch", "Quote for the fence", "Learn to sail", "Waiting for", t=8)
sh("input keyevent BACK"); time.sleep(1); shot("search-nokb")
tap(text("Quote for the fence"), "found"); expect("search-menu", "Edit", t=6); sh("input keyevent BACK")
expect("search-kept", "Quote for the fence", t=6)
tap(desc("Clear the search"), "clear"); sh("input text zzz"); expect("search-none", "No items match", t=6)
sh("input keyevent BACK"); time.sleep(1); tap(desc("Back"), "back"); lists()
def menu(name):
    tap(desc("More"), "more"); time.sleep(1); shot("menu"); tap(text(name), name)
menu("Waiting for"); expect("waiting", "Parcel of bulbs", "Quote for the fence", t=6); sh("input keyevent BACK"); lists()
menu("Someday/maybe"); expect("someday", "Learn to sail", "Build a pond", t=6)
tap(desc("Complete Build a pond"), "tick"); expect("someday-ticked", "Completed: Build a pond", "Undo", t=4)
tap(text("Undo"), "undo"); expect("someday-undone", "Build a pond", t=5); sh("input keyevent BACK"); lists()
menu("Weekly review"); expect("review", "1 item in the Inbox", "Projects without a next action", "Fence and porch", "Overdue", "Water the ferns", t=6)
sh("input swipe 540 1700 540 600 300"); time.sleep(1); shot("review2")
sh("input swipe 540 600 540 1700 300"); time.sleep(1); tap(text("Fence and porch"), "project"); expect("review-project", "Parcel of bulbs", t=6)
menu("Weekly review"); tap(text("1 item in the Inbox"), "inbox"); expect("review-inbox", "Water the ferns", t=6)
def editor(i):
    for _ in range(4):
        tap(text("Next"), "next"); time.sleep(1)
        if any(attr(n, "text") == i for n in nodes()): break
    tap(text(i), "row"); tap(text("Edit\u2026"), "edit"); find(text("Save"), "save")
def seek(t):
    for _ in range(5):
        if any(attr(n, "text") == t for n in nodes()): return
        sh("input swipe 540 1500 540 900 300"); time.sleep(.5)
editor("Item edit"); seek("High"); tap(text("High"), "high"); seek("Add a time"); shot("editor"); tap(text("Add a time"), "time"); time.sleep(1); shot("clock")
tap(text("OK"), "ok"); expect("time-set", "At 09:00", "No time", t=5)
tap(text("Save"), "save"); expect("saved", "Saved. Due", "Undo", t=4)
check("time-sent", until(lambda: any("09:00:00" in c[2] for c in calls), 30) and any('"high"' in c[2] for c in calls), [c[:3] for c in calls if "deliver" not in c[1]])
editor("Item edit"); seek("At 09:00"); tap(text("No time"), "no time"); expect("time-off", "Add a time", t=5); tap(text("Save"), "save")
n0 = len(calls); check("time-off-sent", until(lambda: [c for c in calls if c[1].endswith("/due") and "time" not in c[2]], 30), [c[:3] for c in calls if "deliver" not in c[1]][-1:])
editor("No date here"); seek("No date"); check("no-time-without-date", not any(attr(n, "text") == "Add a time" for n in nodes()))
print(adb("logcat", "-d", "-b", "crash")[-1500:])
raise SystemExit("FAILED " + str(FAILS) if FAILS else 0)
