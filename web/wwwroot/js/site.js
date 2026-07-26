(() => {
    "use strict";

    let workspaceScrollState = null;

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
                return;
            }

            const maximumScrollLeft =
                Math.max(0, timeline.scrollWidth - timeline.clientWidth);
            timeline.scrollLeft = state.wasAtEnd
                ? maximumScrollLeft
                : Math.min(state.scrollLeft, maximumScrollLeft);
        });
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
})();
