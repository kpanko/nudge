// Reminder alerts (MainLayout.razor): while a page of Nudge is open,
// a reminder that has come due shows at the top of the page, with
// Complete, Snooze and Dismiss, and also as a desktop notification
// when the owner has allowed them and the page is not in front.
//
// The server says which reminders have come due (the Missed page's
// list, ReminderAlertEndpoints) and when the next one will; the page
// asks again then, and every minute anyway, hidden or not. One that
// came due in the last day is shown; older ones stay on the Missed
// page only, so that opening the site after a while away does not
// bring a wall of alerts.
//
// Dismiss and Snooze are kept in this browser (localStorage), by the
// firing's key: the server keeps no acknowledgement until the phone
// app (M5). A dismissed reminder stays on the Missed page until the
// item is completed or rescheduled, as before. Complete is a real
// write: it goes to the server, and the page then reloads with the
// change, which the notice offers to undo.
//
// The element is data-permanent, so Blazor's enhanced navigation
// keeps it, and what it shows, from one page to the next.
(() => {
    if (window.nudgeReminders) {
        return;
    }
    window.nudgeReminders = true;

    const minute = 60 * 1000;
    const hour = 60 * minute;
    const every = minute;
    const deadline = 10 * 1000;
    const recent = 24 * hour;
    const storeName = "nudge.reminders";

    // The firings this browser has dismissed, snoozed or notified,
    // by key: { dismissed, until, notified }.
    function load() {
        try {
            const state = JSON.parse(localStorage.getItem(storeName));
            return state && typeof state === "object" ? state : {};
        } catch {
            return {};
        }
    }

    function save(state) {
        try {
            localStorage.setItem(storeName, JSON.stringify(state));
        } catch {
            // Storage is off or full: the alert comes back next time.
        }
    }

    function change(key, update) {
        const state = load();
        state[key] = update(state[key] ?? {});
        save(state);
    }

    let due = [];
    let next = null;
    let timer = null;
    let busy = false;
    let shown = "";
    // The idempotency key each alert's Complete is sent with, so that
    // sending it twice completes once.
    const writeKeys = new Map();

    const root = () => document.getElementById("reminder-alerts");

    function visible(now) {
        const state = load();
        return due.filter(reminder => {
            const kept = state[reminder.key] ?? {};
            if (kept.dismissed) {
                return false;
            }
            if (kept.until) {
                return now >= kept.until;
            }
            return now - Date.parse(reminder.firedAt) < recent;
        });
    }

    const notificationsAvailable = () => "Notification" in window;

    function notify(reminders) {
        const state = load();
        const fresh = reminders.filter(r => !state[r.key]?.notified);
        if (fresh.length === 0) {
            return;
        }
        for (const reminder of fresh) {
            state[reminder.key] = {
                ...(state[reminder.key] ?? {}),
                notified: true,
            };
        }
        save(state);

        if (!notificationsAvailable()
            || Notification.permission !== "granted"
            || (!document.hidden && document.hasFocus())) {
            return;
        }
        for (const reminder of fresh) {
            try {
                // The tag keeps one notification per firing when more
                // than one tab is open.
                const shownNotification = new Notification(
                    reminder.title,
                    {
                        body: `Reminder, ${reminder.when}`,
                        tag: `nudge-${reminder.key}`,
                    });
                shownNotification.onclick = () => {
                    window.focus();
                    shownNotification.close();
                };
            } catch {
                // Some browsers allow notifications only from a
                // service worker; the alert on the page is there.
            }
        }
    }

    function button(text, className, onClick) {
        const element = document.createElement("button");
        element.type = "button";
        element.textContent = text;
        if (className) {
            element.className = className;
        }
        element.addEventListener("click", onClick);
        return element;
    }

    // Until 09:00 tomorrow, by this computer's clock.
    function tomorrowMorning(now) {
        const date = new Date(now);
        date.setDate(date.getDate() + 1);
        date.setHours(9, 0, 0, 0);
        return date.getTime();
    }

    const snoozes = [
        ["10 minutes", now => now + 10 * minute],
        ["1 hour", now => now + hour],
        ["Tomorrow 09:00", tomorrowMorning],
    ];

    function snooze(reminder, until) {
        change(reminder.key, kept => ({
            ...kept,
            until,
            // Notified again when it comes back.
            notified: false,
        }));
        render(true);
        schedule();
    }

    function dismiss(reminder) {
        change(reminder.key, kept => ({ ...kept, dismissed: true }));
        render(true);
    }

    async function complete(reminder, alert) {
        const element = root();
        const token = element?.querySelector(
            "input[name='__RequestVerificationToken']")?.value;
        const error = alert.querySelector(".error");
        if (!writeKeys.has(reminder.key)) {
            writeKeys.set(
                reminder.key,
                crypto.randomUUID().replaceAll("-", ""));
        }
        const body = new URLSearchParams({
            __RequestVerificationToken: token ?? "",
            key: writeKeys.get(reminder.key),
            item: reminder.itemId,
            occurrence: reminder.occurrence,
        });
        for (const control of alert.querySelectorAll("button")) {
            control.disabled = true;
        }
        try {
            const response = await fetch(element.dataset.complete, {
                method: "POST",
                body,
                redirect: "manual",
                cache: "no-store",
            });
            const reply = response.headers.get("content-type")
                ?.includes("json")
                ? await response.json()
                : null;
            if (response.ok && reply) {
                location.assign(
                    location.pathname
                    + (reply.changeId ? `?change=${reply.changeId}` : ""));
                return;
            }
            error.textContent = reply?.error
                ?? "The item could not be completed. Reload the page"
                    + " and try again.";
        } catch {
            error.textContent =
                "The item could not be completed: no connection.";
        }
        error.hidden = false;
        for (const control of alert.querySelectorAll("button")) {
            control.disabled = false;
        }
    }

    function alertFor(reminder) {
        const alert = document.createElement("div");
        alert.className = "reminder-alert";
        alert.setAttribute("role", "alert");
        alert.dataset.key = reminder.key;

        const text = document.createElement("p");
        const label = document.createElement("span");
        label.className = "label";
        label.textContent = "Reminder";
        const link = document.createElement("a");
        link.href = reminder.url;
        link.textContent = reminder.title;
        const when = document.createElement("span");
        when.className = "fact";
        when.textContent = reminder.when;
        text.append(label, " ", link, " ", when);

        const actions = document.createElement("div");
        actions.className = "actions";
        actions.append(button(
            "Complete",
            "complete",
            () => complete(reminder, alert)));

        const later = document.createElement("details");
        later.className = "snooze";
        const summary = document.createElement("summary");
        summary.textContent = "Snooze";
        const choices = document.createElement("div");
        choices.className = "choices";
        for (const [words, until] of snoozes) {
            choices.append(button(
                words,
                null,
                () => snooze(reminder, until(Date.now()))));
        }
        later.append(summary, choices);
        actions.append(later);
        actions.append(button("Dismiss", null, () => dismiss(reminder)));

        const error = document.createElement("p");
        error.className = "error";
        error.hidden = true;

        alert.append(text, actions, error);
        return alert;
    }

    function offerNotifications() {
        const offer = document.createElement("p");
        offer.className = "offer";
        offer.append("Show reminders as desktop notifications too? ");
        offer.append(button("Turn on", null, async () => {
            try {
                await Notification.requestPermission();
            } catch {
                // Refused or not supported: the alerts stay in the page.
            }
            render(true);
        }));
        return offer;
    }

    function render(force) {
        const element = root();
        if (!element) {
            return;
        }
        const list = element.querySelector("[data-reminder-list]");
        const now = Date.now();
        const showing = visible(now);
        const offer = showing.length > 0
            && notificationsAvailable()
            && Notification.permission === "default";
        const signature = JSON.stringify([
            showing.map(r => [r.key, r.title, r.when]),
            offer,
        ]);
        // Built again only when what it shows changes, so that a look
        // every minute does not take the focus off a button.
        if (force || signature !== shown) {
            shown = signature;
            list.replaceChildren(...showing.map(alertFor));
            if (offer) {
                list.append(offerNotifications());
            }
        }
        element.hidden = showing.length === 0;
        notify(showing);
    }

    // Drops what is kept for firings no longer due (the item was
    // completed or rescheduled), so the store does not grow.
    function prune() {
        const keys = new Set(due.map(r => r.key));
        const state = load();
        let dropped = false;
        for (const key of Object.keys(state)) {
            if (!keys.has(key)) {
                delete state[key];
                dropped = true;
            }
        }
        if (dropped) {
            save(state);
        }
    }

    // The next look: when the next reminder comes due, when a snooze
    // ends, or in a minute, whichever is first.
    function schedule() {
        clearTimeout(timer);
        const now = Date.now();
        let at = now + every;
        if (next && Date.parse(next) < at) {
            at = Date.parse(next) + 1000;
        }
        for (const kept of Object.values(load())) {
            if (kept.until && kept.until > now && kept.until < at) {
                at = kept.until;
            }
        }
        timer = setTimeout(refresh, Math.max(1000, at - now));
    }

    async function refresh() {
        const element = root();
        if (!element || busy) {
            schedule();
            return;
        }
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), deadline);
        busy = true;
        try {
            const response = await fetch(element.dataset.source, {
                cache: "no-store",
                redirect: "manual",
                signal: controller.signal,
            });
            if (response.ok) {
                const reply = await response.json();
                due = reply.due ?? [];
                next = reply.next ?? null;
                prune();
            }
        } catch {
            // Offline, restarting, or timed out: ask again later.
        } finally {
            clearTimeout(timeout);
            busy = false;
        }
        render(false);
        schedule();
    }

    document.addEventListener("visibilitychange", () => {
        if (document.visibilityState === "visible") {
            refresh();
        }
    });
    // Another tab dismissed or snoozed one.
    window.addEventListener("storage", event => {
        if (event.key === storeName) {
            render(false);
        }
    });
    // A page brought by enhanced navigation, a posted form's
    // included (Undo, the header's capture): what is due may have
    // changed with it.
    window.Blazor?.addEventListener?.("enhancedload", refresh);

    refresh();
})();
