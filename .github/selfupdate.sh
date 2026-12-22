mkdir -p shots; N=0
P=nudge.android
ver() { adb shell dumpsys package $P | grep -m1 -o 'versionCode=[0-9]*'; }
shot() { N=$((N+1)); adb exec-out screencap -p > "shots/$N-$1.png"; }
dump() { adb shell uiautomator dump /sdcard/u.xml >/dev/null 2>&1; adb shell cat /sdcard/u.xml; }
tap() { # by text
  for i in $(seq 1 20); do
    b=$(dump | python3 -c '
import sys,re
for n in re.findall(r"<node [^>]*>", sys.stdin.read()):
    t=re.search(r" text=\"([^\"]*)\"",n).group(1)
    if re.fullmatch(sys.argv[1],t):
        a=list(map(int,re.findall(r"\d+",re.search(r"bounds=\"([^\"]*)\"",n).group(1))))
        print((a[0]+a[2])//2,(a[1]+a[3])//2); break' "$1")
    [ -n "$b" ] && { echo "tap $1 at $b"; adb shell input tap $b; return 0; }
    sleep 2
  done; echo "NOT FOUND: $1"; dump | grep -o ' text="[^"]\+"'; return 1
}
adb install android/app/build/outputs/apk/release/app-release.apk
echo "before: $(ver)"
adb shell pm grant $P android.permission.POST_NOTIFICATIONS || true
adb logcat -c
adb shell am start -W -n $P/.MainActivity; sleep 5; shot open
# The network may come up after the app: open it until it knows.
for i in $(seq 1 15); do dump | grep -q "is ready" && break; adb shell input keyevent HOME; sleep 2; adb shell am start -W -n $P/.MainActivity >/dev/null; sleep 4; done
tap Update; sleep 4; shot after-first-tap
# Declined first: the reason and the browser are offered.
adb shell input keyevent BACK; sleep 3; echo "declined:"; dump | grep -o ' text="[^"]\+"' | head -5
tap 'Try again'; sleep 4
# The system's "install unknown apps" switch, as the owner would.
adb shell dumpsys activity activities | grep -m1 -i resumedactivity
tap 'Allow from this source'; sleep 2; shot allowed
adb shell input keyevent BACK
for i in $(seq 1 40); do
  shot progress; v=$(ver); echo "$i $v"
  [ "$v" != versionCode=1 ] && break
  dump | grep -o ' text="[^"]\+"' | tr '\n' ' '; echo
  sleep 1
done
sleep 8; dump | grep -o ' text="[^"]\+"' | tr '\n' ' '; adb shell dumpsys notification --noredact | grep -E "pkg=nudge|android.title|android.text=" | head; shot end
adb shell cmd statusbar expand-notifications; sleep 2; tap 'Nudge is updated'; sleep 4
adb shell dumpsys activity activities | grep -m1 -i resumedactivity; dump | grep -o ' text="[^"]\+"' | tr '\n' ' '
adb shell dumpsys package $P | grep -E 'versionCode|versionName|installer' 
adb logcat -d | grep -v artd | grep -iE "nudge|PackageInstaller|FATAL" | cut -c1-200 | tail -40
[ "$(ver)" != versionCode=1 ]
