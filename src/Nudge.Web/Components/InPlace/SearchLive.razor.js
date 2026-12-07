// The search page's box (see SearchLive.razor). The page is sent
// rendered on the server, its box focused, and Blazor draws it again
// from nothing once the circuit is up: what was typed into the first
// box meanwhile is kept here for the new one to take. Each page that
// an enhanced navigation brings starts afresh.
(() => {
    let typed = null;

    document.addEventListener('input', e => {
        if (e.target instanceof HTMLInputElement
            && e.target.matches('input[data-search]')) {
            typed = e.target.value;
        }
    });

    Blazor.addEventListener('enhancedload', () => {
        typed = null;
    });

    window.nudgeSearch = {
        // Focuses the box, the caret at the end, and returns what was
        // typed before it was drawn, or null.
        take(box) {
            const text = typed;
            typed = null;
            if (text !== null) {
                box.value = text;
            }

            box.focus();
            const end = box.value.length;
            box.setSelectionRange(end, end);
            return text;
        },

        // Keeps the query in the address without a history entry of
        // its own, so that a reload or Back shows the same results.
        replace(url) {
            history.replaceState(history.state, '', url);
        },
    };
})();
