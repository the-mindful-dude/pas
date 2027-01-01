(() => {
    "use strict";

    function applyProductionContext() {
        const storageKey = "pas.production.generation-context";
        let context;
        try {
            const raw = sessionStorage.getItem(storageKey);
            if (!raw) return;
            context = JSON.parse(raw);
            sessionStorage.removeItem(storageKey);
        } catch {
            return;
        }
    
        if (!context || !context.projectId || !context.sceneId || !context.shotId) return;
    
        const prompt = document.getElementById("alt_prompt_textbox");
        const negativePrompt = document.getElementById("alt_negativeprompt_textbox");
        const promptRegion = document.getElementById("alt_prompt_region");
        if (!prompt || !negativePrompt || !promptRegion) return;
    
        prompt.value = context.prompt || context.creativeBrief || "";
        negativePrompt.value = context.negativePrompt || "";
        prompt.dispatchEvent(new Event("input", { bubbles: true }));
        negativePrompt.dispatchEvent(new Event("input", { bubbles: true }));
    
        const banner = document.createElement("section");
        banner.className = "production-generation-context";
        banner.setAttribute("aria-live", "polite");
        const copy = document.createElement("div");
        copy.className = "production-generation-context-copy";
        const eyebrow = document.createElement("span");
        eyebrow.className = "production-generation-context-eyebrow";
        eyebrow.textContent = "PRODUCTION SHOT";
        const title = document.createElement("strong");
        title.textContent = context.shotName || "Selected shot";
        const description = document.createElement("span");
        description.textContent = [context.projectName, context.sceneName].filter(Boolean).join(" · ");
        copy.append(eyebrow, title, description);
    
        const actions = document.createElement("div");
        actions.className = "production-generation-context-actions";
        const back = document.createElement("a");
        back.className = "production-generation-context-back";
        back.textContent = "Back to shot";
        const returnUrl = new URL("/Production", window.location.origin);
        returnUrl.searchParams.set("projectId", context.projectId);
        returnUrl.searchParams.set("sceneId", context.sceneId);
        returnUrl.searchParams.set("shotId", context.shotId);
        back.href = returnUrl.pathname + returnUrl.search;
        const clear = document.createElement("button");
        clear.type = "button";
        clear.className = "production-generation-context-clear";
        clear.textContent = "Clear shot context";
        clear.addEventListener("click", () => banner.remove());
        actions.append(back, clear);
        banner.append(copy, actions);
        promptRegion.prepend(banner);
    
    }

    if (typeof sessionReadyCallbacks !== "undefined" && Array.isArray(sessionReadyCallbacks)) {
        sessionReadyCallbacks.push(applyProductionContext);
    } else {
        let attempts = 0;
        const waitForGenerator = () => {
            if (typeof swarmHasLoaded !== "undefined" && swarmHasLoaded) {
                applyProductionContext();
            } else if (++attempts < 600) {
                window.setTimeout(waitForGenerator, 50);
            }
        };
        waitForGenerator();
    }
})();
