// The rows' complete buttons (LiveRow.razor). Every click on one
// counts, and shows at once: the ring is filled (data-clicked) until
// the row goes, moves to its next occurrence or shows an error.
//
// - A click made before the page is live (data-waits), when Blazor
//   would not see it, is kept and made again once it is.
// - One made as the connection dropped is made again when it is back.
//   The server takes each occurrence once, so it cannot count twice.
// - The second click of a double click is stopped: by then the next
//   row may have moved up under the pointer, or a repeating item may
//   show its next occurrence.
//
// Loaded before blazor.web.js, so that it sees clicks made while
// Blazor loads. Listens on the window, before Blazor and the menus.
(() => {
    if (window.nudgeCompletes) {
        return;
    }
    window.nudgeCompletes = true;

    const selector = 'button[data-completes]';
    // A second click this soon after the last is a double click's.
    const doubleMs = 500;
    // One this soon after the list was drawn again was meant for what
    // was there before.
    const unseenMs = 400;
    // How far apart two clicks of a double click can be, in pixels.
    const near = 10;

    // By the item and occurrence clicked: the button, and whether the
    // click is still to be given to Blazor.
    const clicked = new Map();
    let last = null;
    let settledAt = -Infinity;
    let replaying = false;

    const buttonsFor = key =>
        document.querySelectorAll(`button[data-completes="${key}"]`);

    const samePlace = (e, button) => {
        // The keyboard, or a script such as the e shortcut.
        if (e.detail === 0 || last.keyboard) {
            return button === last.button;
        }
        return Math.hypot(e.clientX - last.x, e.clientY - last.y) < near;
    };

    window.addEventListener('click', e => {
        const button = e.target.closest?.(selector);
        if (!button || replaying) {
            return;
        }

        const now = performance.now();
        const second = last !== null
            && samePlace(e, button)
            && (now - last.at < doubleMs || now - settledAt < unseenMs);
        last = {
            at: now,
            x: e.clientX,
            y: e.clientY,
            keyboard: e.detail === 0,
            button,
        };
        const waits = button.hasAttribute('data-waits');
        if (second || waits) {
            e.preventDefault();
            e.stopImmediatePropagation();
        }
        if (second) {
            return;
        }

        const key = button.dataset.completes;
        clicked.set(key, { button, kept: waits });
        button.setAttribute('data-clicked', '');
    }, true);

    function again(button) {
        replaying = true;
        try {
            button.click();
        } finally {
            replaying = false;
        }
    }

    // After the page has been drawn again: gives Blazor the clicks
    // kept for it, and stops showing those that are answered.
    function settle() {
        const now = performance.now();
        for (const [key, click] of clicked) {
            const buttons = [...buttonsFor(key)];
            const failed = buttons.some(
                b => b.parentElement.querySelector('.error'));
            // Between the page as first sent and the live one there
            // are no rows for a moment, so a kept click waits for the
            // live list before its item is taken to have gone.
            const gone = !buttons.length
                && (!click.kept || document.querySelector('[data-live]'));
            if (gone || (!click.kept && failed)) {
                clicked.delete(key);
                settledAt = now;
                continue;
            }

            const live = buttons.find(b => !b.hasAttribute('data-waits'));
            if (click.kept && live) {
                click.kept = false;
                click.button = live;
                again(live);
            }
        }

        // The buttons may be new, or show another occurrence.
        for (const button of document.querySelectorAll(selector)) {
            const shown = clicked.has(button.dataset.completes);
            if (button.hasAttribute('data-clicked') !== shown) {
                button.toggleAttribute('data-clicked', shown);
            }
        }
    }

    new MutationObserver(() => {
        if (clicked.size > 0) {
            settle();
        }
    }).observe(document, {
        childList: true,
        subtree: true,
        attributes: true,
        attributeFilter: ['data-completes', 'data-waits'],
    });

    // Blazor says so on its reconnect element, which bubbles.
    document.addEventListener('components-reconnect-state-changed', e => {
        if (e.detail?.state !== 'hide') {
            return;
        }
        for (const [key, click] of clicked) {
            // The same button, not another row of the same item: the
            // server knows a click made twice by the row it is on.
            if (!click.kept
                && click.button.isConnected
                && click.button.dataset.completes === key) {
                again(click.button);
            }
        }
    }, true);
})();
