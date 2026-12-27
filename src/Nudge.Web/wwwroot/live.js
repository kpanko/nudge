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
// Loaded before LiveRow.razor.js, which would count that click.
(() => {
    if (window.nudgeLive) {
        return;
    }

    const selector = 'button[data-completes]';
    // How long the owner must have done nothing.
    const quietMs = 400;
    // How long after a redraw a click may still be meant for the list
    // as it was.
    const unseenMs = 400;
    const lookEveryMs = 100;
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

    const atRest = () =>
        performance.now() - activeAt >= quietMs && !inUse();

    // Where the complete buttons were when rest() last said yes, on
    // the page rather than the screen, and when a redraw followed.
    let before = null;
    let askedAt = -Infinity;
    let drawnAt = null;

    const place = button => {
        const box = button.getBoundingClientRect();
        return {
            key: button.dataset.completes,
            left: box.left + window.scrollX,
            right: box.right + window.scrollX,
            top: box.top + window.scrollY,
            bottom: box.bottom + window.scrollY,
        };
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

        const same = before.some(b => b.key === button.dataset.completes
            && e.pageX >= b.left && e.pageX <= b.right
            && e.pageY >= b.top && e.pageY <= b.bottom);
        if (!same) {
            e.preventDefault();
            e.stopImmediatePropagation();
        }
    }, true);

    window.nudgeLive = {
        // True once the owner is at rest, false if that takes longer
        // than this many milliseconds.
        rest(longest) {
            const until = performance.now() + longest;
            return new Promise(resolve => {
                const look = () => {
                    if (atRest()) {
                        before = [...document.querySelectorAll(selector)]
                            .map(place);
                        askedAt = performance.now();
                        drawnAt = null;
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
