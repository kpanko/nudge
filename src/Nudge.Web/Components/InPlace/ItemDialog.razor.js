// The item dialog over a list (see ItemDialog.razor). Loaded before
// blazor.web.js, so that its Back and Forward handler runs before
// Blazor's: Blazor would load the list's page again on a Back from
// the dialog's history entry (the list's address with #item-<id>) to
// the list's own. Every other Back and Forward is left to Blazor.
(() => {
    const prefix = '#item-';

    let ref = null;
    let dialog = null;

    // Which ItemDialog attached, so that a late detach of one that
    // has gone (its element is then already off the page) is told
    // apart from the one now attached.
    let token = null;

    // The list's address, without the item: set when the dialog is
    // attached and again when it opens, since the list may have moved
    // to another query (a static form's ?change=) meanwhile.
    let path = null;

    // The current history entry is the dialog's: its address names
    // the item shown.
    let entry = false;

    // The entry before the dialog's is the list's, so closing goes
    // back to it rather than adding another.
    let pushed = false;

    // A close made here, not by the browser (Escape twice quickly).
    let closing = false;

    // An Open sent and not yet answered: a second click is ignored.
    let opening = false;

    // The element focused when the dialog opened, and the item shown
    // last, to put the focus back on its row when it closes.
    let opener = null;
    let lastId = null;

    const here = () => location.pathname + location.search;

    const shownId = () => location.hash.startsWith(prefix)
        ? decodeURIComponent(location.hash.slice(prefix.length))
        : null;

    const live = () => ref !== null && dialog?.isConnected === true;

    // A field being typed in is saved before the dialog closes or
    // moves on: leaving it sends its change, ahead of what follows.
    const leave = () => {
        if (dialog?.contains(document.activeElement)) {
            document.activeElement.blur();
        }
    };

    // Closed in the browser alone, when the page cannot reach the
    // server: the connection's banner and its Reload must not be
    // under the dialog.
    const drop = () => {
        if (dialog?.open) {
            closing = true;
            dialog.close();
        }
    };

    const call = (method, ...args) => {
        const sent = ref?.invokeMethodAsync(method, ...args);
        return sent ? sent.catch(drop) : Promise.resolve();
    };

    window.addEventListener('popstate', e => {
        if (!live() || here() !== path) {
            return;
        }

        const ours = history.state?.nudgeItem !== undefined;
        if (!ours && !entry) {
            return;
        }

        // Back from the dialog's entry, or Forward to it.
        e.stopImmediatePropagation();
        leave();
        entry = ours;
        pushed = ours;
        call('Follow', ours ? shownId() : null);
    });

    // A plain click on a row's title. Captured on the document: after
    // the date menu's handler on the window, which may swallow it,
    // and before Blazor's navigation, which bubbles.
    document.addEventListener('click', e => {
        if (!live()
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
        if (opening) {
            return;
        }

        opening = true;
        opener = link;
        // If the page is no longer live, the link goes to the page.
        ref.invokeMethodAsync('Open', link.dataset.openItem)
            .catch(() => { location.href = link.href; })
            .finally(() => { opening = false; });
    }, true);

    // The connection dropped (Blazor marks its banner with a class),
    // or an error ended it (Blazor shows its error banner).
    const watch = () => {
        const banner = document.getElementById('components-reconnect-modal');
        if (banner) {
            new MutationObserver(() => {
                const shown = [...banner.classList].some(
                    c => c.startsWith('components-reconnect-')
                        && c !== 'components-reconnect-hide');
                if (shown) {
                    drop();
                }
            }).observe(banner, { attributes: true, attributeFilter: ['class'] });
        }

        const error = document.getElementById('blazor-error-ui');
        if (error) {
            new MutationObserver(() => {
                if (getComputedStyle(error).display !== 'none') {
                    drop();
                }
            }).observe(error, { attributes: true, attributeFilter: ['style'] });
        }
    };

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', watch, { once: true });
    } else {
        watch();
    }

    window.nudgeItemDialog = {
        // Returns the item the address names, to open at once.
        attach(dotnet, element, id) {
            // Gone already: an enhanced navigation (Back, a click on
            // another view) replaced the page before the call came.
            // The dialog on the page now attaches on its own.
            if (!element?.isConnected) {
                return null;
            }

            ref = dotnet;
            dialog = element;
            token = id;
            path = here();
            entry = shownId() !== null;
            // A reload keeps the entry's state: pushed from the list.
            pushed = entry && history.state?.nudgeItem !== undefined;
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

        detach(id) {
            if (token === id) {
                ref = null;
                dialog = null;
                token = null;
            }
        },

        show(id, how) {
            if (!live()) {
                return;
            }

            if (!dialog.open) {
                if (!dialog.contains(document.activeElement)) {
                    opener = document.activeElement;
                }

                dialog.showModal();
                dialog.focus();
            }

            lastId = id;
            if (how === 'push' && !entry) {
                path = here();
                history.pushState(
                    { nudgeItem: id },
                    '',
                    path + prefix + encodeURIComponent(id));
                entry = true;
                pushed = true;
            } else if (how !== 'none' && entry) {
                // Not after a Back: the entry is then the list's.
                history.replaceState(
                    { nudgeItem: id },
                    '',
                    path + prefix + encodeURIComponent(id));
            }

            // An arrow disabled at the end of the list loses the focus.
            const active = document.activeElement;
            if (!dialog.contains(active) || active.disabled) {
                dialog.focus();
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

            // The focus back on the row of the item shown last, if it
            // is still in the list; else where it was.
            const row = lastId === null
                ? null
                : document.querySelector(
                    `a[data-open-item="${CSS.escape(lastId)}"]`);
            const target = row ?? (opener?.isConnected ? opener : null);
            target?.focus();
            opener = null;

            if (!back || !entry) {
                return;
            }

            entry = false;
            if (pushed) {
                pushed = false;
                history.back();
            } else {
                history.replaceState(null, '', path);
            }
        },
    };
})();
