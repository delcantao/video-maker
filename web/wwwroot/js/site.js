(() => {
    "use strict";

    document.addEventListener("htmx:configRequest", event => {
        const token = document
            .querySelector('meta[name="csrf-token"]')
            ?.getAttribute("content");
        if (token) {
            event.detail.headers["X-CSRF-TOKEN"] = token;
        }
    });

    let workspaceScrollState = null;
    let workspaceEventSource = null;
    let workspaceEventUrl = null;
    let workspaceRefreshScheduled = false;
    let workspaceRefreshPending = false;

    const scheduleWorkspaceRefresh = () => {
        if (document.hidden) {
            workspaceRefreshPending = true;
            return;
        }

        if (workspaceRefreshScheduled) {
            return;
        }

        workspaceRefreshScheduled = true;
        window.setTimeout(() => {
            workspaceRefreshScheduled = false;
            const workspace = document.getElementById("workspace");
            if (!(workspace instanceof HTMLElement)) {
                return;
            }

            htmx.trigger(workspace, "refresh");
        }, 120);
    };

    const connectWorkspaceEvents = () => {
        const workspace = document.getElementById("workspace");
        const eventUrl = workspace?.dataset.eventsUrl;
        if (!eventUrl || typeof EventSource === "undefined") {
            workspaceEventSource?.close();
            workspaceEventSource = null;
            workspaceEventUrl = null;
            return;
        }

        if (workspaceEventSource &&
            workspaceEventUrl === eventUrl &&
            workspaceEventSource.readyState !== EventSource.CLOSED) {
            return;
        }

        workspaceEventSource?.close();
        workspaceEventUrl = eventUrl;
        workspaceEventSource = new EventSource(eventUrl);
        workspaceEventSource.addEventListener(
            "workspace",
            scheduleWorkspaceRefresh);
    };

    document.addEventListener("htmx:beforeSwap", event => {
        const target = event.detail?.target;
        if (!(target instanceof Element) || target.id !== "workspace") {
            return;
        }

        const timeline = target.querySelector(".timeline");
        if (!(timeline instanceof HTMLElement)) {
            workspaceScrollState = null;
            return;
        }

        const maximumScrollLeft =
            Math.max(0, timeline.scrollWidth - timeline.clientWidth);

        workspaceScrollState = {
            scrollLeft: timeline.scrollLeft,
            wasAtEnd: maximumScrollLeft - timeline.scrollLeft <= 8
        };
    });

    document.addEventListener("htmx:afterSwap", event => {
        const target = event.detail?.target;
        if (!workspaceScrollState ||
            !(target instanceof Element) ||
            target.id !== "workspace") {
            return;
        }

        const state = workspaceScrollState;
        workspaceScrollState = null;

        requestAnimationFrame(() => {
            const timeline = document.querySelector("#workspace .timeline");
            if (!(timeline instanceof HTMLElement)) {
                connectWorkspaceEvents();
                return;
            }

            const maximumScrollLeft =
                Math.max(0, timeline.scrollWidth - timeline.clientWidth);
            timeline.scrollLeft = state.wasAtEnd
                ? maximumScrollLeft
                : Math.min(state.scrollLeft, maximumScrollLeft);
            connectWorkspaceEvents();
        });
    });

    document.addEventListener("visibilitychange", () => {
        if (!document.hidden && workspaceRefreshPending) {
            workspaceRefreshPending = false;
            scheduleWorkspaceRefresh();
        }
    });

    document.addEventListener("htmx:responseError", event => {
        const xhr = event.detail?.xhr;
        if (!xhr) {
            return;
        }

        let message = "Não foi possível concluir a operação.";
        try {
            const payload = JSON.parse(xhr.responseText);
            message = payload.error || payload.detail || message;
        } catch {
            if (xhr.responseText) {
                message = xhr.responseText;
            }
        }

        window.alert(message);
    });

    window.addEventListener("beforeunload", () => {
        workspaceEventSource?.close();
    });

    connectWorkspaceEvents();
})();
