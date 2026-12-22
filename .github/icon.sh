P=nudge.android; A=android/app/build/outputs/apk/release/app-release.apk
dump() { adb shell uiautomator dump /sdcard/u.xml >/dev/null 2>&1; adb shell cat /sdcard/u.xml; }
texts() { dump | grep -oE ' (text|content-desc)="[^"]+"' | tr '\n' ' '; echo; }
find() { dump | python3 -c '
import sys,re
for n in re.findall(r"<node [^>]*>", sys.stdin.read()):
    t=re.search(r" text=\"([^\"]*)\"",n).group(1); d=re.search(r"content-desc=\"([^\"]*)\"",n).group(1)
    if re.fullmatch(sys.argv[1],t) or re.fullmatch(sys.argv[1],d):
        a=list(map(int,re.findall(r"\d+",re.search(r"bounds=\"([^\"]*)\"",n).group(1))))
        print((a[0]+a[2])//2,(a[1]+a[3])//2); break' "$1"; }
tap() { for i in $(seq 1 8); do b=$(find "$1"); [ -n "$b" ] && { echo "tap $1 at $b"; adb shell input tap $b; return 0; }; sleep 2; done; echo "NOT FOUND: $1"; texts; return 1; }
short() { adb shell dumpsys shortcut $P | grep -E "ShortcutInfo \{|shortLabel|Package: nudge" | cut -c1-400; }
longpress() {
  adb shell input keyevent HOME; sleep 3; adb shell input swipe 540 1900 540 500 200; sleep 4
  b=$(find Nudge); [ -z "$b" ] && { echo "no icon"; texts; return 1; }
  echo "icon at $b"; adb shell input swipe $b $b 1200; sleep 3; echo "MENU:"; texts
}
adb install $A; adb shell pm grant $P android.permission.POST_NOTIFICATIONS || true; adb logcat -c
adb shell am start -W -n $P/.MainActivity; sleep 10
echo "== before setup"; longpress
adb shell am start -W -n $P/.MainActivity; sleep 3
tap Projects; sleep 2; tap Grocery; sleep 2; texts
tap 'Put on app icon'; sleep 3; texts; echo "== system list"; short
echo "== after setup"; longpress
tap Grocery; sleep 6; echo "== opened"; texts
adb shell dumpsys input_method | grep -m3 -E "mInputShown|mIsInputViewShown"
adb shell input text milk; sleep 2; adb shell input keyevent ENTER; sleep 4; texts
echo "== after installing over"; adb install -r $A; sleep 4; short; longpress
echo "== after reboot"; adb reboot; sleep 10; adb wait-for-device shell 'while [ "$(getprop sys.boot_completed)" != 1 ]; do sleep 2; done'; sleep 25; adb shell input keyevent 82; short; longpress
echo "== server saw"; cat fake.log
adb logcat -d | grep -iE "FATAL|AndroidRuntime|shortcut" | cut -c1-250 | tail -20
