// The date and time pickers (see DatePanel.razor, DateField.razor,
// TimeField.razor and DateMenu.razor). Blazor draws them and makes
// the choices; this only moves the focus and the scroll:
// - when a picker opens, its typed box takes the focus with its text
//   selected, as in Todoist (not on a touch screen, where that would
//   bring up the keyboard over the sheet), and a time list scrolls
//   to the time chosen, or to 09:00;
// - Enter in a typed box does not submit a form around it (Blazor
//   reads the box on its own keydown);
// - in a calendar the arrow keys move by a day or a week, Home and
//   End to the ends of the week, Page Up and Page Down by a month,
//   turning the month over by its own buttons when they leave it.
(() => {
    const fine = () => window.matchMedia('(pointer: fine)').matches;

    // A month turned by the keyboard, not yet drawn.
    let turning = false;

    const iso = date => {
        const pad = n => String(n).padStart(2, '0');
        return `${date.getFullYear()}-${pad(date.getMonth() + 1)}`
            + `-${pad(date.getDate())}`;
    };

    const parse = text => {
        const [y, m, d] = text.split('-').map(Number);
        return new Date(y, m - 1, d);
    };

    document.addEventListener('toggle', e => {
        const menu = e.target;
        if (e.newState !== 'open'
            || !(menu instanceof Element)
            || !menu.classList.contains('when-menu')) {
            return;
        }

        const list = menu.querySelector('.time-list');
        if (list) {
            const at = list.querySelector('.chosen')
                ?? list.querySelector('[data-time="09:00"]');
            if (at) {
                list.scrollTop = at.offsetTop - list.offsetTop
                    - (list.clientHeight - at.offsetHeight) / 2;
            }
        }

        // Not if the focus is already in the picker (a Tab pressed
        // before this event came, or the t shortcut's own focus).
        const typed = menu.querySelector('.picker-typed');
        if (typed
            && !typed.disabled
            && fine()
            && !menu.contains(document.activeElement)) {
            typed.focus({ preventScroll: true });
            typed.select();
        }
    }, true);

    document.addEventListener('keydown', e => {
        const target = e.target;
        if (!(target instanceof Element)) {
            return;
        }

        if (e.key === 'Enter'
            && !e.isComposing
            && target.matches('.picker-typed')) {
            e.preventDefault();
            return;
        }

        if (!target.matches('.calendar-grid [data-day]')
            || e.altKey || e.ctrlKey || e.metaKey) {
            return;
        }

        // A key pressed while the month is still turning would count
        // from the old one: it is dropped.
        if (turning) {
            e.preventDefault();
            return;
        }

        const from = parse(target.dataset.day);
        const to = new Date(from);
        const weekday = (from.getDay() + 6) % 7;
        switch (e.key) {
            case 'ArrowLeft': to.setDate(from.getDate() - 1); break;
            case 'ArrowRight': to.setDate(from.getDate() + 1); break;
            case 'ArrowUp': to.setDate(from.getDate() - 7); break;
            case 'ArrowDown': to.setDate(from.getDate() + 7); break;
            case 'Home': to.setDate(from.getDate() - weekday); break;
            case 'End': to.setDate(from.getDate() + 6 - weekday); break;
            case 'PageUp':
            case 'PageDown': {
                const step = e.key === 'PageUp' ? -1 : 1;
                to.setDate(1);
                to.setMonth(from.getMonth() + step);
                const last = new Date(
                    to.getFullYear(), to.getMonth() + 1, 0).getDate();
                to.setDate(Math.min(from.getDate(), last));
                break;
            }
            default: return;
        }

        e.preventDefault();
        const calendar = target.closest('.calendar');
        const want = iso(to);
        const here = calendar.querySelector(`[data-day="${want}"]`);
        if (here) {
            go(calendar, here);
            return;
        }

        // Another month: turn to it, then wait for Blazor to draw it.
        const months = (to.getFullYear() - from.getFullYear()) * 12
            + to.getMonth() - from.getMonth();
        const step = calendar.querySelector(
            `.month-step[data-step="${Math.sign(months)}"]`);
        if (!step || step.disabled) {
            return;
        }

        turning = true;
        step.click();
        let tries = 0;
        const wait = () => {
            const day = calendar.querySelector(`[data-day="${want}"]`);
            if (day) {
                turning = false;
                go(calendar, day);
            } else if (++tries < 80) {
                setTimeout(wait, 25);
            } else {
                turning = false;
                calendar.querySelector('[data-day][tabindex="0"]')?.focus();
            }
        };
        wait();
    }, true);

    // The one day Tab reaches moves with the focus.
    const go = (calendar, day) => {
        for (const other of calendar.querySelectorAll('[data-day]')) {
            other.tabIndex = other === day ? 0 : -1;
        }

        day.focus();
    };

    window.nudgePicker = {
        hide(id) {
            const menu = document.getElementById(id);
            if (menu?.matches(':popover-open')) {
                menu.hidePopover();
            }
        },
    };
})();
