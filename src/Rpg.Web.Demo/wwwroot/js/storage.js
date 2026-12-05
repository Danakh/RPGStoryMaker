// The demo's documents in the browser's IndexedDB (database "soroto-demo", one entry per rule system). Kept in a file: the
// Content-Security-Policy forbids inline scripts. Every failure (private browsing, storage refused) resolves quietly: the games
// then last as long as the page.
window.sorotoDemoStore = (() => {
    let database = null;
    const open = () => database ??= new Promise((resolve, reject) => {
        const request = indexedDB.open("soroto-demo", 1);
        request.onupgradeneeded = () => request.result.createObjectStore("documents");
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
    const run = async (mode, action) => {
        const db = await open();
        return await new Promise((resolve, reject) => {
            const transaction = db.transaction("documents", mode);
            const request = action(transaction.objectStore("documents"));
            transaction.oncomplete = () => resolve(request.result);
            transaction.onerror = () => reject(transaction.error);
            transaction.onabort = () => reject(transaction.error);
        });
    };
    return {
        // The saved text, else the copy an older demo left in localStorage (moved here once read), else null.
        load: async (key, legacyKey) => {
            try {
                const value = await run("readonly", store => store.get(key));
                if (value !== undefined && value !== null)
                    return value;
            } catch {
                return null;
            }
            try {
                const legacy = localStorage.getItem(legacyKey);
                if (legacy !== null) {
                    await run("readwrite", store => store.put(legacy, key));
                    localStorage.removeItem(legacyKey);
                }
                return legacy;
            } catch {
                return null;
            }
        },
        // Writes are queued in order by IndexedDB (same object store): the last one wins.
        save: async (key, value) => {
            try {
                await run("readwrite", store => store.put(value, key));
                return true;
            } catch {
                return false;
            }
        }
    };
})();
