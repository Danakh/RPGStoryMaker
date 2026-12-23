// Texts kept by key in the browser's IndexedDB (database "soroto-demo"), for BrowserRecords.cs. Kept in a file: the
// Content-Security-Policy forbids inline scripts. A refusal (private browsing, no room left) rejects: the page plays on without it.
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
        const db = await open();
        return await new Promise((resolve, reject) => {
            const transaction = db.transaction("documents", mode);
            const asked = ask(transaction.objectStore("documents"));
            transaction.oncomplete = () => resolve(asked);
            transaction.onabort = () => reject(transaction.error);
        });
    };
    const between = (from, to) => IDBKeyRange.bound(from, to, false, true);
    return {
        // The records from a key to another (left out), in the order of their keys: given to keys() and values().
        read: (from, to) => run("readonly", store => [store.getAllKeys(between(from, to)), store.getAll(between(from, to))]),
        keys: records => records[0].result,
        values: records => records[1].result,
        // For each key: its new value or, without one, the records from it to "to" (left out) deleted.
        write: async (keys, values, to) => {
            await run("readwrite", store => keys.forEach((key, i) => values[i] === null ? store.delete(between(key, to[i])) : store.put(values[i], key)));
        }
    };
})();
