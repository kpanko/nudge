// The rows' quick date menus (see DateMenu.razor). The browser closes
// a menu on a click or tap outside it, but lets that click go on to
// whatever is underneath, which could complete a row or follow a
// link; and a double click on a choice would land its second click
// under the closed menu. Both clicks are stopped here, before the
// page (or Blazor) sees them.
(() => {
    // How long after a choice a second click (a click whose count is
    // two or more) is taken as that choice's.
    const quietMs = 600;

    let swallow = false;
    let quietUntil = 0;

    const openMenu = () => document.querySelector('.when-menu:popover-open');

    // In the menu, or its own button, which closes it as it should.
    const belongs = (menu, target) =>
        menu.contains(target)
        || target.closest?.(`[popovertarget="${menu.id}"]`) !== null;

    window.addEventListener('pointerdown', e => {
        const menu = openMenu();
        swallow = menu !== null && !belongs(menu, e.target);
    }, true);

    window.addEventListener('click', e => {
        const menu = openMenu();
        if (menu
            && menu.contains(e.target)
            && e.target.closest('button[popovertargetaction="hide"]')) {
            quietUntil = performance.now() + quietMs;
            return;
        }

        const second = e.detail >= 2 && performance.now() < quietUntil;
        if (swallow || (!menu && second)) {
            swallow = false;
            e.preventDefault();
            e.stopImmediatePropagation();
        }
    }, true);

    window.nudgeDateMenu = {
        // The date button after this one on the page (or before it,
        // for the last), to take the focus if this row goes.
        next(id) {
            const buttons = [...document.querySelectorAll('.when-button')];
            const at = buttons.findIndex(b => b.id === id);
            const other = buttons[at + 1] ?? buttons[at - 1];
            return other?.id ?? null;
        },

        // Puts the focus back on the row's date button once the list
        // has been drawn again (a row moved or removed loses it), or
        // on the next row's if the row has gone. Stops if the owner
        // has put the focus somewhere else meanwhile.
        focus(id, next) {
            let tries = 0;
            let steady = 0;
            const step = () => {
                const target = document.getElementById(id)
                    ?? (next ? document.getElementById(next) : null);
                const active = document.activeElement;
                const lost = !active
                    || active === document.body
                    || active.closest('.when-menu') !== null;
                if (target && active === target) {
                    steady++;
                } else if (target && lost) {
                    target.focus();
                    steady = 0;
                } else if (!lost) {
                    return;
                }

                if (steady < 6 && ++tries < 60) {
                    setTimeout(step, 50);
                }
            };
            step();
        },
    };
})();
