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
    // from the top or the bottom of the list. Arrows only move rows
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
            : Math.min(Math.max(at + step, 0), all.length - 1);
        select(all[next]);
        return true;
    }

    // Completes the row selected, then keeps a row selected: the row
    // in its place if it leaves the list, or itself if it stays (a
    // repeating item), unless the focus has been put elsewhere.
    function complete() {
        const row = selected();
        const button = row?.querySelector(':scope > form button.complete');
        if (!button || button.disabled) {
            return false;
        }

        const at = rows().indexOf(row);
        button.click();
        let tries = 0;
        const step = () => {
            const active = document.activeElement;
            const lost = active === null
                || active === document.body
                || !active.isConnected;
            if (!row.isConnected) {
                if (lost) {
                    const all = rows();
                    select(all[Math.min(at, all.length - 1)]);
                }
                return;
            }

            if (row.contains(active) || lost) {
                if (++tries < 60) {
                    setTimeout(step, 50);
                }
            }
        };
        setTimeout(step, 50);
        return true;
    }

    // Opens the row's date menu, its first choice focused.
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

    function help() {
        const dialog = document.getElementById('shortcuts');
        if (!dialog) {
            return false;
        }

        dialog.showModal();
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
            case '?': done = help(); break;
            default: done = false;
        }

        if (done) {
            e.preventDefault();
        }
    });

    // The list's button in the header's menu.
    document.addEventListener('click', e => {
        if (e.target instanceof Element
            && e.target.closest('[data-shortcuts-open]')) {
            help();
        }
    });

    window.nudgeShortcuts = true;
})();
