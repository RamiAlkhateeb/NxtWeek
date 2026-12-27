// Putting the app on the Home Screen. Chrome and Edge hand over a question the app can ask with its own button. Safari
// has nothing like it, so there the app shows where to tap, which differs between browsers. Loaded in <head>: the
// browser may hand over its question before the app has started.
window.nxtweekInstall = (() => {
    let question = null;
    let accepted = false;
    let app = null;

    // Asked before the app makes its keys: whether it was used on this device before.
    const known = (() => {
        try { return ["nxtweek.activeUserKey", "nxtweek.guestId"].some(key => localStorage.getItem(key)); } catch { return false; }
    })();

    const tell = () => { if (app) app.invokeMethodAsync("Refresh", state()).catch(() => {}); };

    window.addEventListener("beforeinstallprompt", event => {
        // Without this, Chrome on Android also shows a banner of its own.
        event.preventDefault();
        question = event;
        tell();
    });
    window.addEventListener("appinstalled", () => {
        question = null;
        accepted = true;
        tell();
    });

    // Every browser on an iPhone or iPad is Safari inside, but each has its own menu.
    function iosPlace(agent) {
        if (/CriOS/.test(agent)) return "chrome";
        // Pages opened inside other apps, such as Instagram. They can't add anything to the Home Screen.
        if (!/Safari\//.test(agent) || /FBAN|FBAV|Instagram|\bLine\/|Snapchat|Twitter|LinkedInApp|Pinterest|Bytedance|musical_ly|TikTok|MicroMessenger|GSA\//.test(agent)) return "inapp";
        const version = agent.match(/Version\/(\d+)/);
        if (!version || /FxiOS|EdgiOS|OPiOS|OPT\/|OPR\/|DuckDuckGo|Ddg\/|YaBrowser|Focus\//.test(agent)) return "other";
        // An iPad says it is a Mac.
        if (!/iPhone|iPod/.test(agent)) return "ipad";
        // iOS 26 moved Share behind three dots, iOS 27 behind the lines next to the address.
        return Number(version[1]) >= 27 ? "safari" : Number(version[1]) >= 26 ? "safari-more" : "safari-share";
    }

    function place() {
        if (nxt.isStandalone()) return "app";
        if (accepted) return "installed";
        if (question) return "button";
        return nxt.isIos() ? iosPlace(navigator.userAgent) : "none";
    }

    // Safari asks for a video in pieces, which not every host does, so it gets the whole file from memory.
    let film = null;
    const loadFilm = () => film ??= fetch("install/iphone.mp4").then(async response => {
        if (!response.ok) throw new Error(`The video answered ${response.status}.`);
        return URL.createObjectURL(new Blob([await response.arrayBuffer()], { type: "video/mp4" }));
    }).catch(error => {
        film = null;
        throw error;
    });

    const state = () => ({
        place: place(),
        ios: nxt.isIos(),
        phone: nxt.isIos() || /Android/.test(navigator.userAgent),
        // A phone set to Arabic or Hebrew has its buttons the other way round.
        mirrored: /^(ar|fa|he|iw|ur)\b/i.test(navigator.language || ""),
        known
    });

    return {
        // Returns where the app is open, and tells the app when that changes.
        watch(dotnet) {
            app = dotnet;
            return state();
        },

        // Asks the browser's own question; only right after a tap. "accepted", "dismissed" or "unavailable".
        async ask() {
            const asked = question;
            if (!asked) return "unavailable";
            // It can be asked once. The browser hands over a new one if it may be asked again.
            question = null;
            try {
                await asked.prompt();
                const { outcome } = await asked.userChoice;
                if (outcome === "accepted") accepted = true;
                return outcome;
            } catch (error) {
                console.warn("The browser didn't ask to install.", error);
                return "unavailable";
            } finally {
                tell();
            }
        },

        // Plays the recording while it is in view and marks the step it is at. Tapping a step goes there.
        play(root) {
            const video = root.querySelector("video");
            const steps = [...root.querySelectorAll("[data-at]")];
            let wanted = !matchMedia("(prefers-reduced-motion: reduce)").matches;
            let inView = false;

            const mark = () => {
                const current = steps.filter(step => video.currentTime >= Number(step.dataset.at) - .05).at(-1);
                for (const step of steps) step.setAttribute("aria-current", step === current ? "step" : "false");
            };
            // Without the video, the picture and the steps are still there. In Low Power Mode Safari waits for a tap.
            const start = async () => {
                try {
                    if (!video.src) video.src = await loadFilm();
                    if (wanted && inView) await video.play();
                } catch (error) {
                    if (error.name !== "AbortError") console.warn("The video doesn't play.", error);
                }
            };

            // Set here because the attribute doesn't count on an element added later, and with sound it may not start.
            video.muted = true;
            video.addEventListener("timeupdate", mark);
            for (const type of ["play", "pause"]) video.addEventListener(type, () => root.toggleAttribute("data-playing", !video.paused));
            root.querySelector(".mk-film-toggle").addEventListener("click", () => {
                wanted = video.paused;
                if (wanted) start(); else video.pause();
            });
            for (const step of steps) step.addEventListener("click", async () => {
                wanted = true;
                video.currentTime = Number(step.dataset.at);
                mark();
                await start();
            });
            mark();
            new IntersectionObserver((entries, observer) => {
                inView = entries.at(-1).isIntersecting;
                if (!video.isConnected) observer.disconnect();
                if (inView) start(); else video.pause();
            }, { threshold: .3 }).observe(video);
        }
    };
})();
