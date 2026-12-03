// The update notice (UpdateNotice.razor): asks the server which
// build it is running (/healthz) and, when it is not the one this
// page was loaded from, shows the notice. It asks when the page is
// shown again and every few minutes while it is in sight; a page in
// a hidden tab does not ask.
(() => {
    if (window.nudgeVersionCheck) {
        return;
    }
    window.nudgeVersionCheck = true;

    const every = 5 * 60 * 1000;
    let busy = false;

    async function check() {
        const notice = document.getElementById("update-notice");
        if (!notice || !notice.hidden || busy
            || document.visibilityState !== "visible") {
            return;
        }
        busy = true;
        try {
            const response = await fetch(
                "healthz",
                { cache: "no-store" });
            if (!response.ok) {
                return;
            }
            const running = await response.json();
            const loaded = notice.dataset;
            if (running.version !== loaded.version
                || (running.commit ?? "") !== (loaded.commit ?? "")) {
                notice.hidden = false;
            }
        } catch {
            // Offline or restarting: ask again later.
        } finally {
            busy = false;
        }
    }

    document.addEventListener("visibilitychange", check);
    setInterval(check, every);
})();
