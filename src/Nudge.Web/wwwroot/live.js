// For lists that show changes made elsewhere (InPlaceView.CatchUpAsync).
//
// - rest() is asked before such a list is drawn again. It answers true
//   once the owner is not in the middle of something the redraw could
//   spoil: moving, tapping, scrolling or typing; choosing in an open
//   menu; a project's dialog; text typed in an item's editor and not
//   yet saved.
// - A row can still move just as a click lands. A click on a complete
//   button right after such a redraw is stopped if that button was not
//   there before: it was meant for the row that was.
//
// And for static pages (LiveSignal.razor): refresh() fetches the page
// again and, once the owner is at rest, puts in the new content of the
// element marked data-live-region, and nothing else.
//
// Loaded before LiveRow.razor.js, which would count that click.
(() => {
    if (window.nudgeLive) {
        return;
    }

    const selector = 'button.complete.check';
    // How long the owner must have done nothing.
    const quietMs = 400;
    // How long after a redraw a click may still be meant for the list
    // as it was.
    const unseenMs = 400;
    const lookEveryMs = 100;
    const retryMs = 30000;
    // A redraw later than this after rest() is another one.
    const soonMs = 5000;

    let activeAt = -Infinity;
    for (const name of [
        'pointermove', 'pointerdown', 'pointerup',
        'keydown', 'input', 'wheel', 'scroll',
    ]) {
        window.addEventListener(
            name,
            () => { activeAt = performance.now(); },
            { capture: true, passive: true });
    }

    // The editor's field holding text not yet sent: it is saved when it
    // is left, and until then a redraw could put other text in it.
    let unsaved = null;
    window.addEventListener('input', e => {
        if (e.target.matches?.('.editor input, .editor textarea')) {
            unsaved = e.target;
        }
    }, true);
    for (const name of ['change', 'focusout']) {
        window.addEventListener(name, () => { unsaved = null; }, true);
    }

    const inUse = () => unsaved?.isConnected
        || document.querySelector(
            ':popover-open, .project-dialog[open]') !== null;

    // Where the complete buttons were when rest() last said yes, on
    // the page rather than the screen, and when a redraw followed.
    let before = null;
    let askedAt = -Infinity;
    let drawnAt = null;

    // The item and occurrence. A row that posts a form (ItemRow.razor)
    // has a name of its own for it: LiveRow.razor.js acts on every
    // button with data-completes.
    const keyOf = button => button.dataset.completes ?? button.dataset.row;

    const place = button => {
        const box = button.getBoundingClientRect();
        return {
            key: keyOf(button),
            left: box.left + window.scrollX,
            right: box.right + window.scrollX,
            top: box.top + window.scrollY,
            bottom: box.bottom + window.scrollY,
        };
    };

    const remember = () => {
        before = [...document.querySelectorAll(selector)].map(place);
        askedAt = performance.now();
        drawnAt = null;
    };

    new MutationObserver(records => {
        if (before !== null
            && drawnAt === null
            && records.some(r => r.target.parentElement?.closest('main')
                || r.target.matches?.('main'))) {
            drawnAt = performance.now();
        }
    }).observe(document, {
        childList: true,
        subtree: true,
        attributes: true,
        attributeFilter: ['data-completes'],
    });

    window.addEventListener('click', e => {
        const button = e.target.closest?.(selector);
        if (!button || before === null) {
            return;
        }
        // Not drawn again yet, so meant for what is there; the next
        // redraw is then the click's own.
        const now = performance.now();
        if (drawnAt === null
            || drawnAt - askedAt > soonMs
            || now - drawnAt >= unseenMs) {
            before = null;
            return;
        }
        // The keyboard, or a script, names its button.
        if (e.detail === 0) {
            return;
        }

        const same = before.some(b => b.key === keyOf(button)
            && e.pageX >= b.left && e.pageX <= b.right
            && e.pageY >= b.top && e.pageY <= b.bottom);
        if (!same) {
            e.preventDefault();
            e.stopImmediatePropagation();
        }
    }, true);

    // Not while clicks are still checked against the list as it was
    // before the last redraw: the next one would forget that.
    const guarding = () => before !== null
        && drawnAt !== null
        && performance.now() - drawnAt < unseenMs;

    const atRest = () => performance.now() - activeAt >= quietMs
        && !guarding()
        && !inUse();

    const region = () => document.querySelector('[data-live-region]');

    const wait = ms => new Promise(done => setTimeout(done, ms));

    // The new content in place of the old, and the focus back on the
    // same link or button, if it is still there.
    function put(old, fresh) {
        const focused = old.contains(document.activeElement)
            ? document.activeElement
            : null;
        // A complete button by its item, as two can have one title.
        const name = ['href', 'data-row'].find(
            n => focused?.hasAttribute(n)) ?? 'aria-label';
        const value = focused?.getAttribute(name);
        remember();
        old.replaceChildren(...fresh.childNodes);
        if (value) {
            [...old.querySelectorAll(`[${name}]`)]
                .find(e => e.getAttribute(name) === value)
                ?.focus({ preventScroll: true });
        }
    }

    let stale = false;
    let refreshing = false;

    async function catchUp() {
        while (stale && region()) {
            // Several changes made together are fetched once.
            await wait(200);
            // A refusal shown in a row stays to be read.
            while (!atRest() || region()?.querySelector('.error')) {
                await wait(lookEveryMs);
            }

            const address = location.href;
            const old = region();
            stale = false;
            let page = null;
            let failed = false;
            try {
                const reply = await fetch(address, {
                    headers: { Accept: 'text/html' },
                    cache: 'no-store',
                });
                // Signed out, the reply is the sign-in page.
                failed = !reply.ok;
                if (reply.ok && !reply.redirected) {
                    page = await reply.text();
                }
            } catch {
                failed = true;
            }
            if (failed) {
                stale = true;
                await wait(retryMs);
                continue;
            }

            const fresh = page && new DOMParser()
                .parseFromString(page, 'text/html')
                .querySelector('[data-live-region]');
            if (!fresh || !old) {
                return;
            }
            if (!atRest() || location.href !== address || region() !== old) {
                stale = true;
                continue;
            }

            put(old, fresh);
        }
    }

    async function refresh() {
        stale = true;
        if (refreshing) {
            return;
        }
        refreshing = true;
        try {
            await catchUp();
        } finally {
            refreshing = false;
        }
    }

    // What was told while the connection was down never came.
    document.addEventListener('components-reconnect-state-changed', e => {
        if (e.detail?.state === 'hide' && region()) {
            refresh();
        }
    }, true);

    window.nudgeLive = {
        // A change was made somewhere. Returns at once.
        refresh() {
            refresh();
        },

        // True once the owner is at rest, false if that takes longer
        // than this many milliseconds.
        rest(longest) {
            const until = performance.now() + longest;
            return new Promise(resolve => {
                const look = () => {
                    if (atRest()) {
                        remember();
                        resolve(true);
                    } else if (performance.now() >= until) {
                        resolve(false);
                    } else {
                        setTimeout(look, lookEveryMs);
                    }
                };
                look();
            });
        },
    };
})();
