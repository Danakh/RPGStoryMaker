// Small helpers called from Blazor (JS interop). Kept in a file: the Content-Security-Policy forbids inline scripts.
window.rpg = {
    scrollToEnd: id => { const e = document.getElementById(id); if (e) e.scrollTop = e.scrollHeight; },
    copy: text => navigator.clipboard.writeText(text)
};
