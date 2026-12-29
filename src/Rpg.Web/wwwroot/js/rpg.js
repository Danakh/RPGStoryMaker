// Small helpers called from Blazor (JS interop). Kept in a file: the Content-Security-Policy forbids inline scripts.
window.rpg = {
    scrollToEnd: id => { const e = document.getElementById(id); if (e) e.scrollTop = e.scrollHeight; },
    copy: text => navigator.clipboard.writeText(text),
    // The picture chosen in a file input, as a JPEG of at most width × height, in base64; null: none, or not a picture.
    picture: async (input, width, height) => {
        const file = input.files[0];
        if (!file) return null;
        try {
            const picture = await createImageBitmap(file);
            const scale = Math.min(1, width / picture.width, height / picture.height);
            const canvas = document.createElement("canvas");
            canvas.width = Math.max(1, Math.round(picture.width * scale));
            canvas.height = Math.max(1, Math.round(picture.height * scale));
            canvas.getContext("2d").drawImage(picture, 0, 0, canvas.width, canvas.height);
            picture.close();
            return canvas.toDataURL("image/jpeg", 0.88).split(",")[1];
        } catch {
            return null;
        } finally {
            // The same file can be chosen again.
            input.value = "";
        }
    },
    setLanguage: code => { document.documentElement.lang = code; },
    // The wheel over the map zooms it instead of scrolling the page (Blazor's own wheel events cannot prevent that: passive listeners).
    // One call a frame at most: the factor, and where the pointer is on the map (0 to 1).
    mapWheel: (map, component) => {
        let factor = 1, waiting = false, x = 0, y = 0;
        map.addEventListener("wheel", e => {
            e.preventDefault();
            const box = map.getBoundingClientRect();
            x = (e.clientX - box.left) / box.width;
            y = (e.clientY - box.top) / box.height;
            // deltaMode: pixels, lines (Firefox) or pages.
            factor *= Math.exp(-e.deltaY * [1, 33, 400][e.deltaMode] * 0.002);
            if (waiting) return;
            waiting = true;
            requestAnimationFrame(() => {
                const turned = factor;
                factor = 1;
                waiting = false;
                component.invokeMethodAsync("ZoomAt", turned, x, y).catch(() => { /* the map was closed meanwhile */ });
            });
        }, { passive: false });
    },
    // The map dragged with the mouse, a pen or a finger, once zoomed in (class "zoomed"; else a finger scrolls the page).
    mapDrag: (map, component) => {
        let last = null, dragged = false, dx = 0, dy = 0, waiting = false;
        map.addEventListener("pointerdown", e => {
            if (!e.isPrimary || e.button !== 0) return;
            dragged = false;
            last = map.classList.contains("zoomed") ? { x: e.clientX, y: e.clientY } : null;
        });
        map.addEventListener("pointermove", e => {
            if (!last || !e.isPrimary) return;
            // Released out of the page before the drag began.
            if (e.buttons === 0) { last = null; return; }
            if (!dragged) {
                // A click that trembles is still a click.
                if (Math.hypot(e.clientX - last.x, e.clientY - last.y) < 5) return;
                dragged = true;
                map.setPointerCapture(e.pointerId);
                map.classList.add("dragging");
            }
            const box = map.getBoundingClientRect();
            dx += (e.clientX - last.x) / box.width;
            dy += (e.clientY - last.y) / box.height;
            last = { x: e.clientX, y: e.clientY };
            if (waiting) return;
            waiting = true;
            requestAnimationFrame(() => {
                const x = dx, y = dy;
                dx = dy = 0;
                waiting = false;
                component.invokeMethodAsync("PanBy", x, y).catch(() => { /* the map was closed meanwhile */ });
            });
        });
        const end = e => {
            if (!e.isPrimary) return;
            last = null;
            map.classList.remove("dragging");
        };
        map.addEventListener("pointerup", end);
        map.addEventListener("pointercancel", end);
        // The click that ends a drag chooses no place.
        map.addEventListener("click", e => { if (dragged) { dragged = false; e.stopPropagation(); } }, true);
    },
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

// The pictures of the told stories, in an IndexedDB of their own (localStorage holds about 5 MB): data URLs by id.
window.rpg.pictures = {
    run: (mode, action) => new Promise((resolve, reject) => {
        const opening = indexedDB.open("soroto-story-pictures", 1);
        opening.onupgradeneeded = () => opening.result.createObjectStore("pictures");
        opening.onerror = () => reject(opening.error);
        opening.onsuccess = () => {
            try {
                const transaction = opening.result.transaction("pictures", mode);
                const request = action(transaction.objectStore("pictures"));
                transaction.oncomplete = () => { opening.result.close(); resolve(request ? request.result ?? null : null); };
                transaction.onabort = () => { opening.result.close(); reject(transaction.error); };
            } catch (error) {
                opening.result.close();
                reject(error);
            }
        };
    }),
    get: id => window.rpg.pictures.run("readonly", store => store.get(id)),
    put: async (id, picture) => { await window.rpg.pictures.run("readwrite", store => store.put(picture, id)); },
    remove: ids => window.rpg.pictures.run("readwrite", store => { ids.forEach(id => store.delete(id)); }),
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
