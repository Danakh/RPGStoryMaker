// Texts kept by key in the browser's IndexedDB (database "soroto-demo"), for BrowserRecords.cs. Kept in a file: the
// Content-Security-Policy forbids inline scripts. A refusal (private browsing, no room left) rejects: the page plays on without it
// and tells the player (BrowserStorage.cs).
window.sorotoRecords = (() => {
    let database = null;
    const open = () => database ??= new Promise((resolve, reject) => {
        const request = indexedDB.open("soroto-demo", 1);
        request.onupgradeneeded = () => request.result.createObjectStore("documents");
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
    // One transaction: everything asked in it is done, or nothing.
    const run = async (mode, ask) => {
        const opening = open();
        try {
            const db = await opening;
            return await new Promise((resolve, reject) => {
                const transaction = db.transaction("documents", mode);
                const asked = ask(transaction.objectStore("documents"));
                transaction.oncomplete = () => resolve(asked);
                transaction.onabort = () => reject(transaction.error);
            });
        } catch (error) {
            // Opened again for the next one: a browser may have closed it (Safari does, in the background), or refused it for a time.
            if (database === opening) {
                database = null;
                opening.then(db => db.close(), () => { });
            }
            throw error;
        }
    };
    const leaving = event => { event.preventDefault(); event.returnValue = ""; };
    const between = (from, to) => IDBKeyRange.bound(from, to, false, true);
    return {
        // The records from a key to another (left out), in the order of their keys: given to keys() and values().
        read: (from, to) => run("readonly", store => [store.getAllKeys(between(from, to)), store.getAll(between(from, to))]),
        keys: records => records[0].result,
        values: records => records[1].result,
        // For each key: its new value or, without one, the records from it to "to" (left out) deleted.
        write: async (keys, values, to) => {
            await run("readwrite", store => keys.forEach((key, i) => values[i] === null ? store.delete(between(key, to[i])) : store.put(values[i], key)));
        },
        // Whether the browser promised not to clear what the page keeps, once asked to if "ask": 1 yes, 0 no, -1 it cannot say.
        kept: async ask => {
            const storage = navigator.storage;
            if (!storage?.persisted || !storage.persist) return -1;
            return await storage.persisted() || ask && await storage.persist() ? 1 : 0;
        },
        // Once a week at most: Firefox puts the question to the player each time.
        timeToAsk: () => {
            try {
                const now = Date.now();
                if (now - Number(localStorage.getItem("soroto-keep-asked")) < 7 * 24 * 3600 * 1000) return false;
                localStorage.setItem("soroto-keep-asked", String(now));
                return true;
            } catch {
                return false;
            }
        },
        holdPage: hold => hold ? addEventListener("beforeunload", leaving) : removeEventListener("beforeunload", leaving)
    };
})();
