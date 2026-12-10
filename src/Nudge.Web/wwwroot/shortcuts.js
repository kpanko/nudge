// Keyboard shortcuts, as in Todoist (see TODOIST-REFERENCE.md,
// Keyboard shortcuts, and DECISIONS.md):
//   q           the page's capture box (the inbox's or a project's,
//               else the header's quick-add)
//   /, Ctrl K   search: the search page, or its box when there
//   Down, j     the next row       Up, k   the row before
//   e           complete the row   t       its date menu
//   Enter       open the row (the link's own Enter: see ItemDialog)
//   ?           the list of shortcuts (the layout's dialog)
// The row selected is the one holding the focus; the focus is on its
// title, which is a link. Nothing here acts while typing in a field,
// with a modifier key held (but Ctrl K), while a dialog is open, or
// while a menu is open. Listens on the document, so it works on a
// static page and on one that updates in place.
(() => {
    if (window.nudgeShortcuts) {
        return;
    }

    const rows = () => [...document.querySelectorAll('main li.item')]
        .filter(row => row.querySelector(':scope > a') !== null
            && row.getClientRects().length > 0);

    const selected = () => document.activeElement
        ?.closest?.('main li.item') ?? null;

    const select = row => {
        const link = row?.querySelector(':scope > a');
        if (link) {
            link.focus({ preventScroll: true });
            link.scrollIntoView({ block: 'nearest' });
        }
    };

    const typing = target => target instanceof Element
        && (target.isContentEditable
            || target.closest('input, textarea, select') !== null);

    // A modal dialog, the header's menu, or a date menu: each has
    // keys of its own.
    const busy = () => document.querySelector('dialog[open]') !== null
        || document.querySelector(
            "button[data-menu][aria-expanded='true']") !== null
        || document.querySelector(':popover-open') !== null;

    const nothingFocused = () => document.activeElement === null
        || document.activeElement === document.body;

    // Down or Up: from the row selected, or, with nothing selected,
    // from the top or the bottom of the list. The ends wrap, as in
    // Todoist. Arrows only move rows
    // from a row or from nowhere, so that they keep scrolling the
    // page and working a control elsewhere.
    function move(step, arrow) {
        const current = selected();
        if (arrow && !current && !nothingFocused()) {
            return false;
        }

        const all = rows();
        if (all.length === 0) {
            return false;
        }

        const at = current ? all.indexOf(current) : -1;
        const next = at < 0
            ? (step > 0 ? 0 : all.length - 1)
            : (at + step + all.length) % all.length;
        select(all[next]);
        return true;
    }

    // The watch of the last completion, if one is running.
    let watching = null;

    const stopWatching = () => {
        watching?.();
        watching = null;
    };

    // Completes the row selected, then keeps a row selected: the same
    // item if it is drawn again (a repeating item, maybe in another
    // group), else the row in its place, unless the focus has been
    // put elsewhere. Watches until the row goes, however long the
    // write takes, or until the focus moves or the page changes.
    function complete() {
        const row = selected();
        const button = row?.querySelector(':scope > form button.complete');
        if (!button || button.disabled) {
            return false;
        }

        stopWatching();
        const href = row.querySelector(':scope > a').getAttribute('href');
        const at = rows().indexOf(row);
        button.click();

        const lost = () => {
            const active = document.activeElement;
            return active === null
                || active === document.body
                || !active.isConnected;
        };

        const check = () => {
            if (row.isConnected) {
                if (!row.contains(document.activeElement) && !lost()) {
                    stopWatching();
                }
                return;
            }

            stopWatching();
            if (!lost()) {
                return;
            }

            const all = rows();
            const same = all.find(r => r.querySelector(':scope > a')
                ?.getAttribute('href') === href);
            select(same ?? all[Math.min(at, all.length - 1)]);
        };

        const observer = new MutationObserver(check);
        observer.observe(document.body, { childList: true, subtree: true });
        // The focus moving elsewhere, with nothing redrawn.
        const moved = () => setTimeout(check);
        document.addEventListener('focusin', moved);
        watching = () => {
            observer.disconnect();
            document.removeEventListener('focusin', moved);
        };
        return true;
    }

    // Opens the row's date menu, its typed box focused, as Todoist's
    // t does (see DatePanel.razor).
    function date() {
        const button = selected()?.querySelector(':scope > .when > button');
        if (!button || button.disabled) {
            return false;
        }

        button.click();
        const menu = document.getElementById(
            button.getAttribute('popovertarget'));
        menu?.querySelector('button:not(:disabled), input')?.focus();
        return true;
    }

    // The capture box in the page first: on the inbox and a project's
    // page it files where it should, and the header has none there.
    function capture() {
        const box = document.querySelector(
            'main input[data-capture-words]:not(:disabled)')
            ?? document.querySelector(
                'header input[data-capture-words]:not(:disabled)');
        if (!box) {
            return false;
        }

        box.focus();
        box.scrollIntoView({ block: 'nearest' });
        return true;
    }

    function search() {
        const box = document.querySelector('main input[data-search]');
        if (box) {
            box.focus();
            box.select();
            return true;
        }

        const link = document.querySelector('a[href="/search"]');
        if (!link) {
            return false;
        }

        // A click, so that Blazor's enhanced navigation takes it.
        link.click();
        return true;
    }

    // Opened from the header's menu, the focus cannot go back to the
    // menu's item, hidden as the menu closes: it goes to the menu's
    // button instead.
    function help(fromMenu) {
        const dialog = document.getElementById('shortcuts');
        if (!dialog) {
            return false;
        }

        const menu = fromMenu?.closest('.account')
            ?.querySelector('button[data-menu]');
        dialog.showModal();
        if (menu) {
            // The browser has put the focus back on the item by now,
            // or tried to: an element hidden keeps the focus until the
            // page is next drawn, then loses it to the body. So the
            // item's own visibility decides, not where the focus is.
            dialog.addEventListener('close', () => {
                const active = document.activeElement;
                const stranded = active === null
                    || active === document.body
                    || active === fromMenu
                    || dialog.contains(active);
                if (stranded && !fromMenu.checkVisibility()) {
                    menu.focus();
                }
            }, { once: true });
        }
        return true;
    }

    document.addEventListener('keydown', e => {
        if (e.defaultPrevented
            || e.isComposing
            || e.altKey
            || e.metaKey
            || typing(e.target)
            || busy()) {
            return;
        }

        const ctrlK = e.ctrlKey && !e.shiftKey && e.key.toLowerCase() === 'k';
        if (e.ctrlKey && !ctrlK) {
            return;
        }

        let done;
        switch (ctrlK ? '/' : e.key) {
            case 'ArrowDown': done = !e.shiftKey && move(1, true); break;
            case 'ArrowUp': done = !e.shiftKey && move(-1, true); break;
            case 'j': done = move(1, false); break;
            case 'k': done = move(-1, false); break;
            case 'e': done = complete(); break;
            case 't': done = date(); break;
            case 'q': done = capture(); break;
            case '/': done = search(); break;
            case '?': done = help(null); break;
            default: done = false;
        }

        if (done) {
            e.preventDefault();
        }
    });

    // The list's button in the header's menu.
    document.addEventListener('click', e => {
        const item = e.target instanceof Element
            ? e.target.closest('[data-shortcuts-open]')
            : null;
        if (item) {
            help(item);
        }
    });

    // Another page: what was watched has gone with it.
    window.Blazor?.addEventListener?.('enhancedload', stopWatching);

    window.nudgeShortcuts = true;
})();
