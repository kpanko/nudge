// The header's menu (MainLayout.razor) and, on a phone, More in the
// bottom bar (ViewsNav.razor): a button marked data-menu opens the
// panel after it, marked data-menu-panel (app.css hides the panel
// while the button's aria-expanded is false). One menu is open at a
// time. A click outside it, a link in it, focus moving out of it,
// Escape while focus is in it, or a page brought by Blazor's
// enhanced navigation closes it. Listens on the document,
// so it works on a static page and on one that updates in place.
(() => {
    if (window.nudgeMenus) {
        return;
    }
    window.nudgeMenus = true;

    const open = () => document.querySelectorAll(
        "button[data-menu][aria-expanded='true']");

    function close(except) {
        for (const button of open()) {
            if (button !== except) {
                button.setAttribute("aria-expanded", "false");
            }
        }
    }

    document.addEventListener("click", event => {
        const target = event.target instanceof Element
            ? event.target
            : null;
        const button = target?.closest("button[data-menu]");
        if (button) {
            const opening =
                button.getAttribute("aria-expanded") !== "true";
            close(button);
            button.setAttribute("aria-expanded", String(opening));
            return;
        }

        if (!target?.closest("[data-menu-panel]")
            || target.closest("a")) {
            close();
        }
    });

    // The button and its panel, which follows it.
    const within = (button, node) => node instanceof Node
        && (button.contains(node)
            || button.nextElementSibling?.contains(node));

    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") {
            return;
        }
        // Only for a menu that holds the focus: an Escape meant for
        // something else on the page is left to it.
        const button = [...open()]
            .find(b => within(b, document.activeElement));
        if (button) {
            close();
            button.focus();
        }
    });

    document.addEventListener("focusin", event => {
        for (const button of open()) {
            if (!within(button, event.target)) {
                button.setAttribute("aria-expanded", "false");
            }
        }
    });

    window.Blazor?.addEventListener?.("enhancedload", () => close());
})();
