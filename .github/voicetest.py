"""Fake Nudge server (invented data) and the notification-tap drive."""
import os, datetime as d, http.server, json, re, subprocess, threading, time
P = "io.github.kpanko.nudge"
now = d.datetime.now(d.timezone.utc)
calls = []
today = now.date().isoformat()
def item(i, title):
    return dict(id=i, title=title, list="nextAction",
                due=dict(date=today),
                reminders=[dict(id="r" + i, at=now.isoformat()[:19] + "Z")])
SYNC = dict(cursor=1, full=True, timeZone="UTC",
            items=[item("a1", "Water plants"), item("b2", "Feed goldfish")],
            reminderTimes=[dict(itemId=i, reminderId="r" + i,
                                fireAt=now.isoformat()[:19] + "Z")
                           for i in ("a1", "b2")],
            projects=[dict(id="g1", name="Grocery")], contexts=[], itemsGone=[], projectsGone=[],
            contextsGone=[])
ONE = os.environ.get("ONE") == "true"
if ONE:
    SYNC["items"].pop(); SYNC["reminderTimes"].pop()
class H(http.server.BaseHTTPRequestHandler):
    def go(self):
        n = int(self.headers.get("Content-Length") or 0)
        body = self.rfile.read(n).decode()
        if self.command != "GET" and "/items" in self.path:
            calls.append((self.command, self.path, body))
        sync = self.path.startswith("/api/sync")
        out = json.dumps(SYNC if sync else {}).encode()
        self.send_response(200)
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
def attr(n, k):
    m = re.search(rf""" {k}=("[^"]*"|'[^']*')""", n)
    return m.group(1)[1:-1] if m else ""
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
def editor(title):
    find(lambda n: "EditText" in attr(n, "class")
         and attr(n, "text") == title, "editor of " + title)
def lists(): find(text("Inbox"), "lists")
def groups():
    print("NOTIFS", re.findall(r"NotificationRecord\(.*?pkg=io.github.kpanko.*?tag=\S+|groupKey=\S*kpanko\S*",
          sh("dumpsys notification --noredact")), flush=True)
def shade(title):
    groups()
    # The last run tapped the home screen's Nudge icon through a shade
    # that was still moving: wait until the row stays put.
    def row(n): return (attr(n, "text") == title
                        and attr(n, "package") == "com.android.systemui")
    if not ONE:
        # Android 16 bundles them whatever the app says: open the
        # bundle by its arrow, as one would to reach one reminder.
        sh("cmd statusbar expand-notifications"); time.sleep(3)
        ns = nodes()
        print("shade", [(attr(n, "text"), attr(n, "content-desc"), attr(n, "bounds"), attr(n, "resource-id")[-22:])
              for n in ns if attr(n, "package") == "com.android.systemui" and (attr(n, "text") or attr(n, "content-desc"))])
        if not any(attr(n, "text") == "Complete" for n in ns):
            for n in ns:
                if attr(n, "resource-id").endswith("expand_button"):
                    b = list(map(int, re.findall(r"\d+", attr(n, "bounds"))))
                    sh(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}"); time.sleep(2); break
    last = None
    for _ in range(10):
        sh("cmd statusbar expand-notifications"); time.sleep(2)
        b = attr(find(row, "notification " + title), "bounds")
        if b == last: break
        last = b
    print("row", b)
    tap(row, "notification " + title)
def ok(m): print("PASS", m, flush=True)
def dbg():
    shot("fail")
    print("STARTS\n" + "\n".join(l[:260] for l in adb("logcat", "-d", "-v", "time").splitlines()
        if re.search(r"ActivityTaskManager|ActivityManager.*nudge|BackgroundActivity|wm_|PendingIntent", l))[-7000:], flush=True)
    print(sh("dumpsys activity activities | grep -E 'Hist|ResumedActivity|Intent .*nudge'"))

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
sh(f"am start -W -n {P}/nudge.android.MainActivity"); lists()

