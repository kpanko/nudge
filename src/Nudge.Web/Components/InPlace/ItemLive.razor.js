// The browser tab's title, for a page that updates in place: the
// static page sets it once, and the island keeps it in step with
// the item (see ItemLive).
window.nudgeTitle = {
    set(title) {
        document.title = title;
    },
};
