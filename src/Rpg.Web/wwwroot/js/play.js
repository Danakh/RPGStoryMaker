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

    return {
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
