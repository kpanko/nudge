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

    document.addEventListener("submit", event => {
        const form = event.target;
        if (form.matches?.("form[data-send-once]")) {
            // After the form's fields have been read.
            setTimeout(() => {
                for (const button of form.querySelectorAll("button")) {
                    button.disabled = true;
                }
            });
        }
    });

    window.Blazor?.addEventListener?.("enhancedload", () => {
        for (const button of document.querySelectorAll(
            "form[data-send-once] button")) {
            button.disabled = false;
        }
    });
})();
