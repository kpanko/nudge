// The capture box (CaptureBox.razor): shows which words at the start
// or the end of a capture are read as a date, and lets a backspace
// right after them say "this is not a date". The patterns come from
// the server (CapturePhrase.Words and EndWords), and are the ones the
// server reads the words with, so what is highlighted is what is
// saved.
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

    function found(value, from, to, pending) {
        return {
            start: from,
            end: to,
            text: value.slice(from, to),
            pending,
        };
    }

    // The words read as a date: at the start, as the server tries
    // first, then at the end. Or, with only spaces after them so far,
    // the words at the start that will be once a title follows
    // (pending).
    function dateWords(input) {
        const value = input.value;
        const start = leadingBlanks(value);
        const rest = asciiLower(value.slice(start));
        const words = new RegExp(input.dataset.captureWords).exec(rest);
        if (words) {
            return found(value, start, start + words[0].length, false);
        }

        // The match ends with the words, after the title's last word.
        const end = new RegExp(input.dataset.captureEnd).exec(rest);
        if (end) {
            const to = start + end.index + end[0].length;
            return found(value, to - end.groups.words.length, to, false);
        }

        const pending = new RegExp(input.dataset.capturePending)
            .exec(rest);
        return pending
            ? found(value, start, start + pending[0].length, true)
            : null;
    }

    // Still dismissed while the text starts or ends with the words as
    // whole words: at the start, followed by the end, a space or a
    // tab; at the end, after a space or a tab, with only spaces and
    // tabs after them.
    function dismissedWords(input) {
        const raw = input.dataset.captureDismissed ?? "";
        const words = raw
            .slice(leadingBlanks(raw))
            .replace(/[ \t]+$/, "");
        if (!words) {
            return null;
        }

        const value = input.value;
        const text = asciiLower(value.slice(leadingBlanks(value)));
        const lower = asciiLower(words);
        if (text.startsWith(lower)
            && (text.length === lower.length
                || text[lower.length] === " "
                || text[lower.length] === "\t")) {
            return words;
        }

        const all = text.replace(/[ \t]+$/, "");
        const before = all.length - lower.length - 1;
        if (before >= 0
            && all.endsWith(lower)
            && (all[before] === " " || all[before] === "\t")) {
            return words;
        }

        // The words are no longer there: the dismissal is over.
        // In place, the component sees the same input and drops them.
        delete input.dataset.captureDismissed;
        return null;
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

    function refresh(input) {
        const field = input?.closest(".capture-field");
        if (!field) {
            return;
        }

        const mirror = field.querySelector(".capture-mirror");
        const status = field.querySelector(".capture-status");
        const plain = field.querySelector("input[type=hidden]");
        const dismissed = dismissedWords(input);
        const date = dismissed ? null : dateWords(input);

        if (plain) {
            plain.value = dismissed ?? "";
        }

        field.classList.toggle("has-date", date !== null);
        if (!date) {
            mirror.replaceChildren();
            status.textContent = "";
            return;
        }

        const words = document.createElement("span");
        words.className = date.pending
            ? "capture-date pending"
            : "capture-date";
        words.textContent = input.value.slice(date.start, date.end);
        mirror.replaceChildren(
            input.value.slice(0, date.start),
            words,
            input.value.slice(date.end));
        matchMirror(input, mirror);
        const message = date.pending
            ? `Date once a title follows: ${date.text}.`
                + " Backspace to keep it as text."
            : `Date: ${date.text}. Backspace to keep it as text.`;
        if (status.textContent !== message) {
            status.textContent = message;
        }
    }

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
            || input.selectionStart !== input.selectionEnd
            || dismissedWords(input)) {
            return;
        }

        const date = dateWords(input);
        const caret = input.selectionStart;
        if (date
            && caret >= date.end
            && /^[ \t]*$/.test(input.value.slice(date.end, caret))) {
            event.preventDefault();
            dismiss(input, date.text);
        }
    });

    // The text scrolls under the mirror in a long line.
    for (const type of ["scroll", "keyup", "click", "select"]) {
        document.addEventListener(type, event => {
            if (event.target.matches?.(selector)) {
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
