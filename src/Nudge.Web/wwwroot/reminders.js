// Reminder alerts (MainLayout.razor): while a page of Nudge is open,
// a reminder that has come due shows at the top of the page, with
// Complete, Snooze and Dismiss, and also as a desktop notification
// when the owner has allowed them and the page is not in front.
//
// The server says which reminders have come due (those on the
// Notifications page that are neither snoozed nor dismissed,
// ReminderAlertEndpoints) and when the next one will; the page asks
// again then, and every minute anyway, hidden or not. One that came
// due in the last day is shown; older ones stay on the Notifications
// page only, so that opening the site after a while away does not
// bring a wall of alerts. A snoozed one comes back when the snooze
// ends, and is shown for a day from then.
//
// Dismiss and Snooze are kept in this browser (localStorage), by the
// firing's key, so they hold at once and with no connection, and are
// sent to the server, which quiets the phones and other browsers. A
// dismissed reminder stays on the Notifications page, under Missed,
// until the item is completed or rescheduled. Complete is a real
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
    // Completing waits longer than a look: it writes.
    const writeDeadline = 20 * 1000;
    const recent = 24 * hour;
    // How long what was just done is said.
    const sayFor = 10 * 1000;
    // How long what is kept for a firing outlives its last write once
    // the firing is no longer due. Not dropped at once: a look begun
    // before another tab dismissed a firing that had just come due
    // does not list it, and must not take the dismissal away.
    const keepFor = 2 * 24 * hour;
    const storeName = "nudge.reminders";

    // The firings this browser has dismissed, snoozed or notified,
    // by key: { dismissed, until, notified, takeBack, at }, where at is
    // when the entry was last written and takeBack the ids of answers
    // undone here that the server has not yet confirmed as undone.
    // told is the act the server has: from then on what it lists as
    // due is, as something newer was done elsewhere.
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
            return true;
        } catch {
            // Storage is off or full: the alert comes back next time.
            return false;
        }
    }

    // Tabs share the store, and storage itself does not keep one
    // tab's read and write together. Each change made from what was
    // read holds a lock, so that no tab writes back a copy taken
    // before another tab's change (a dismissal lost to a prune). On
    // a page without locks (not https) it is changed at once.
    async function locked(edit) {
        if (!navigator.locks) {
            edit();
            return;
        }
        try {
            await navigator.locks.request(storeName, () => edit());
        } catch {
            // The lock was refused: changed unguarded, as before.
            edit();
        }
    }

    // Gives back what was kept before and whether the change was,
    // which it is not when storage is off or full. The act names the
    // dismissal or snooze that the record holds, for its Undo.
    async function change(key, update) {
        let before = {};
        let act = null;
        let done = false;
        await locked(() => {
            const state = load();
            before = state[key] ?? {};
            state[key] = { ...update(before), at: Date.now() };
            act = state[key].act;
            done = save(state);
        });
        return { before, act, done };
    }

    const newAct = () => `${Date.now()}-${Math.random()}`;

    // What was last done here, in words, with its Undo if it has one;
    // it goes after a while, but not from under the pointer or the
    // focus.
    let saying = null;
    let quiet = null;
    // What is to be said once that has gone.
    const sayLater = [];

    function say(text, undo) {
        saying = { text, undo };
        const place = root()?.querySelector("[data-reminder-said]");
        if (!place) {
            return;
        }
        const words = document.createElement("span");
        words.textContent = text;
        place.replaceChildren(words);
        if (undo) {
            place.append(button("Undo", null, undo));
        }
        place.hidden = false;
        clearTimeout(quiet);
        quiet = setTimeout(hush, sayFor);
    }

    function hush(now) {
        clearTimeout(quiet);
        const place = root()?.querySelector("[data-reminder-said]");
        if (now !== true && place?.matches(":hover, :focus-within")) {
            quiet = setTimeout(hush, sayFor);
            return;
        }
        saying = null;
        if (place) {
            place.hidden = true;
            place.replaceChildren();
        }
        if (sayLater.length > 0) {
            say(sayLater.shift());
        }
        render(false);
    }

    // Says what was done to a reminder, and how to take it back.
    // until is for a snooze, which the server is told, as it is of a
    // dismissal.
    function sayDone(reminder, { before, act, done }, text, until) {
        if (!done) {
            say("This browser could not keep that, so the reminder"
                + " stays. Its storage may be off or full.");
            return;
        }
        const id = crypto.randomUUID();
        let takenBack = false;
        const told = tell(reminder.key, {
            id,
            item: reminder.itemId,
            reminder: reminder.reminderId,
            firedAt: reminder.firedAt,
            until: until ? new Date(until).toISOString() : "",
        });
        const undo = async () => {
            // Another tab may have done something newer to it, and
            // that stays.
            let newer = false;
            const { done: undone } = await change(reminder.key, kept => {
                newer = kept.act !== act;
                return newer
                    ? kept
                    : {
                        ...before,
                        takeBack: [...(kept.takeBack ?? []), id],
                    };
            });
            takenBack = !newer && undone;
            if (newer) {
                say(`'${reminder.title}' was changed in another tab since,`
                    + " so that was left as it is.");
            } else if (!undone) {
                say("This browser could not keep that, so it was not"
                    + " undone. Its storage may be off or full.", undo);
            } else {
                hush(true);
            }
            render(true);
            schedule();
            if (takenBack) {
                if (!await takeBack(reminder.key, id)) {
                    say(`'${reminder.title}' is back here, but the server`
                        + " could not be told yet, so your phone may stay"
                        + " quiet. It is tried again every minute while"
                        + " Nudge is open.");
                }
                // The server left it out of what is due until now.
                refresh();
            }
        };
        say(text, undo);
        told.then(async kept => {
            if (kept) {
                await change(reminder.key, state => state.act === act
                    ? { ...state, told: act }
                    : state);
            }
            if (kept || takenBack) {
                return;
            }
            const failed = `${text} The server could not be told, so your`
                + " phone may still ring.";
            if (saying?.undo === undo) {
                say(failed, undo);
            } else if (saying) {
                sayLater.push(failed);
            } else {
                say(failed);
            }
            render(false);
        });
    }

    // Tells the server of an Undo; its id is kept until the server has
    // answered, so that it is sent again if it could not be.
    async function takeBack(key, id) {
        const told = await tell(key, { undo: id });
        if (told) {
            await change(key, kept => ({
                ...kept,
                takeBack: kept.takeBack?.filter(other => other !== id),
            }));
        }
        return told;
    }

    async function takeBackAgain() {
        for (const [key, kept] of Object.entries(load())) {
            for (const id of kept?.takeBack ?? []) {
                await takeBack(key, id);
            }
        }
    }

    // Sends a Snooze, a Dismiss or its Undo to the server; whether it
    // was kept. Those of one firing go one after the other, so that an
    // Undo cannot overtake what it takes back.
    const telling = new Map();

    function tell(key, fields) {
        const made = performance.now();
        const sent = (telling.get(key) ?? Promise.resolve())
            .then(() => send({
                ...fields,
                ago: Math.round(performance.now() - made),
            }));
        telling.set(key, sent);
        return sent;
    }

    async function send(fields) {
        const element = root();
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), writeDeadline);
        try {
            const response = await fetch(element.dataset.answer, {
                method: "POST",
                body: new URLSearchParams({
                    __RequestVerificationToken: element.querySelector(
                        "input[name='__RequestVerificationToken']")
                        ?.value ?? "",
                    ...fields,
                }),
                redirect: "manual",
                cache: "no-store",
                // Leaving the page at once does not lose it.
                keepalive: true,
                signal: controller.signal,
            });
            return response.ok;
        } catch {
            return false;
        } finally {
            clearTimeout(timeout);
        }
    }

    // "14:30", "tomorrow at 09:00", by this computer's clock.
    function clockTime(at) {
        const date = new Date(at);
        const time = date.toLocaleTimeString("en-GB", {
            hour: "2-digit",
            minute: "2-digit",
        });
        return date.toDateString() === new Date().toDateString()
            ? time
            : `tomorrow at ${time}`;
    }

    let due = [];
    let next = null;
    let timer = null;
    let busy = false;
    let shown = "";
    let again = false;
    // The idempotency key each alert's Complete is sent with, by the
    // firing and the occurrence it is for, so that sending it twice
    // completes once, and the next occurrence gets a key of its own.
    const writeKeys = new Map();
    // Each firing whose Complete is under way ({ busy: true }) or
    // was refused or went unanswered ({ error }). Kept apart from the
    // alerts themselves, which are built again whenever what is shown
    // changes (another alert dismissed meanwhile, say), so that the
    // alert shown for the firing then still says so.
    const sending = new Map();

    const root = () => document.getElementById("reminder-alerts");

    function visible(now) {
        const state = load();
        return due.filter(reminder => {
            const kept = state[reminder.key] ?? {};
            if (kept.dismissed) {
                return false;
            }
            if (kept.until && now < kept.until) {
                return false;
            }
            // From its fire time, or the end of the latest snooze,
            // which may have been picked on the phone.
            const since = Math.max(
                kept.until ?? 0,
                Date.parse(reminder.since ?? reminder.firedAt));
            return now - since < recent;
        });
    }

    const notificationsAvailable = () => "Notification" in window;

    async function notify(reminders) {
        let fresh = [];
        await locked(() => {
            const state = load();
            fresh = reminders.filter(r => !state[r.key]?.notified);
            for (const reminder of fresh) {
                state[reminder.key] = {
                    ...(state[reminder.key] ?? {}),
                    notified: true,
                    at: Date.now(),
                };
            }
            if (fresh.length > 0) {
                save(state);
            }
        });

        if (fresh.length === 0
            || !notificationsAvailable()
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

    async function snooze(reminder, until) {
        const changed = await change(reminder.key, kept => ({
            ...kept,
            until,
            act: newAct(),
            // Notified again when it comes back.
            notified: false,
        }));
        sayDone(
            reminder,
            changed,
            `Snoozed '${reminder.title}' until ${clockTime(until)}.`,
            until);
        render(true);
        schedule();
    }

    async function dismiss(reminder) {
        const changed = await change(
            reminder.key,
            kept => ({ ...kept, dismissed: true, act: newAct() }));
        sayDone(
            reminder,
            changed,
            `Dismissed '${reminder.title}'. `
                + 'It stays in Notifications, under Missed.');
        render(true);
    }

    // Shows on the alert drawn for this firing now, if there is one,
    // whether its Complete is under way and why it failed.
    function showSending(key) {
        const alert = [...(root()?.querySelectorAll(".reminder-alert") ?? [])]
            .find(a => a.dataset.key === key);
        if (!alert) {
            return;
        }
        const state = sending.get(key) ?? {};
        for (const control of alert.querySelectorAll("button")) {
            control.disabled = state.busy === true;
        }
        const error = alert.querySelector(".error");
        error.textContent = state.error ?? "";
        error.hidden = !state.error;
    }

    async function complete(reminder) {
        const element = root();
        const token = element?.querySelector(
            "input[name='__RequestVerificationToken']")?.value;
        const write = `${reminder.key} ${reminder.occurrence}`;
        if (!writeKeys.has(write)) {
            writeKeys.set(write, crypto.randomUUID().replaceAll("-", ""));
        }
        const body = new URLSearchParams({
            __RequestVerificationToken: token ?? "",
            key: writeKeys.get(write),
            item: reminder.itemId,
            occurrence: reminder.occurrence,
        });
        sending.set(reminder.key, { busy: true });
        showSending(reminder.key);
        let error;
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), writeDeadline);
        try {
            const response = await fetch(element.dataset.complete, {
                method: "POST",
                body,
                redirect: "manual",
                cache: "no-store",
                signal: controller.signal,
            });
            const reply = response.headers.get("content-type")
                ?.includes("json")
                ? await response.json()
                : null;
            if (response.ok && reply) {
                // This page again, its query kept (a search's words),
                // with the change for the notice to offer to undo.
                const target = new URL(location.href);
                target.hash = "";
                if (reply.changeId) {
                    target.searchParams.set("change", reply.changeId);
                } else {
                    target.searchParams.delete("change");
                }
                location.assign(target);
                return;
            }
            error = reply?.error
                ?? "The item could not be completed. Reload the page"
                    + " and try again.";
        } catch {
            // Sent again with the same key, it is carried out once.
            error = controller.signal.aborted
                ? "No answer from the server: the item may or may not"
                    + " have been completed. Try again."
                : "The item could not be completed: no connection.";
        } finally {
            clearTimeout(timeout);
        }
        sending.set(reminder.key, { error });
        showSending(reminder.key);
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
            () => complete(reminder)));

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
                if (Notification.permission === "granted") {
                    say("Desktop notifications are on, while Nudge is"
                        + " open in this browser.");
                } else if (Notification.permission === "denied") {
                    say("This browser does not let Nudge show"
                        + " notifications. Allow them in its settings"
                        + " for this site.");
                }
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
            showing.map(r => [r.key, r.title, r.when, r.occurrence]),
            offer,
        ]);
        // Built again only when what it shows changes, so that a look
        // every minute does not take the focus off a button.
        if (force || signature !== shown) {
            shown = signature;
            list.replaceChildren(...showing.map(alertFor));
            for (const reminder of showing) {
                showSending(reminder.key);
            }
            if (offer) {
                list.append(offerNotifications());
            }
        }
        element.hidden = showing.length === 0 && !saying;
        notify(showing);
    }

    // Drops what is kept for firings no longer due (the item was
    // completed or rescheduled) and not written for a while, so the
    // store does not grow.
    function prune() {
        const keys = new Set(due.map(r => r.key));
        return locked(() => {
            const now = Date.now();
            const state = load();
            let dropped = false;
            for (const [key, kept] of Object.entries(state)) {
                if (!keys.has(key)
                    && !(now - (kept?.at ?? 0) < keepFor)) {
                    delete state[key];
                    dropped = true;
                }
            }
            if (dropped) {
                save(state);
            }
        });
    }

    // The next look: when the next reminder comes due, when a snooze
    // ends, or in a minute, whichever is first.
    function schedule() {
        clearTimeout(timer);
        const now = Date.now();
        let at = now + every;
        // Not one already passed: a look that keeps failing would
        // otherwise come round every second.
        const coming = next ? Date.parse(next) + 1000 : NaN;
        if (coming > now && coming < at) {
            at = coming;
        }
        for (const kept of Object.values(load())) {
            if (kept.until && kept.until > now && kept.until < at) {
                at = kept.until;
            }
        }
        timer = setTimeout(refresh, Math.max(1000, at - now));
    }

    // What the server says is due, with those it leaves out because
    // they were snoozed here, or because it has not heard of an Undo:
    // so a snooze ends here though the server is out of reach then.
    function withKept(listed) {
        const keys = new Set(listed.map(r => r.key));
        const state = load();
        const now = Date.now();
        return listed.concat(due.filter(reminder => {
            const kept = state[reminder.key];
            return !keys.has(reminder.key)
                && (kept?.until > now || kept?.takeBack?.length > 0);
        }));
    }

    // A snooze or dismissal made here, which the server had before the
    // look, gives way where it lists the reminder all the same: a
    // shorter snooze picked on the phone since, say.
    async function giveWay(listed, before) {
        const now = Date.now();
        for (const { key } of listed) {
            const { act, told, dismissed, until } = before[key] ?? {};
            if (act && told === act && (dismissed || until > now)) {
                await change(key, kept => kept.act === act
                    ? {
                        ...kept,
                        dismissed: false,
                        until: null,
                        notified: false,
                    }
                    : kept);
            }
        }
    }

    async function refresh() {
        const element = root();
        if (!element) {
            schedule();
            return;
        }
        if (busy) {
            // Asked while a look is under way (an Undo just made): look
            // again once it is done, as its answer may be from before.
            again = true;
            return;
        }
        busy = true;
        await takeBackAgain();
        const before = load();
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), deadline);
        try {
            const response = await fetch(element.dataset.source, {
                cache: "no-store",
                redirect: "manual",
                signal: controller.signal,
            });
            if (response.ok) {
                const reply = await response.json();
                due = withKept(reply.due ?? []);
                await giveWay(reply.due ?? [], before);
                next = reply.next ?? null;
                await prune();
            }
        } catch {
            // Offline, restarting, or timed out: ask again later.
        } finally {
            clearTimeout(timeout);
            busy = false;
        }
        render(false);
        if (again) {
            again = false;
            refresh();
        } else {
            schedule();
        }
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
