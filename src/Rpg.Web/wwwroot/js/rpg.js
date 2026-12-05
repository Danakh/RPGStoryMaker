// Small helpers called from Blazor (JS interop). Kept in a file: the Content-Security-Policy forbids inline scripts.
window.rpg = {
    scrollToEnd: id => { const e = document.getElementById(id); if (e) e.scrollTop = e.scrollHeight; },
    copy: text => navigator.clipboard.writeText(text),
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