def seen(t): return any(attr(n, "text") == t for n in nodes())
def shot(name):
    import base64, io
    from PIL import Image
    raw = subprocess.run(["adb", "exec-out", "screencap", "-p"], capture_output=True).stdout
    im = Image.open(io.BytesIO(raw)).convert("RGB"); im = im.resize((im.width // 2, im.height // 2))
    o = io.BytesIO(); im.save(o, "JPEG", quality=60)
    print(f"SHOT {name} " + base64.b64encode(o.getvalue()).decode(), flush=True)
sh(f"settings put secure voice_recognition_service {P}/nudge.android.FakeEars")
print("recognizer", sh("settings get secure voice_recognition_service"))
time.sleep(5)
tap(text("Projects"), "Projects"); time.sleep(2)
print([(attr(n,"text"),attr(n,"bounds"),attr(n,"clickable")) for n in nodes()])
print("windows", sh("dumpsys window | grep -E 'mCurrentFocus|mFocusedApp'"))
for _ in range(4):
    if seen("Grocery"): break
    b = list(map(int, re.findall(r"\d+", attr(find(text("Projects"), "Projects"), "bounds"))))
    x, y = 760, 2040  # no bounds are given for the label here
    print("press", b, sh(f"input swipe {x} {y} {x} {y} 150")); time.sleep(3)
tap(text("Grocery"), "Grocery")
tap(desc("Project settings"), "gear")
tap(text("Microphone on home screen"), "menu line"); time.sleep(3); shot("pin")
tap(lambda n: attr(n, "text").lower() in ("add automatically", "add to home screen"), "pin question")
ok("Android offers the button"); time.sleep(3)
if seen("Add to Home screen"):
    print("question still there; tap by place"); sh("input tap 792 2138"); time.sleep(3)
print("pinned", re.findall(r"ShortcutInfo \{id=microphone[^}]{0,200}", sh("dumpsys shortcut"))[:2])
sh("input keyevent HOME"); time.sleep(3); shot("home")
icon = lambda n: "Grocery" in (attr(n, "text"), attr(n, "content-desc")) and "launcher" in attr(n, "package")
if not any(icon(n) for n in nodes()):
    sh("input swipe 900 1000 100 1000"); time.sleep(2)
tap(icon, "home screen button")
tap(lambda n: attr(n, "text").lower() == "while using the app", "microphone question")
ok("asks for the microphone once")
find(text("Milk"), "Milk"); find(text("Sunday roast"), "Sunday roast")
find(text("Tap the microphone to say more."), "silence"); shot("added")
ok("two items said in a row are listed, then silence stops it")
tap(desc("Remove Sunday roast"), "X"); time.sleep(1)
assert not seen("Sunday roast"); ok("a misheard one is taken back")
tap(text("Done"), "Done"); time.sleep(3)
for _ in range(20):
    if any(c[0] == "POST" and "Milk" in c[2] for c in calls): break
    time.sleep(1)
print("server got", calls)
milk = [json.loads(c[2]) for c in calls if "Milk" in c[2]]
assert len(milk) == 1 and milk[0]["projectId"] == "g1" and milk[0]["list"] == "nextAction" and "due" not in milk[0]
ok("Milk reached the server once, in Grocery, with no date")
tap(icon, "home screen button again")
find(text("Milk"), "Milk again"); ok("the second tap listens at once")
sh("input keyevent HOME"); time.sleep(4)
n = sh("logcat -d -s FakeEars").count("start"); time.sleep(4)
assert sh("logcat -d -s FakeEars").count("start") == n; ok("does not listen after Home")
tap(icon, "button after Home"); time.sleep(2)
find(lambda n: 'Say one item' in attr(n, "text") or attr(n, "text") in ("Milk", "Sunday roast"), "listening after Home", 6)
ok("a tap after leaving by Home listens anew")
sh("input keyevent HOME"); time.sleep(3)
SYNC["projects"] = []; SYNC["full"] = True
sh(f"am start -W -n {P}/nudge.android.MainActivity"); time.sleep(6)
sh("input keyevent HOME"); time.sleep(3); tap(icon, "button of a deleted project"); time.sleep(3); shot("deleted")
print("texts:", [attr(n, "text") for n in nodes()])
assert not seen("Say one item, like \"milk\"") and not seen("Add to Grocery"); ok("a deleted project's button does not listen")
crash = adb("logcat", "-d", "-b", "crash"); print(crash[-1500:]); assert P not in crash
