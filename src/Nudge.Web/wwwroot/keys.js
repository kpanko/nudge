// The API keys page (Keys.razor). A button marked data-copy copies the
// field with that id and says so. A form marked data-send-once cannot
// be sent again while it is being answered: a second answer would take
// the place of the first, and with it the only sight of the new key.
// Listens on the document, so it works after enhanced navigation too.
(() => {
    if (window.nudgeKeys) {
        return;
    }
    window.nudgeKeys = true;

    const saidFor = 2000;
    const answerDeadline = 10000;

    async function copy(field) {
        try {
            await navigator.clipboard.writeText(field.value);
            return true;
        } catch {
            // Refused by the browser: the older way.
            field.focus();
            field.select();
            return document.execCommand("copy");
        }
    }

    document.addEventListener("click", async event => {
        const button = event.target instanceof Element
            ? event.target.closest("button[data-copy]")
            : null;
        const field = button
            && document.getElementById(button.dataset.copy);
        if (!field || button.dataset.label) {
            return;
        }

        button.dataset.label = button.textContent;
        button.textContent = await copy(field)
            ? "Copied"
            : "Not copied: select it";
        setTimeout(() => {
            button.textContent = button.dataset.label;
            delete button.dataset.label;
        }, saidFor);
    });

    // Marked at once, and before Blazor sees the event: on a slow
    // computer a double click's second click comes before any timer.
    const sending = new WeakSet();

    document.addEventListener("submit", event => {
        const form = event.target;
        if (!form.matches?.("form[data-send-once]")) {
            return;
        }
        if (sending.has(form)) {
            event.preventDefault();
            event.stopImmediatePropagation();
            return;
        }
        sending.add(form);
        // The key may have been made all the same, so the form is not
        // offered again: it says to reload. A late answer still takes
        // its place.
        setTimeout(() => {
            if (sending.has(form)) {
                form.querySelector("[data-unanswered]").hidden = false;
            }
        }, answerDeadline);
    }, true);

    // The answer is on the page.
    window.Blazor?.addEventListener?.("enhancedload", () => {
        for (const form of document.querySelectorAll(
            "form[data-send-once]")) {
            sending.delete(form);
        }
    });
})();
