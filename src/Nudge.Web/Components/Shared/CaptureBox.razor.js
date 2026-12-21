// The capture box (CaptureBox.razor): shows which words at the start
// or the end of a capture are read as a date, and lets a backspace
// right after them say "this is not a date". The patterns come from
// the server (CapturePhrase.Words and EndWords), and are the ones the
// server reads the words with, so what is highlighted is what is
// saved.
//
// It also shows the tokens, read anywhere in the line as Todoist's
// Quick Add reads them (CaptureTokens on the server): #project and
// @context, by the names the server lists on the field, p1 to p4 and
// {deadline}. The date words are read from what is left once the
// tokens are cut out. While # or @ is being typed, the names that fit
// are offered in a list under the box.
//
// The words dismissed are kept on the field itself
// (data-capture-dismissed), which the server renders back after a
// refusal or a redraw, and in the hidden field a static form posts.
// In place, the component is told too (attach), and holds them.
//
// Loaded once on every page; the listeners are on the document, so
// they work for boxes drawn later, by enhanced navigation or in place.
(() => {
    if (window.nudgeCapture) {
        return;
    }

    const selector = "input[data-capture-words]";
    const components = new WeakMap();

    // As the server reads a capture (CapturePhrase): only spaces and
    // tabs are trimmed, and only A to Z lowered, so that no other
    // character trims or folds differently here and there.
    function leadingBlanks(text) {
        return /^[ \t]*/.exec(text)[0].length;
    }

    function asciiLower(text) {
        return text.replace(
            /[A-Z]/g,
            c => String.fromCharCode(c.charCodeAt(0) + 32));
    }

    // A dismissal of words at the end is kept with this mark before
    // them, as CapturePhrase.EndMark; one of words at the start, as
    // the words alone.
    const endMark = "end:";

    const priorityDigits = "1234";
    const dayWords = new RegExp(
        "^(?:today|tomorrow|(?:next[ \\t]+)?(?:sunday|monday|tuesday"
        + "|wednesday|thursday|friday|saturday))$");

    function isBlank(c) {
        return c === " " || c === "\t";
    }

    function endsWord(text, end) {
        return end === text.length || isBlank(text[end]);
    }

    // The names on the field, read once for each list the server
    // rendered.
    const nameLists = new Map();

    function names(input, kind) {
        const raw = input.dataset[kind] ?? "[]";
        let list = nameLists.get(raw);
        if (!list) {
            try {
                list = JSON.parse(raw).map(name => ({
                    name,
                    lower: asciiLower(name),
                }));
            } catch {
                list = [];
            }

            nameLists.set(raw, list);
        }

        return list;
    }

    // The longest name after the mark at i that ends a word.
    function named(text, lowered, i, list) {
        let best = null;
        for (const entry of list) {
            const end = i + 1 + entry.lower.length;
            if (entry.lower.length > 0
                && end <= text.length
                && (!best || entry.lower.length > best.lower.length)
                && lowered.startsWith(entry.lower, i + 1)
                && endsWord(text, end)) {
                best = entry;
            }
        }

        return best;
    }

    function tokenAt(input, text, lowered, i) {
        const c = text[i];
        if (c === "#" || c === "@") {
            const kind = c === "#" ? "project" : "context";
            const best = named(
                text,
                lowered,
                i,
                names(input, c === "#" ? "captureProjects" : "captureContexts"));
            return best
                ? {
                    kind,
                    start: i,
                    end: i + 1 + best.lower.length,
                    label: best.name,
                }
                : null;
        }

        if ((c === "p" || c === "P")
            && i + 1 < text.length
            && priorityDigits.includes(text[i + 1])
            && endsWord(text, i + 2)) {
            return {
                kind: "priority",
                start: i,
                end: i + 2,
                label: `p${text[i + 1]}`,
            };
        }

        if (c === "{") {
            const close = text.indexOf("}", i + 1);
            if (close < 0 || !endsWord(text, close + 1)) {
                return null;
            }

            const words = lowered
                .slice(i + 1, close)
                .replace(/^[ \t]+/, "")
                .replace(/[ \t]+$/, "");
            return dayWords.test(words)
                ? {
                    kind: "deadline",
                    start: i,
                    end: close + 1,
                    label: words,
                }
                : null;
        }

        return null;
    }

    // The capture as the server reads it (CaptureTokens.Find): its
    // tokens, and the text left once they are cut out, each with the
    // spaces and tabs after it, or, at the end, before it. The text
    // left starts after its leading blanks, and map gives the place
    // in the field of each of its characters. A line that would be
    // left with no title keeps all its words.
    function reading(input) {
        const value = input.value;
        const lowered = asciiLower(value);
        const tokens = [];
        for (let i = 0; i < value.length;) {
            const token = i === 0 || isBlank(value[i - 1])
                ? tokenAt(input, value, lowered, i)
                : null;
            if (token) {
                tokens.push(token);
                i = token.end;
            } else {
                i++;
            }
        }

        const keep = new Array(value.length).fill(true);
        for (const token of tokens) {
            let start = token.start;
            let end = token.end;
            while (end < value.length && isBlank(value[end])) {
                end++;
            }

            if (end === value.length) {
                while (start > 0 && isBlank(value[start - 1])) {
                    start--;
                }
            }

            keep.fill(false, start, end);
        }

        let rest = "";
        const map = [];
        for (let i = 0; i < value.length; i++) {
            if (keep[i] && (rest !== "" || !isBlank(value[i]))) {
                rest += value[i];
                map.push(i);
            }
        }

        if (tokens.length > 0 && rest.replace(/[ \t]+$/, "") === "") {
            return plainReading(value);
        }

        return { tokens, rest, map };
    }

    function plainReading(value) {
        const start = leadingBlanks(value);
        const map = [];
        for (let i = start; i < value.length; i++) {
            map.push(i);
        }

        return { tokens: [], rest: value.slice(start), map };
    }

    function found(read, from, to, pending, atEnd) {
        return {
            from,
            to,
            text: read.rest.slice(from, to),
            pending,
            atEnd,
        };
    }

    // The words read as a date, as the server reads them, in the
    // text left once the tokens are cut out: at the end, and only if
    // there are none there, at the start; or, with only spaces after
    // them so far, the words at the start that will be once a title
    // follows (pending). Words at the start stay in the title when
    // there are words at the end. None if the words that would be
    // read were dismissed. Places are in that text (from, to).
    function dateWords(input, read, dismissed) {
        const rest = asciiLower(read.rest);

        // The match ends with the words, after the title's last word.
        const end = new RegExp(input.dataset.captureEnd).exec(rest);
        if (end) {
            const to = end.index + end[0].length;
            return dismissed?.atEnd
                ? null
                : found(read, to - end.groups.words.length, to, false, true);
        }

        if (dismissed && !dismissed.atEnd) {
            return null;
        }

        const words = new RegExp(input.dataset.captureWords).exec(rest);
        if (words) {
            return found(read, 0, words[0].length, false, false);
        }

        const pending = new RegExp(input.dataset.capturePending).exec(rest);
        return pending
            ? found(read, 0, pending[0].length, true, false)
            : null;
    }

    // The words dismissed, and at which end, while they are still
    // there as whole words in the text left once the tokens are cut
    // out: at the start, followed by the end, a space or a tab; at
    // the end, after a space or a tab, with only spaces and tabs
    // after them.
    function dismissal(input, read) {
        const raw = input.dataset.captureDismissed ?? "";
        const atEnd = raw.startsWith(endMark);
        const bare = atEnd ? raw.slice(endMark.length) : raw;
        const words = bare
            .slice(leadingBlanks(bare))
            .replace(/[ \t]+$/, "");
        if (!words) {
            return null;
        }

        const text = asciiLower(read.rest);
        const lower = asciiLower(words);
        if (!atEnd
            && text.startsWith(lower)
            && (text.length === lower.length
                || text[lower.length] === " "
                || text[lower.length] === "\t")) {
            return { raw, atEnd };
        }

        const all = text.replace(/[ \t]+$/, "");
        const before = all.length - lower.length - 1;
        if (atEnd
            && before >= 0
            && all.endsWith(lower)
            && (all[before] === " " || all[before] === "\t")) {
            return { raw, atEnd };
        }

        // The words are no longer there: the dismissal is over.
        // In place, the component sees the same input and drops them.
        delete input.dataset.captureDismissed;
        return null;
    }

    // The places in the field of the date words: one run for each
    // stretch not broken by a token cut out of them.
    function runs(read, from, to) {
        const out = [];
        for (let k = from; k < to; k++) {
            const at = read.map[k];
            const last = out[out.length - 1];
            if (last && last.end === at) {
                last.end = at + 1;
            } else {
                out.push({ start: at, end: at + 1 });
            }
        }

        return out;
    }

    function matchMirror(input, mirror) {
        const style = getComputedStyle(input);
        const height = input.clientHeight
            - parseFloat(style.paddingTop)
            - parseFloat(style.paddingBottom);
        mirror.style.font = style.font;
        mirror.style.letterSpacing = style.letterSpacing;
        mirror.style.lineHeight = `${height}px`;
        mirror.style.padding = style.padding;
        mirror.style.borderWidth = style.borderWidth;
        mirror.scrollLeft = input.scrollLeft;
    }

    const tokenWords = {
        project: "Project",
        context: "Context",
        priority: "Priority",
        deadline: "Deadline",
    };

    function refresh(input) {
        const field = input?.closest(".capture-field");
        if (!field) {
            return;
        }

        const mirror = field.querySelector(".capture-mirror");
        const status = field.querySelector(".capture-status");
        const plain = field.querySelector("input[type=hidden]");
        const read = reading(input);
        const dismissed = dismissal(input, read);
        const date = dateWords(input, read, dismissed);

        if (plain) {
            plain.value = dismissed?.raw ?? "";
        }

        const marks = read.tokens.map(token => ({
            start: token.start,
            end: token.end,
            className: `capture-token capture-${token.kind}`,
        }));
        if (date) {
            for (const run of runs(read, date.from, date.to)) {
                marks.push({
                    ...run,
                    className: date.pending
                        ? "capture-date pending"
                        : "capture-date",
                });
            }
        }

        marks.sort((a, b) => a.start - b.start);
        field.classList.toggle("has-date", date !== null);
        field.classList.toggle("has-marks", marks.length > 0);
        suggest(input);
        if (marks.length === 0) {
            mirror.replaceChildren();
            status.textContent = "";
            return;
        }

        const value = input.value;
        const parts = [];
        let at = 0;
        for (const mark of marks) {
            parts.push(value.slice(at, mark.start));
            const span = document.createElement("span");
            span.className = mark.className;
            span.textContent = value.slice(mark.start, mark.end);
            parts.push(span);
            at = mark.end;
        }

        parts.push(value.slice(at));
        mirror.replaceChildren(...parts);
        matchMirror(input, mirror);
        const said = read.tokens.map(
            token => `${tokenWords[token.kind]}: ${token.label}.`);
        if (date) {
            const hint = " Backspace to keep it as text.";
            said.unshift(date.pending
                ? `Date once a title follows: ${date.text}.${hint}`
                : `Date: ${date.text}.${hint}`);
        }

        const message = said.join(" ");
        if (status.textContent !== message) {
            status.textContent = message;
        }
    }

    // The names offered while # or @ is typed: the mark, at the
    // start or after a space or a tab, before the caret, with the
    // start of a name or a word of one between them.
    let listCount = 0;

    function typedName(input) {
        const caret = input.selectionStart;
        if (caret === null || caret !== input.selectionEnd) {
            return null;
        }

        const value = input.value;
        for (let i = caret - 1; i >= 0; i--) {
            const c = value[i];
            if ((c === "#" || c === "@") && (i === 0 || isBlank(value[i - 1]))) {
                const query = asciiLower(value.slice(i + 1, caret));
                const list = names(
                    input,
                    c === "#" ? "captureProjects" : "captureContexts");
                const starts = list.filter(e => e.lower.startsWith(query));
                const within = query.includes(" ")
                    ? []
                    : list.filter(e => !e.lower.startsWith(query)
                        && e.lower.includes(query));
                const fits = [...starts, ...within].slice(0, 8);
                if (fits.length === 0
                    || (fits.length === 1 && fits[0].lower === query)) {
                    return null;
                }

                // What is replaced runs on to the end of the word, so
                // that a name chosen with the caret inside one is not
                // left with its tail after it.
                let end = caret;
                while (end < value.length && !isBlank(value[end])) {
                    end++;
                }

                return { mark: c, start: i, end, fits };
            }
        }

        return null;
    }

    function suggestionList(input) {
        return input.closest(".capture-field")
            ?.querySelector(".capture-suggestions");
    }

    function suggest(input) {
        const list = suggestionList(input);
        if (!list) {
            return;
        }

        const typed = document.activeElement === input
            ? typedName(input)
            : null;
        if (!typed) {
            hideSuggestions(input);
            return;
        }

        if (!list.id) {
            list.id = `capture-suggestions-${++listCount}`;
        }

        const chosen = Math.min(
            Number(list.dataset.chosen ?? 0),
            typed.fits.length - 1);
        list.dataset.chosen = String(chosen);
        list.replaceChildren(...typed.fits.map((entry, index) => {
            const item = document.createElement("li");
            item.id = `${list.id}-${index}`;
            item.setAttribute("role", "option");
            item.setAttribute("aria-selected", String(index === chosen));
            item.textContent = typed.mark + entry.name;
            item.dataset.name = entry.name;
            return item;
        }));
        list.hidden = false;
        input.setAttribute("aria-controls", list.id);
        input.setAttribute("aria-expanded", "true");
        input.setAttribute("aria-activedescendant", `${list.id}-${chosen}`);
    }

    function hideSuggestions(input) {
        const list = suggestionList(input);
        if (list && !list.hidden) {
            list.hidden = true;
            list.replaceChildren();
            delete list.dataset.chosen;
        }

        input.removeAttribute("aria-activedescendant");
        if (input.hasAttribute("aria-expanded")) {
            input.setAttribute("aria-expanded", "false");
        }
    }

    // Puts the name in place of what was typed after the mark, with
    // a space after it, and tells the page, as typing would.
    function choose(input, name) {
        const typed = typedName(input);
        if (!typed) {
            return;
        }

        const value = input.value;
        // The whole name, when it is already there, words after a
        // space and all: "#H|ome Repairs" stays one name.
        const whole = typed.start + 1 + name.length;
        const end = asciiLower(value).startsWith(asciiLower(name), typed.start + 1)
            && endsWord(value, whole)
            ? Math.max(typed.end, whole)
            : typed.end;
        const after = value.slice(end);
        const space = isBlank(after[0] ?? "") ? "" : " ";
        const text = typed.mark + name + space;
        input.value = value.slice(0, typed.start) + text + after;
        const caret = typed.start + text.length + (space ? 0 : 1);
        input.setSelectionRange(caret, caret);
        hideSuggestions(input);
        input.dispatchEvent(new Event("input", { bubbles: true }));
    }

    document.addEventListener("keydown", event => {
        const input = event.target;
        if (!input.matches?.(selector) || event.isComposing) {
            return;
        }

        const list = suggestionList(input);
        if (!list || list.hidden) {
            return;
        }

        const count = list.children.length;
        const chosen = Number(list.dataset.chosen ?? 0);
        if (event.key === "ArrowDown" || event.key === "ArrowUp") {
            event.preventDefault();
            const step = event.key === "ArrowDown" ? 1 : count - 1;
            list.dataset.chosen = String((chosen + step) % count);
            suggest(input);
        } else if (event.key === "Enter" || event.key === "Tab") {
            event.preventDefault();
            choose(input, list.children[chosen].dataset.name);
        } else if (event.key === "Escape") {
            event.preventDefault();
            hideSuggestions(input);
        }
    }, true);

    // pointerdown, not click: the box keeps the focus.
    document.addEventListener("pointerdown", event => {
        const item = event.target.closest?.(".capture-suggestions li");
        if (!item) {
            return;
        }

        event.preventDefault();
        const input = item.closest(".capture-field")
            .querySelector(selector);
        choose(input, item.dataset.name);
    });

    document.addEventListener("focusout", event => {
        if (event.target.matches?.(selector)) {
            hideSuggestions(event.target);
        }
    });

    function refreshAll() {
        document.querySelectorAll(selector).forEach(refresh);
    }

    function dismiss(input, words) {
        input.dataset.captureDismissed = words;
        refresh(input);
        const component = components.get(input);
        if (component) {
            component.invokeMethodAsync("Dismiss", words)
                .catch(() => { });
        }
    }

    document.addEventListener("input", event => {
        if (event.target.matches?.(selector)) {
            refresh(event.target);
        }
    });

    // beforeinput, not keydown: a phone keyboard sends no key name
    // for its backspace, but does say it deletes backwards.
    document.addEventListener("beforeinput", event => {
        const input = event.target;
        // A backspace that cannot be cancelled, or one inside an IME
        // composition, goes through as typed, and nothing is kept.
        if (event.inputType !== "deleteContentBackward"
            || !event.cancelable
            || event.isComposing
            || !input.matches?.(selector)
            || input.selectionStart !== input.selectionEnd) {
            return;
        }

        // The words read now: dismissing them takes the place of any
        // dismissed before, which are not read while these are.
        const read = reading(input);
        const date = dateWords(input, read, dismissal(input, read));
        const end = date ? read.map[date.to - 1] + 1 : 0;
        const caret = input.selectionStart;
        if (date
            && caret >= end
            && /^[ \t]*$/.test(input.value.slice(end, caret))) {
            event.preventDefault();
            dismiss(input, date.atEnd ? endMark + date.text : date.text);
        }
    });

    // The text scrolls under the mirror in a long line. A caret moved
    // by a key or a click may leave a name being typed, or come back
    // to one.
    for (const type of ["scroll", "keyup", "click", "select"]) {
        document.addEventListener(type, event => {
            if (event.target.matches?.(selector)) {
                if (type === "click"
                    || (type === "keyup"
                        && ["ArrowLeft", "ArrowRight", "Home", "End"]
                            .includes(event.key))) {
                    suggest(event.target);
                }

                const mirror = event.target
                    .closest(".capture-field")
                    .querySelector(".capture-mirror");
                mirror.scrollLeft = event.target.scrollLeft;
            }
        }, true);
    }

    window.nudgeCapture = {
        attach(input, component) {
            components.set(input, component);
            refresh(input);
        },
        refresh,
    };

    window.addEventListener("resize", refreshAll);
    window.Blazor?.addEventListener?.("enhancedload", refreshAll);
    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", refreshAll);
    } else {
        refreshAll();
    }
})();
