// What the play page keeps in sight. A file of its own: browsers keep scripts for days, and a page must not call what an older one lacks.
window.rpgPlay = (() => {
    // Where the last call left the page: further up, the player has gone back to read.
    let left = 0;

    // On a phone the story has no scrollbar of its own: the page scrolls (app.css).
    const pageScrolls = log => getComputedStyle(log).overflowY === "visible";

    // The end of the story, with the dice or the ideas that follow it, just above the input.
    const toEnd = log => {
        const story = log.parentElement;
        const last = [log, ...story.querySelectorAll(":scope > :is(.remaining, .pending-rolls, .error)")].at(-1);
        const input = story.querySelector(":scope > .player-input");
        scrollTo(0, scrollY + last.getBoundingClientRect().bottom - innerHeight + (input ? input.offsetHeight : 0) + 8);
        left = scrollY;
    };

    // ----- Arrow keys: from a button to the nearest one that way, inside what is marked data-arrows (a fight, a map, a sheet, tabs) -----
    const ways = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
    const reachable = "button:not(:disabled), summary, a[href], [tabindex]:not(.battle-map-frame)";
    const middle = e => { const b = e.getBoundingClientRect(); return [b.left + b.width / 2, b.top + b.height / 2, b.width && b.height]; };

    // Where the keyboard was in a fight's buttons: they are off during a turn, and the browser forgets.
    let place = null;

    document.addEventListener("keydown", e => {
        const way = ways[e.key], here = e.target;
        if (!way || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || here.matches("input, select, textarea")) return;
        const zone = here.closest("[data-arrows]");
        if (!zone) return;
        // The map itself, once a spell waits for its square: into it.
        if (here === zone) {
            const first = zone.querySelector("[tabindex='0']");
            if (first) { e.preventDefault(); first.focus(); }
            return;
        }
        const [x, y] = middle(here);
        let best = null, least = Infinity;
        for (const other of zone.querySelectorAll(reachable)) {
            const [ox, oy, shown] = middle(other);
            if (other === here || !shown) continue;
            // How far that way, and how far aside: aside counts more, a line is followed before it is left.
            const along = (ox - x) * way[0] + (oy - y) * way[1], aside = Math.abs((ox - x) * way[1]) + Math.abs((oy - y) * way[0]);
            if (along > 1 && along + 3 * aside < least) { least = along + 3 * aside; best = other; }
        }
        if (!best) return;
        e.preventDefault();
        best.focus();
    });
    document.addEventListener("focusin", e => {
        if (e.target.matches(".battle-map-frame")) return;
        const fight = e.target.matches(":focus-visible") ? e.target.closest(".encounter") : null;
        place = fight && { text: e.target.textContent.trim(), onMap: !!e.target.closest(".battle-map") };
    });

    return {
        // The turn is over: the keyboard goes back to the button it had pressed (or the first one), or to the map.
        backTo: zone => {
            const lost = document.activeElement === document.body || document.activeElement?.disabled;
            if (!zone || !place || !lost) return;
            const buttons = [...zone.querySelectorAll("button:not(:disabled)")];
            const square = place.onMap ? zone.closest(".encounter")?.querySelector(".battle-map .square[tabindex='0']") : null;
            (square ?? buttons.find(b => b.textContent.trim() === place.text) ?? buttons[0])?.focus();
        },
        // The one who plays, in the middle of a map larger than its frame.
        center: frame => {
            const token = frame?.querySelector(".token.active");
            if (!token) return;
            const [x, y] = middle(token), box = frame.getBoundingClientRect();
            frame.scrollBy(x - box.left - box.width / 2, y - box.top - box.height / 2);
        },
        // The story grew: its end stays in sight, unless the player has gone back up the page (jump: even then).
        follow: (logId, jump) => {
            const log = document.getElementById(logId);
            if (!log || !log.offsetParent) return;
            if (!pageScrolls(log)) log.scrollTop = log.scrollHeight;
            else if (jump || scrollY >= left - 40) toEnd(log);
        },
        // A fight began or ended, a tab was opened: what is now on screen is brought in sight.
        bring: (playId, logId, smoothly) => {
            const play = document.getElementById(playId), log = document.getElementById(logId);
            if (!play || !log) return;
            if (log.offsetParent) {
                if (pageScrolls(log)) { toEnd(log); return; }
                log.scrollTop = log.scrollHeight;
            }
            const fight = play.querySelector(".fight-part .encounter");
            // Already there: the page does not move for nothing.
            if (play.getBoundingClientRect().top >= 0 && !(fight && fight.getBoundingClientRect().top > innerHeight * 0.6)) return;
            const calm = !smoothly || matchMedia("(prefers-reduced-motion: reduce)").matches;
            play.scrollIntoView({ block: "start", behavior: calm ? "auto" : "smooth" });
        }
    };
})();
