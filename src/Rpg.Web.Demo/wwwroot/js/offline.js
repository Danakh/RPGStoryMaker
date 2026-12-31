// Keeps the page for when there is no network (service-worker.js). Without it, or refused by the browser, the page works as before.
(() => {
    if (!("serviceWorker" in navigator)) return;
    navigator.serviceWorker.register(new URL("service-worker.js", document.baseURI)).catch(() => { });
    // On the first visit the page loads before the service worker is there: it is told what was loaded without it.
    if (navigator.serviceWorker.controller) return;
    performance.setResourceTimingBufferSize(2000);
    new PerformanceObserver(list => {
        const files = list.getEntries().map(e => e.name).filter(name => name.startsWith(document.baseURI));
        navigator.serviceWorker.ready.then(worker => worker.active.postMessage({ keep: [document.baseURI, ...files] })).catch(() => { });
    }).observe({ type: "resource", buffered: true });
})();
