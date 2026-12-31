// Soroto opens without a network: the page's own files are kept as they are used, and the last ones serve when the network does
// not answer. With a network, a new version shows at once: only the files with a fingerprint in their name are served without
// asking. The models are other addresses, which this never touches; the games are in IndexedDB, not here.
const kept = "soroto-page-1";
const home = self.registration.scope;
const fingerprint = /\.[a-z0-9]{10}(\.[a-z0-9]+)$/;

self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", e => e.waitUntil((async () => {
    for (const name of await caches.keys())
        if (name.startsWith("soroto-page-") && name !== kept) await caches.delete(name);
    await clients.claim();
})()));

async function keep(address, response) {
    if (!response.ok || response.type !== "basic") return;
    try {
        const cache = await caches.open(kept);
        await cache.put(address, response);
        if (!fingerprint.test(address)) return;
        // The same file of an older version is of no use any more.
        const name = address.replace(fingerprint, "$1");
        for (const { url } of await cache.keys())
            if (url !== address && fingerprint.test(url) && url.replace(fingerprint, "$1") === name) await cache.delete(url);
    } catch { /* No room: the page goes on with the network. */ }
}

async function answer(e, address, request) {
    const cache = await caches.open(kept);
    if (fingerprint.test(address)) {
        const known = await cache.match(address);
        if (known) return known;
    }
    try {
        const response = await fetch(request);
        e.waitUntil(keep(address, response.clone()));
        return response;
    } catch (error) {
        const known = await cache.match(address);
        if (known) return known;
        throw error;
    }
}

self.addEventListener("fetch", e => {
    const { request } = e, address = request.url.split(/[?#]/)[0];
    if (request.method !== "GET" || !address.startsWith(home)) return;
    // Every address of the application is the same page (play/…, library/…).
    if (request.mode === "navigate") {
        e.respondWith((async () => {
            try {
                const response = await fetch(request);
                if (address === home) e.waitUntil(keep(home, response.clone()));
                return response;
            } catch (error) {
                const page = await (await caches.open(kept)).match(home);
                if (page) return page;
                throw error;
            }
        })());
        return;
    }
    // Scripts and styles have no fingerprint: the browser would go on with older ones for days.
    const asks = /\.(js|css|json)$/.test(address) && !fingerprint.test(address);
    e.respondWith(answer(e, address, asks ? new Request(request, { cache: "no-cache" }) : request));
});

self.addEventListener("message", e => {
    const files = e.data?.keep;
    if (!Array.isArray(files)) return;
    e.waitUntil((async () => {
        const cache = await caches.open(kept);
        for (const file of new Set(files.map(f => f.split(/[?#]/)[0]))) {
            if (!file.startsWith(home) || await cache.match(file)) continue;
            try { await keep(file, await fetch(file)); } catch { /* Kept another time. */ }
        }
    })());
});
