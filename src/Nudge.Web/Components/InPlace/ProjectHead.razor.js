// The project page's Edit and Delete dialogs (see ProjectHead.razor),
// shown modal: the browser keeps the focus in one and closes it on
// Escape. Closing gives the focus to the element named when it was
// shown (the "Project options" button), since the menu it was opened
// from has closed meanwhile; not if the page has gone, as after a
// deletion.
window.nudgeModal = {
    show(dialog, returnTo) {
        if (dialog.open) {
            return;
        }

        dialog.addEventListener(
            'close',
            () => {
                if (returnTo?.isConnected) {
                    returnTo.focus();
                }
            },
            { once: true });
        dialog.showModal();
    },

    close(dialog) {
        if (dialog.open) {
            dialog.close();
        }
    },
};
