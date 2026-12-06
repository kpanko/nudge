// The item dialog over a list (see ItemDialog.razor). Loaded before
// blazor.web.js, so that its Back and Forward handler runs before
// Blazor's: Blazor would load the list's page again on a Back from
// the dialog's address (#item-<id>) to the list's.
(() => {
    const prefix = '#item-';

    let ref = null;
    let dialog = null;

    // The list's address, as when the dialog was attached.
    let path = null;

    // The dialog's address was pushed onto the history, so closing
    // goes back to the list's entry rather than adding another.
    let pushed = false;

    // A close made here, not by the browser (Escape twice quickly).
    let closing = false;

    const here = () => location.pathname + location.search;

    const shownId = () => location.hash.startsWith(prefix)
        ? decodeURIComponent(location.hash.slice(prefix.length))
        : null;

    // A field being typed in is saved before the dialog closes or
    // moves on: leaving it sends its change, ahead of what follows.
    const leave = () => {
        if (dialog?.contains(document.activeElement)) {
            document.activeElement.blur();
        }
    };

    const call = (method, ...args) =>
        ref?.invokeMethodAsync(method, ...args).catch(() => { });

    window.addEventListener('popstate', e => {
        if (!ref || here() !== path) {
            return;
        }

        e.stopImmediatePropagation();
        leave();
        const id = shownId();
        pushed = id !== null;
        call('Follow', id);
    });

    // A plain click on a row's title. Captured on the document: after
    // the date menu's handler on the window, which may swallow it,
    // and before Blazor's navigation, which bubbles.
    document.addEventListener('click', e => {
        if (!ref
            || e.defaultPrevented
            || e.button !== 0
            || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) {
            return;
        }

        const link = e.target.closest?.('a[data-open-item]');
        if (!link) {
            return;
        }

        e.preventDefault();
        // If the page is no longer live, the link goes to the page.
        ref.invokeMethodAsync('Open', link.dataset.openItem)
            .catch(() => { location.href = link.href; });
    }, true);

    window.nudgeItemDialog = {
        // Returns the item the address names, to open at once.
        attach(dotnet, element) {
            ref = dotnet;
            dialog = element;
            path = here();
            pushed = false;
            dialog.addEventListener('cancel', e => {
                e.preventDefault();
                leave();
                call('Close');
            });
            dialog.addEventListener('close', () => {
                if (closing) {
                    closing = false;
                } else {
                    call('Close');
                }
            });
            return shownId();
        },

        detach(element) {
            if (dialog === element) {
                ref = null;
                dialog = null;
            }
        },

        show(id, how) {
            if (!dialog) {
                return;
            }

            if (!dialog.open) {
                dialog.showModal();
            }

            const url = path + prefix + encodeURIComponent(id);
            if (how === 'push') {
                history.pushState(null, '', url);
                pushed = true;
            } else if (how === 'replace') {
                history.replaceState(history.state, '', url);
            }
        },

        hide(back) {
            if (!dialog) {
                return;
            }

            if (dialog.open) {
                closing = true;
                dialog.close();
            }

            if (!back) {
                return;
            }

            if (pushed) {
                pushed = false;
                history.back();
            } else if (location.hash) {
                history.replaceState(history.state, '', path);
            }
        },
    };
})();
