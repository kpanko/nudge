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
            projects=[], contexts=[], itemsGone=[], projectsGone=[],
            contextsGone=[])
ONE = os.environ.get("ONE") == "true"
if ONE:
    SYNC["items"].pop(); SYNC["reminderTimes"].pop()
class H(http.server.BaseHTTPRequestHandler):
    def go(self):
        n = int(self.headers.get("Content-Length") or 0)
        body = self.rfile.read(n).decode()
        if self.command != "GET" and "/items/" in self.path:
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
for _ in range(20):
    if sh("dumpsys notification --noredact").count("Water plants"): break
    time.sleep(1)

shade("Water plants"); editor("Water plants")
ok("app open on lists: tap opens the editor")
sh("input keyevent BACK"); lists(); ok("Back shows the lists")

for i in range(4):
    sh("input keyevent HOME"); time.sleep((1, 3, 8, 1)[i])
    shade("Water plants"); editor("Water plants")
    ok(f"app in the background, round {i}: tap opens the editor")
    if i < 3: sh("input keyevent BACK"); lists()
if not ONE:
    shade("Feed goldfish"); editor("Feed goldfish")
    ok("editor open: tapping the other reminder opens the other item")
tap(desc("Cancel"), "Cancel"); lists(); ok("Cancel shows the lists")

sh("input keyevent HOME"); time.sleep(2)
pid = sh(f"pidof {P}").strip(); sh(f"am kill {P}"); time.sleep(2)
if sh(f"pidof {P}").strip() == pid: sh(f"kill -9 {pid}"); time.sleep(2)
print("process", pid, "now", sh(f"pidof {P}").strip() or "gone")
shade("Water plants"); editor("Water plants")
ok("app not running: tap opens the editor")
tap(lambda n: "EditText" in attr(n, "class")
    and attr(n, "text") == "Water plants", "title")
sh("input keyevent KEYCODE_MOVE_END"); sh("input text ZZ"); time.sleep(1)
tap(text("Save"), "Save"); lists(); ok("Save shows the lists")
for _ in range(20):
    if calls: break
    time.sleep(1)
print("server got:", calls)
assert any("a1" in c[1] and "Water plantsZZ" in c[2] for c in calls)
ok("the edit reached the server for the right item")
for t in ("Complete", "Snooze", "Reschedule"):
    assert f'"{t}"' in sh("dumpsys notification --noredact"), t
ok("notification still up with its buttons")
print(adb("logcat", "-d", "-b", "crash")[-1500:])
