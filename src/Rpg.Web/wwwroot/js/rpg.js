// Small helpers called from Blazor (JS interop). Kept in a file: the Content-Security-Policy forbids inline scripts.
window.rpg = {
    scrollToEnd: id => { const e = document.getElementById(id); if (e) e.scrollTop = e.scrollHeight; },
    copy: text => navigator.clipboard.writeText(text),
    setLanguage: code => { document.documentElement.lang = code; },
    // A text offered as a file to save (game export): works in the demo too, whose API answers inside the page.
    download: (fileName, text, type) => {
        const url = URL.createObjectURL(new Blob([text], { type: type || "application/json" }));
        const link = document.createElement("a");
        link.href = url;
        link.download = fileName;
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
};

// Display settings of the player (text size, contrast), kept in the browser and applied before Blazor starts, so the page
// never shows at the wrong size first. The interface's DisplaySettings component changes them.
window.rpg.display = {
    sizes: ["normal", "large", "larger"],
    get: () => ({
        size: localStorage.getItem("soroto-text-size") || "normal",
        contrast: localStorage.getItem("soroto-contrast") === "high",
    }),
    apply: () => {
        const settings = window.rpg.display.get();
        document.documentElement.dataset.textSize = settings.size;
        document.documentElement.dataset.contrast = settings.contrast ? "high" : "normal";
    },
    set: (size, contrast) => {
        localStorage.setItem("soroto-text-size", size);
        localStorage.setItem("soroto-contrast", contrast ? "high" : "normal");
        window.rpg.display.apply();
    },
};
try { window.rpg.display.apply(); } catch { /* storage refused: default display */ }
