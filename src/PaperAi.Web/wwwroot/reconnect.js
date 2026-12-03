// Reconnection dialog of the web mode. blazor.web.js sets the state classes on the dialog and raises
// "components-reconnect-state-changed"; this script opens and closes the dialog and handles the button.
const dialog = document.getElementById("components-reconnect-modal");
const button = document.getElementById("components-reconnect-button");

dialog.addEventListener("components-reconnect-state-changed", event => {
    switch (event.detail.state) {
        case "show":
            if (!dialog.open) dialog.showModal();
            break;
        case "hide":
            dialog.close();
            break;
        case "failed":
        case "paused":
        case "resume-failed":
            if (!dialog.open) dialog.showModal();
            document.addEventListener("visibilitychange", retryWhenVisible);
            break;
        case "rejected":
            // The server is back but no longer knows this page (it was restarted): load it again.
            location.reload();
            break;
    }
});

button.addEventListener("click", retry);

async function retry() {
    document.removeEventListener("visibilitychange", retryWhenVisible);
    try {
        // true: reconnected; false: the server answered but the session is gone.
        if (!await Blazor.reconnect()) {
            location.reload();
        }
    } catch {
        // The server is still not there.
        document.addEventListener("visibilitychange", retryWhenVisible);
    }
}

async function retryWhenVisible() {
    if (document.visibilityState === "visible") {
        await retry();
    }
}
