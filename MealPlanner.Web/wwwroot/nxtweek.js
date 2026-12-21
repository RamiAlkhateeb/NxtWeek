window.nxtweek = {
  downloadJson(content, filename) {
    const blob = new Blob([content], { type: 'application/json;charset=utf-8' });
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = filename;
    link.click();
    URL.revokeObjectURL(link.href);
  },
  shouldShowIosInstallGuide() {
    const storageKey = 'nxtweek.iosInstallGuideSeen';
    const isIos = this.isIosDevice();
    const isStandalone = window.matchMedia('(display-mode: standalone)').matches
      || window.navigator.standalone === true;

    return isIos && !isStandalone && localStorage.getItem(storageKey) !== 'true';
  },
  isIosDevice() {
    const userAgent = navigator.userAgent || '';
    return /iPad|iPhone|iPod/.test(userAgent)
      || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  },
  markIosInstallGuideSeen() {
    localStorage.setItem('nxtweek.iosInstallGuideSeen', 'true');
  },
  shouldShowFirstLaunchWizard() {
    const storageKey = 'nxtweek.firstLaunchWizardSeen';
    const isStandalone = window.matchMedia('(display-mode: standalone)').matches
      || window.navigator.standalone === true;
    // Already installed / running as an app: no point showing install steps.
    if (isStandalone) return false;
    return localStorage.getItem(storageKey) !== 'true';
  },
  markFirstLaunchWizardSeen() {
    localStorage.setItem('nxtweek.firstLaunchWizardSeen', 'true');
  },
  goBack(fallback) {
    if (window.history.length > 1) window.history.back();
    else window.location.href = fallback || '/';
  },
  // Opens the camera/gallery picker and resolves with a downscaled JPEG data URL (or null if cancelled).
  pickPhoto(maxSize) {
    return new Promise(resolve => {
      const input = document.createElement('input');
      input.type = 'file';
      input.accept = 'image/*';
      input.onchange = () => {
        const file = input.files && input.files[0];
        if (!file) { resolve(null); return; }
        const url = URL.createObjectURL(file);
        const img = new Image();
        img.onload = () => {
          const scale = Math.min(1, maxSize / Math.max(img.width, img.height));
          const canvas = document.createElement('canvas');
          canvas.width = Math.max(1, Math.round(img.width * scale));
          canvas.height = Math.max(1, Math.round(img.height * scale));
          canvas.getContext('2d').drawImage(img, 0, 0, canvas.width, canvas.height);
          URL.revokeObjectURL(url);
          resolve(canvas.toDataURL('image/jpeg', 0.78));
        };
        img.onerror = () => { URL.revokeObjectURL(url); resolve(null); };
        img.src = url;
      };
      input.addEventListener('cancel', () => resolve(null));
      input.click();
    });
  },
  scrollToId(elementId, block = 'center') {
    const element = document.getElementById(elementId);
    if (element) element.scrollIntoView({ behavior: 'smooth', block, inline: 'nearest' });
  },
  // Calls dotnetRef.SetCompact(true) once the element has mostly scrolled away, false when it is back.
  // Returns an id for unobserveCompact, so a page being disposed never disconnects its successor.
  observeCompact(elementId, dotnetRef) {
    const element = document.getElementById(elementId);
    if (!element || !('IntersectionObserver' in window)) return 0;
    // Compact once less than half of the panel is left on screen above the fold.
    const observer = new IntersectionObserver(([entry]) => {
      dotnetRef.invokeMethodAsync('SetCompact', entry.intersectionRatio < 0.5 && entry.boundingClientRect.top < 0);
    }, { threshold: [0, 0.25, 0.5, 0.75, 1] });
    observer.observe(element);
    this._compactObservers ??= new Map();
    const id = (this._compactId = (this._compactId || 0) + 1);
    this._compactObservers.set(id, observer);
    return id;
  },
  unobserveCompact(id) {
    this._compactObservers?.get(id)?.disconnect();
    this._compactObservers?.delete(id);
  }
};

// Reusable, storage-safe deployed-version check. It only reads/writes one
// localStorage key and never clears browser site data.
window.nxtweek.checkVersion = async function checkVersion(options = {}) {
  const versionUrl = options.versionUrl || '/version.json';
  const storageKey = options.storageKey || 'nxtweek.app_version';
  const timeoutMs = options.timeoutMs || 2500;

  try {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), timeoutMs);
    const separator = versionUrl.includes('?') ? '&' : '?';
    const response = await fetch(`${versionUrl}${separator}t=${Date.now()}`, {
      cache: 'no-store',
      headers: { 'Cache-Control': 'no-cache' },
      signal: controller.signal
    });
    clearTimeout(timeout);

    if (!response.ok) return;
    const payload = await response.json();
    const version = payload && payload.version;
    if (typeof version !== 'string' || !version) return;

    const storedVersion = localStorage.getItem(storageKey);
    if (!storedVersion) {
      localStorage.setItem(storageKey, version);
      return;
    }
    if (storedVersion === version) return;

    localStorage.setItem(storageKey, version);
    await updateServiceWorker();

    // `true` is retained for older browsers. Modern browsers reload normally,
    // while the cache-busted version file plus updated service worker refresh
    // the document/static-asset path without clearing site data.
    window.location.reload(true);
  } catch {
    // Offline, timeout, malformed response, or 404: do not block startup.
  }
};

async function updateServiceWorker() {
  if (!('serviceWorker' in navigator)) return;
  try {
    const registration = await navigator.serviceWorker.getRegistration();
    if (!registration) return;
    const change = new Promise(resolve => {
      const timer = setTimeout(resolve, 1500);
      navigator.serviceWorker.addEventListener('controllerchange', () => {
        clearTimeout(timer);
        resolve();
      }, { once: true });
    });
    await registration.update();
    await change;
  } catch {
    // A regular reload is still safe if the service worker cannot update.
  }
}

// Bottom sheets (Nxt.UI NxtBottomSheet): Esc closes the top one and focus moves into a sheet when it
// opens, so keyboard and screen-reader users land on its content. Belongs in Nxt.UI; kept here until then.
(function sheetKeyboardSupport() {
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    const backdrops = document.querySelectorAll('.nxt-sheet-backdrop');
    const top = backdrops[backdrops.length - 1];
    if (top) { e.preventDefault(); top.click(); }
  });
  const focusNewSheets = () => {
    document.querySelectorAll('.nxt-sheet:not([data-focused])').forEach(sheet => {
      sheet.setAttribute('data-focused', '');
      if (!sheet.hasAttribute('tabindex')) sheet.setAttribute('tabindex', '-1');
      sheet.focus({ preventScroll: true });
    });
  };
  new MutationObserver(focusNewSheets).observe(document.documentElement, { childList: true, subtree: true });
})();

// Swipe a bottom sheet down to close it, as on a phone. The drag only starts when the sheet (and whatever
// inside it is being touched) is scrolled to the top, so scrolling long content still works. Horizontal
// swipes (day strips, chip rows) and form fields are left alone.
(function sheetSwipeToClose() {
  let drag = null;
  const scrolledToTop = (el, sheet) => {
    for (let n = el; n && n !== sheet.parentElement; n = n.parentElement)
      if (n.scrollTop > 0) return false;
    return true;
  };
  document.addEventListener('touchstart', e => {
    const sheet = e.target.closest?.('.nxt-sheet');
    if (!sheet || e.touches.length !== 1 || e.target.closest('input, textarea, select, [role="slider"]')) return;
    if (!scrolledToTop(e.target, sheet)) return;
    drag = { sheet, x: e.touches[0].clientX, y: e.touches[0].clientY, t: Date.now(), dy: 0, active: false };
  }, { passive: true });
  document.addEventListener('touchmove', e => {
    if (!drag) return;
    const dx = e.touches[0].clientX - drag.x, dy = e.touches[0].clientY - drag.y;
    if (!drag.active) {
      if (Math.abs(dx) > Math.abs(dy) || dy < 6) { if (Math.abs(dx) > 8 || dy < -6) drag = null; return; }
      drag.active = true;
      drag.sheet.style.transition = 'none';
    }
    drag.dy = Math.max(0, dy);
    drag.sheet.style.transform = `translateY(${drag.dy}px)`;
    if (e.cancelable) e.preventDefault();
  }, { passive: false });
  const end = () => {
    if (!drag) return;
    const { sheet, dy, t, active } = drag;
    drag = null;
    if (!active) return;
    const fast = dy / Math.max(1, Date.now() - t) > 0.6;
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (dy > Math.min(140, sheet.offsetHeight * 0.3) || (fast && dy > 40)) {
      sheet.style.transition = reduce ? 'none' : 'transform .18s ease-in';
      sheet.style.transform = `translateY(${sheet.offsetHeight}px)`;
      setTimeout(() => sheet.closest('.nxt-sheet-backdrop')?.click(), reduce ? 0 : 170);
    } else {
      sheet.style.transition = reduce ? 'none' : 'transform .2s ease-out';
      sheet.style.transform = '';
    }
  };
  document.addEventListener('touchend', end);
  document.addEventListener('touchcancel', end);
})();

// Live updates without polling: Firebase's REST streaming (Server-Sent Events) on one narrow path.
// The callback runs when the data there changes (not for the first snapshot, nor for a reconnect that
// brings the same data), and when the tab becomes visible again after being hidden.
(function liveWatch() {
  const watches = new Map();
  let next = 1;
  window.nxtweek.watch = (url, dotnetRef, method) => {
    const id = next++;
    const w = { last: undefined, timer: 0, source: null };
    const fire = () => { clearTimeout(w.timer); w.timer = setTimeout(() => dotnetRef.invokeMethodAsync(method).catch(() => {}), 250); };
    const onPut = e => {
      let msg; try { msg = JSON.parse(e.data); } catch { return; }
      if (msg.path === '/') {
        const text = JSON.stringify(msg.data);
        const first = w.last === undefined;
        const same = text === w.last;
        w.last = text;
        if (first || same) return;
      } else {
        w.last = null;
      }
      fire();
    };
    try {
      w.source = new EventSource(url);
      w.source.addEventListener('put', onPut);
      w.source.addEventListener('patch', () => { w.last = null; fire(); });
    } catch { /* no streaming: the visibility reload below still works */ }
    w.visible = () => { if (document.visibilityState === 'visible') fire(); };
    document.addEventListener('visibilitychange', w.visible);
    watches.set(id, w);
    return id;
  };
  window.nxtweek.unwatch = id => {
    const w = watches.get(id);
    if (!w) return;
    clearTimeout(w.timer);
    w.source?.close();
    document.removeEventListener('visibilitychange', w.visible);
    watches.delete(id);
  };
})();

// A square JPEG of at most `size` px from any image data URL: the centre is kept, the rest cropped.
window.nxtweek.squareJpeg = (dataUrl, size) => new Promise(resolve => {
  const img = new Image();
  img.onload = () => {
    const side = Math.min(img.width, img.height);
    const out = Math.max(1, Math.min(size, side));
    const canvas = document.createElement('canvas');
    canvas.width = out; canvas.height = out;
    canvas.getContext('2d').drawImage(img, (img.width - side) / 2, (img.height - side) / 2, side, side, 0, 0, out, out);
    resolve(canvas.toDataURL('image/jpeg', 0.8));
  };
  img.onerror = () => resolve(null);
  img.src = dataUrl;
});

// The Week day strip: one page per week in a horizontal scroller that snaps. Reports which week is showing
// once a swipe settles; scrolls to a week when the page changes it. RTL scrollers count leftwards (negative).
window.nxtweek.weekPager = (() => {
  const watched = new Map();
  let next = 1;
  const index = el => Math.round(Math.abs(el.scrollLeft) / Math.max(1, el.clientWidth));
  return {
    watch(el, dotnetRef) {
      const id = next++;
      let timer = 0, last = -1;
      const settle = () => {
        clearTimeout(timer);
        timer = setTimeout(() => {
          const i = index(el);
          if (i !== last && el.dataset.programmatic !== '1') dotnetRef.invokeMethodAsync('WeekSettled', i).catch(() => {});
          last = i;
          el.dataset.programmatic = '';
        }, 120);
      };
      el.addEventListener('scroll', settle, { passive: true });
      watched.set(id, () => { el.removeEventListener('scroll', settle); clearTimeout(timer); });
      return id;
    },
    show(el, i, smooth) {
      const rtl = getComputedStyle(el).direction === 'rtl';
      const left = (rtl ? -1 : 1) * i * el.clientWidth;
      if (Math.abs(el.scrollLeft - left) < 2) return;
      el.dataset.programmatic = '1';
      const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
      el.scrollTo({ left, behavior: smooth && !reduce ? 'smooth' : 'auto' });
    },
    unwatch(id) { watched.get(id)?.(); watched.delete(id); }
  };
})();

// Shares text through the phone's share sheet (WhatsApp, Messages…); where there is none, copies it.
// Returns "shared", "copied", "cancelled" or "failed".
window.nxtweek.shareText = async (title, text) => {
  if (navigator.share) {
    try { await navigator.share({ title, text }); return "shared"; }
    catch (e) { if (e && e.name === "AbortError") return "cancelled"; }
  }
  try { await navigator.clipboard.writeText(text); return "copied"; }
  catch { return "failed"; }
};

// Cooking mode: keep the screen on while it is open (Screen Wake Lock), asking again when the tab comes back.
window.nxtweek.keepAwake = (() => {
  let lock = null, wanted = false;
  const request = async () => { try { if (wanted && navigator.wakeLock && document.visibilityState === 'visible') lock = await navigator.wakeLock.request('screen'); } catch { lock = null; } };
  document.addEventListener('visibilitychange', request);
  return async on => {
    wanted = on;
    if (on) { await request(); return !!lock; }
    try { await lock?.release(); } catch { }
    lock = null;
    return false;
  };
})();

// A short double beep and a vibration when a cooking timer ends.
window.nxtweek.timerDone = () => {
  try { navigator.vibrate?.([300, 150, 300]); } catch { }
  try {
    const ctx = new (window.AudioContext || window.webkitAudioContext)();
    [0, 0.35].forEach(t => {
      const o = ctx.createOscillator(), g = ctx.createGain();
      o.frequency.value = 880; g.gain.value = 0.2;
      o.connect(g); g.connect(ctx.destination);
      o.start(ctx.currentTime + t); o.stop(ctx.currentTime + t + 0.2);
    });
    setTimeout(() => ctx.close(), 1000);
  } catch { }
};

// Offline reads: remembers a database answer; when storage is full the old answers are dropped and it tries once more.
window.nxtweek.offlineStore = (prefix, key, text) => {
    try { localStorage.setItem(key, text); }
    catch {
        try {
            Object.keys(localStorage).filter(k => k.startsWith(prefix)).forEach(k => localStorage.removeItem(k));
            localStorage.setItem(key, text);
        } catch { /* still full: skip */ }
    }
};

// Calls back when the browser says the network is back, so waiting changes are sent at once.
window.nxtweek.onOnline = (ref, method) => {
    const handler = () => ref.invokeMethodAsync(method).catch(() => { });
    window.addEventListener('online', handler);
    return { dispose: () => window.removeEventListener('online', handler) };
};

// Remembered offline reads of a path and its parents: [[key, text], ...].
window.nxtweek.offlineAncestors = (prefix, path) => {
    const found = [];
    for (const key of Object.keys(localStorage)) {
        if (!key.startsWith(prefix)) continue;
        const p = key.slice(prefix.length).split('?')[0];
        if (p === path || path.startsWith(p + '/')) found.push([key, localStorage.getItem(key)]);
    }
    return found;
};

// A short vibration as feedback (ticking an item, marking a meal eaten), where the phone supports it.
// A short tap of feedback. Android vibrates; iPhone browsers have no vibration, but iOS 18 plays its own tap when a
// native switch is flipped, so there a hidden switch is flipped instead. iOS only allows that during the tap itself:
// feedback from a timer (long press, drag lift) may stay silent there.
window.nxtweek.haptic = (() => {
    const ios = /iPad|iPhone|iPod/.test(navigator.userAgent || '') || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
    let label = null, last = 0;
    const flip = () => {
        if (!label) {
            label = document.createElement('label');
            label.setAttribute('aria-hidden', 'true');
            label.style.cssText = 'position:fixed;left:-100px;top:0;width:1px;height:1px;overflow:hidden;opacity:0;pointer-events:none';
            const input = document.createElement('input');
            input.type = 'checkbox'; input.setAttribute('switch', ''); input.tabIndex = -1;
            label.appendChild(input);
            document.body.appendChild(label);
        }
        label.click();
    };
    return {
        ios,
        tap(ms = 12) {
            const now = performance.now();
            if (now - last < 120) return;   // one tap of feedback per gesture
            last = now;
            try {
                if (!ios && navigator.vibrate) navigator.vibrate(ms);
                else if (ios) flip();
            } catch { }
        }
    };
})();
window.nxtweek.buzz = (ms = 12) => window.nxtweek.haptic.tap(ms);

// Swipe a list row sideways: towards the reading end ticks it, towards the start removes it. Rows carry
// data-swipe-id; the row follows the finger and shows which action a release would take. Vertical scrolling and
// taps are left alone, and a click right after a swipe is swallowed so it does not open the row.
window.nxtweek.swipeRows = (() => {
    const lists = new Map();
    let next = 1;
    return {
        watch(container, dotnetRef, method) {
            const id = next++;
            let drag = null;
            const rtl = () => getComputedStyle(container).direction === 'rtl';
            const start = e => {
                const row = e.target.closest?.('[data-swipe-id]');
                if (!row || !container.contains(row) || e.touches.length !== 1 || e.target.closest('input, textarea')) return;
                drag = { row, x: e.touches[0].clientX, y: e.touches[0].clientY, dx: 0, active: false };
            };
            const move = e => {
                if (!drag) return;
                const dx = e.touches[0].clientX - drag.x, dy = e.touches[0].clientY - drag.y;
                if (!drag.active) {
                    if (Math.abs(dy) > 10 && Math.abs(dy) > Math.abs(dx)) { drag = null; return; }
                    if (Math.abs(dx) < 10) return;
                    drag.active = true;
                    drag.row.style.transition = 'none';
                }
                drag.dx = dx;
                const towardEnd = rtl() ? dx < 0 : dx > 0;
                drag.row.dataset.swipe = Math.abs(dx) > Math.min(90, drag.row.offsetWidth * 0.3) ? (towardEnd ? 'tick' : 'remove') : 'hint-' + (towardEnd ? 'tick' : 'remove');
                drag.row.style.transform = `translateX(${dx}px)`;
                if (e.cancelable) e.preventDefault();
            };
            const end = () => {
                if (!drag) return;
                const { row, dx, active } = drag;
                drag = null;
                if (!active) return;
                const action = row.dataset.swipe;
                const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
                row.style.transition = reduce ? 'none' : 'transform .18s ease-out';
                row.style.transform = '';
                delete row.dataset.swipe;
                // the click that follows a drag must not open the row
                const swallow = ev => { ev.stopPropagation(); ev.preventDefault(); };
                row.addEventListener('click', swallow, { capture: true, once: true });
                setTimeout(() => row.removeEventListener('click', swallow, { capture: true }), 400);
                if (action === 'tick' || action === 'remove') {
                    window.nxtweek.buzz(12);
                    dotnetRef.invokeMethodAsync(method, row.dataset.swipeId, action).catch(() => { });
                }
            };
            container.addEventListener('touchstart', start, { passive: true });
            container.addEventListener('touchmove', move, { passive: false });
            container.addEventListener('touchend', end);
            container.addEventListener('touchcancel', end);
            lists.set(id, () => {
                container.removeEventListener('touchstart', start);
                container.removeEventListener('touchmove', move);
                container.removeEventListener('touchend', end);
                container.removeEventListener('touchcancel', end);
            });
            return id;
        },
        unwatch(id) { lists.get(id)?.(); lists.delete(id); }
    };
})();

// Long press: holding an element for `ms` calls back once (with a buzz) and the click that follows is swallowed,
// so a long press never also counts as a tap. Moving the finger, lifting it early or leaving cancels it.
window.nxtweek.longPress = (() => {
    const watched = new Map();
    let next = 1;
    return {
        watch(el, dotnetRef, method, ms = 500) {
            const id = next++;
            let timer = 0, x = 0, y = 0, fired = false;
            const cancel = () => { clearTimeout(timer); timer = 0; el.classList.remove('is-pressing'); };
            const down = e => {
                if (e.button !== undefined && e.button > 0) return;
                fired = false; x = e.clientX; y = e.clientY;
                el.classList.add('is-pressing');
                timer = setTimeout(() => {
                    timer = 0; fired = true;
                    el.classList.remove('is-pressing');
                    window.nxtweek.buzz(20);
                    dotnetRef.invokeMethodAsync(method).catch(() => { });
                }, ms);
            };
            const move = e => { if (timer && Math.hypot(e.clientX - x, e.clientY - y) > 10) cancel(); };
            const click = e => { if (fired) { fired = false; e.stopImmediatePropagation(); e.preventDefault(); } };
            const menu = e => e.preventDefault();
            el.addEventListener('pointerdown', down);
            el.addEventListener('pointermove', move);
            ['pointerup', 'pointercancel', 'pointerleave'].forEach(t => el.addEventListener(t, cancel));
            el.addEventListener('click', click, true);
            el.addEventListener('contextmenu', menu);
            watched.set(id, () => {
                cancel();
                el.removeEventListener('pointerdown', down);
                el.removeEventListener('pointermove', move);
                ['pointerup', 'pointercancel', 'pointerleave'].forEach(t => el.removeEventListener(t, cancel));
                el.removeEventListener('click', click, true);
                el.removeEventListener('contextmenu', menu);
            });
            return id;
        },
        unwatch(id) { watched.get(id)?.(); watched.delete(id); }
    };
})();

// Drag a meal: hold a filled slot card ([data-drag-slot]) until it lifts, then drag it onto another slot of the day
// ([data-drop-slot]) or a day in the strip ([data-drop-day]). Before it lifts, moving the finger scrolls as usual; once
// lifted the page does not scroll (it creeps near the top and bottom edges instead). Release over a target calls
// dotnetRef[method](fromSlot, toDay | null, toSlot | null); anywhere else puts it back. The click that follows is swallowed.
window.nxtweek.dragMeal = (() => {
    const watched = new Map();
    let next = 1;
    const reduce = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    return {
        watch(root, dotnetRef, method, holdMs = 380) {
            const id = next++;
            let s = null; // { el, slot, x, y, timer, lifted, ghost, dx, dy, target, raf, lastX, lastY }
            const targetAt = (x, y) => {
                const hit = document.elementFromPoint(x, y);
                const t = hit?.closest?.('[data-drop-slot], [data-drop-day]');
                return t && t !== s.el && !t.closest('[inert]') ? t : null;
            };
            const lift = () => {
                s.timer = 0; s.lifted = true;
                const r = s.el.getBoundingClientRect();
                const g = s.el.cloneNode(true);
                g.removeAttribute('data-drop-slot'); g.removeAttribute('data-drag-slot');
                g.classList.add('mk-drag-ghost');
                Object.assign(g.style, { position: 'fixed', left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', margin: 0, pointerEvents: 'none', zIndex: 2000 });
                document.body.appendChild(g);
                s.ghost = g; s.dx = s.x - r.left; s.dy = s.y - r.top;
                s.el.classList.add('is-lifted');
                document.documentElement.classList.add('mk-is-dragging');
                window.nxtweek.buzz(18);
                // Near the top or bottom edge (once the finger has moved there) the page creeps, and what lies under
                // the finger is checked again as it does.
                const creep = () => {
                    if (!s?.lifted) return;
                    const h = window.innerHeight, nav = 96;
                    const step = !s.moved ? 0 : s.lastY < 64 ? -9 : s.lastY > h - nav - 40 ? 9 : 0;
                    if (step) { window.scrollBy(0, step); moveTo(s.lastX, s.lastY); }
                    s.raf = requestAnimationFrame(creep);
                };
                s.raf = requestAnimationFrame(creep);
            };
            const moveTo = (x, y) => {
                if (Math.hypot(x - s.x, y - s.y) > 12) s.moved = true;
                s.lastX = x; s.lastY = y;
                s.ghost.style.left = (x - s.dx) + 'px';
                s.ghost.style.top = (y - s.dy) + 'px';
                const t = targetAt(x, y);
                if (t !== s.target) {
                    s.target?.classList.remove('is-drop-target');
                    s.target = t;
                    if (t) { t.classList.add('is-drop-target'); window.nxtweek.buzz(6); }
                }
            };
            const finish = drop => {
                if (!s) return;
                const st = s; s = null;
                clearTimeout(st.timer);
                if (!st.lifted) return;
                cancelAnimationFrame(st.raf);
                st.target?.classList.remove('is-drop-target');
                st.el.classList.remove('is-lifted');
                document.documentElement.classList.remove('mk-is-dragging');
                const swallow = ev => { ev.stopPropagation(); ev.preventDefault(); };
                document.addEventListener('click', swallow, { capture: true, once: true });
                setTimeout(() => document.removeEventListener('click', swallow, { capture: true }), 400);
                const t = drop ? st.target : null;
                if (t) {
                    st.ghost.remove();
                    dotnetRef.invokeMethodAsync(method, st.slot, t.dataset.dropDay ?? null, t.dataset.dropSlot ?? null).catch(() => { });
                } else if (reduce()) {
                    st.ghost.remove();
                } else {
                    const r = st.el.getBoundingClientRect();
                    st.ghost.style.transition = 'left .18s ease, top .18s ease, opacity .18s ease';
                    st.ghost.style.left = r.left + 'px'; st.ghost.style.top = r.top + 'px'; st.ghost.style.opacity = '0';
                    setTimeout(() => st.ghost.remove(), 200);
                }
            };
            const begin = (el, x, y) => {
                s = { el, slot: el.dataset.dragSlot, x, y, lastX: x, lastY: y, lifted: false, target: null };
                s.timer = setTimeout(lift, holdMs);
            };
            const pending = (x, y) => s && !s.lifted && Math.hypot(x - s.x, y - s.y) > 8;
            // touch
            const tStart = e => {
                if (e.touches.length !== 1) return finish(false);
                const el = e.target.closest?.('[data-drag-slot]');
                if (!el || !root.contains(el) || e.target.closest('.mk-checkin button')) return;
                begin(el, e.touches[0].clientX, e.touches[0].clientY);
            };
            const tMove = e => {
                if (!s) return;
                const p = e.touches[0];
                if (pending(p.clientX, p.clientY)) { clearTimeout(s.timer); s = null; return; }
                if (s.lifted) { if (e.cancelable) e.preventDefault(); moveTo(p.clientX, p.clientY); }
            };
            const tEnd = e => finish(e.type === 'touchend');
            // mouse (desktop)
            const mDown = e => {
                if (e.button !== 0) return;
                const el = e.target.closest?.('[data-drag-slot]');
                if (!el || !root.contains(el) || e.target.closest('.mk-checkin button')) return;
                begin(el, e.clientX, e.clientY);
            };
            const mMove = e => {
                if (!s) return;
                if (pending(e.clientX, e.clientY)) { clearTimeout(s.timer); s = null; return; }
                if (s.lifted) { e.preventDefault(); moveTo(e.clientX, e.clientY); }
            };
            const mUp = () => finish(true);
            const menu = e => { if (s) e.preventDefault(); };
            root.addEventListener('touchstart', tStart, { passive: true });
            document.addEventListener('touchmove', tMove, { passive: false });
            document.addEventListener('touchend', tEnd);
            document.addEventListener('touchcancel', tEnd);
            root.addEventListener('mousedown', mDown);
            document.addEventListener('mousemove', mMove);
            document.addEventListener('mouseup', mUp);
            root.addEventListener('contextmenu', menu);
            watched.set(id, () => {
                finish(false);
                root.removeEventListener('touchstart', tStart);
                document.removeEventListener('touchmove', tMove);
                document.removeEventListener('touchend', tEnd);
                document.removeEventListener('touchcancel', tEnd);
                root.removeEventListener('mousedown', mDown);
                document.removeEventListener('mousemove', mMove);
                document.removeEventListener('mouseup', mUp);
                root.removeEventListener('contextmenu', menu);
            });
            return id;
        },
        unwatch(id) { watched.get(id)?.(); watched.delete(id); }
    };
})();

// The on-screen keyboard: while a text field has focus and the keyboard covers part of the screen, <html> gets
// .kb-open and --kb (its height), so the tab bar steps aside and bars pinned to the bottom sit on the keyboard, the
// way native apps do. Works whether the browser shrinks the page (Android) or slides the keyboard over it (iOS).
(() => {
    const vv = window.visualViewport;
    if (!vv) return;
    const root = document.documentElement;
    let tallest = window.innerHeight;
    const typing = () => document.activeElement?.matches?.('input:not([type=checkbox]):not([type=radio]):not([type=button]), textarea, [contenteditable="true"]');
    const update = () => {
        tallest = Math.max(tallest, window.innerHeight);
        const covered = Math.max(0, root.clientHeight - vv.height - vv.offsetTop);
        const shrunk = tallest - window.innerHeight;
        const open = typing() && (covered > 120 || shrunk > 120);
        root.classList.toggle('kb-open', !!open);
        root.style.setProperty('--kb', (open ? covered : 0) + 'px');
    };
    vv.addEventListener('resize', update);
    vv.addEventListener('scroll', update);
    window.addEventListener('orientationchange', () => { tallest = 0; setTimeout(update, 300); });
    document.addEventListener('focusin', () => setTimeout(update, 60));
    document.addEventListener('focusout', () => setTimeout(update, 60));
})();


// ---------------------------------------------------------------------------------------------------------------
// Navigation that feels native. The layout calls begin(target) before Blazor swaps the page and arrived() after the
// new page's first render:
// - going deeper slides the new screen in from the reading end, going back slides it out (View Transitions; the tab
//   bar stays put); switching tabs is instant;
// - going back, or returning to a tab, puts the scroll where it was; a new screen starts at the top;
// - tapping the tab you are on scrolls to the top (or, from a screen under it, goes back to the tab's home).
window.nxtweek.nav = (() => {
    const tabRoots = ['/', '/meals', '/settings'];
    const children = { '/': ['/month', '/shopping', '/ai-plan', '/progress', '/review', '/friends'], '/meals': ['/meal'], '/settings': [] };
    const pathOf = href => new URL(href, location.href).pathname.replace(/\/+$/, '') || '/';
    const tabOf = path => tabRoots.includes(path) ? path
        : Object.keys(children).find(root => children[root].some(c => path === c || path.startsWith(c + '/'))) ?? null;
    const reduce = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const supported = typeof document.startViewTransition === 'function';
    const root = document.documentElement;
    if (supported) root.classList.add('vt-on');
    try { history.scrollRestoration = 'manual'; } catch { }
    const positions = new Map();
    let popped = false, skipNext = false, moving = false, kind = null, finish = null, scrollRaf = 0;

    window.addEventListener('popstate', () => { popped = true; moving = true; });
    window.addEventListener('scroll', () => {
        if (moving || scrollRaf) return;
        scrollRaf = requestAnimationFrame(() => { scrollRaf = 0; if (!moving) positions.set(location.href, window.scrollY); });
    }, { passive: true });

    const kindOf = target => {
        if (popped) { popped = false; return 'back'; }
        const from = pathOf(location.href), to = pathOf(target);
        if (from === to) return 'same';
        if (tabRoots.includes(to)) return tabOf(from) === to && !tabRoots.includes(from) ? 'back' : 'tab';
        return 'forward';
    };

    // Waits (up to 2 s) until the page is tall enough, unless the person starts scrolling first.
    const restore = href => {
        const y = positions.get(href) || 0;
        let tries = 0, timer = 0;
        const stop = () => { clearInterval(timer); window.removeEventListener('touchstart', stop); window.removeEventListener('wheel', stop); moving = false; };
        const attempt = () => {
            const room = document.documentElement.scrollHeight - window.innerHeight;
            if (y <= 0 || room >= y - 2 || ++tries > 40) { window.scrollTo(0, Math.min(y, Math.max(0, room))); stop(); }
        };
        window.addEventListener('touchstart', stop, { once: true, passive: true });
        window.addEventListener('wheel', stop, { once: true, passive: true });
        timer = setInterval(attempt, 50);
        attempt();
    };

    // Tapping the tab you are on.
    document.addEventListener('click', e => {
        const tab = e.target.closest?.('.mk-nav-item');
        if (!tab) return;
        window.nxtweek.buzz(8);
        if (pathOf(tab.href) === pathOf(location.href)) {
            e.preventDefault(); e.stopPropagation();
            window.scrollTo({ top: 0, behavior: reduce() ? 'auto' : 'smooth' });
        }
    }, true);

    return {
        // Resolves once the old screen has been captured (or at once when there is nothing to animate).
        begin(target) {
            kind = kindOf(target);
            moving = true;
            if (skipNext || !supported || reduce() || kind === 'tab' || kind === 'same') { skipNext = false; return Promise.resolve(false); }
            root.classList.add('vt-' + kind);
            return new Promise(captured => {
                const done = new Promise(r => { finish = r; });
                try {
                    const t = document.startViewTransition(() => { captured(true); return Promise.race([done, new Promise(r => setTimeout(r, 700))]); });
                    t.finished.catch(() => { }).finally(() => root.classList.remove('vt-forward', 'vt-back'));
                    t.ready.catch(() => { });
                } catch { root.classList.remove('vt-forward', 'vt-back'); captured(false); }
                setTimeout(() => captured(false), 300);   // never hold a navigation up
            });
        },
        arrived() {
            const k = kind; kind = null;
            if (k === 'back' || k === 'tab') restore(location.href);
            else { if (k === 'forward') window.scrollTo(0, 0); moving = false; }
            finish?.(); finish = null;
        },
        // The edge swipe has already slid the page away: the next back needs no second animation.
        skipNextTransition() { skipNext = true; },
        isTabRoot: path => tabRoots.includes(pathOf(path ?? location.href))
    };
})();

// Swipe from the edge to go back, as iPhone apps do (the left edge, or the right one in right-to-left languages). Only
// in the iPhone home-screen app: Android and browser tabs have their own back gesture. Not on a tab's home screen; with a
// bottom sheet open, the swipe closes the sheet. nxtweek.edgeBack=on in localStorage turns it on anywhere (for testing).
window.nxtweek.edgeBack = (() => {
    const standalone = () => window.matchMedia('(display-mode: standalone)').matches || window.navigator.standalone === true;
    const enabled = () => { try { if (localStorage.getItem('nxtweek.edgeBack') === 'on') return true; } catch { } return window.nxtweek.haptic.ios && standalone(); };
    const rtl = () => document.documentElement.dir === 'rtl';
    const reduce = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    let s = null, shade = null;
    const shadeEl = () => {
        if (!shade) { shade = document.createElement('div'); shade.className = 'mk-edge-shade'; document.body.appendChild(shade); }
        return shade;
    };
    const place = (el, dx, animate) => {
        el.style.transition = animate && !reduce() ? 'transform .22s cubic-bezier(.2,.8,.2,1)' : 'none';
        el.style.transform = dx ? `translateX(${rtl() ? -dx : dx}px)` : '';
        const sh = shadeEl();
        sh.style.transition = el.style.transition.replace('transform', 'opacity');
        sh.style.opacity = dx ? String(Math.max(0, 0.18 * (1 - dx / window.innerWidth))) : '0';
    };
    const clear = el => { el.style.transition = ''; el.style.transform = ''; el.classList.remove('is-edge-dragging'); if (shade) shade.style.opacity = '0'; };
    window.addEventListener('touchstart', e => {
        s = null;
        if (e.touches.length !== 1 || !enabled() || document.documentElement.classList.contains('mk-is-dragging')) return;
        const x = e.touches[0].clientX;
        if ((rtl() ? window.innerWidth - x : x) > 22) return;
        const backdrop = document.querySelector('.nxt-sheet-backdrop');
        if (!backdrop && window.nxtweek.nav.isTabRoot()) return;
        const el = backdrop ? backdrop.querySelector('.nxt-sheet') : document.querySelector('#app .mk-page');
        if (!el) return;
        s = { x, y: e.touches[0].clientY, t: performance.now(), el, backdrop, active: false, dx: 0 };
    }, { passive: true });
    window.addEventListener('touchmove', e => {
        if (!s) return;
        const p = e.touches[0];
        const dx = (p.clientX - s.x) * (rtl() ? -1 : 1), dy = p.clientY - s.y;
        if (!s.active) {
            if (Math.abs(dy) > 10 && Math.abs(dy) > Math.abs(dx)) { s = null; return; }
            if (dx < 8) return;
            s.active = true;
            s.el.classList.add('is-edge-dragging');
        }
        if (e.cancelable) e.preventDefault();
        s.dx = Math.max(0, dx);
        place(s.el, s.dx, false);
    }, { passive: false });
    const end = () => {
        if (!s) return;
        const st = s; s = null;
        if (!st.active) return;
        const speed = st.dx / Math.max(1, performance.now() - st.t);
        const go = st.dx > window.innerWidth * 0.33 || (speed > 0.5 && st.dx > 40);
        if (!go) { place(st.el, 0, true); setTimeout(() => clear(st.el), 240); return; }
        window.nxtweek.buzz(10);
        place(st.el, window.innerWidth, true);
        setTimeout(() => {
            if (st.backdrop) { st.backdrop.dispatchEvent(new MouseEvent('click', { bubbles: true })); setTimeout(() => clear(st.el), 50); return; }
            window.nxtweek.nav.skipNextTransition();
            window.nxtweek.goBack('/');
            setTimeout(() => clear(st.el), 700);   // the page is normally gone by then
        }, reduce() ? 0 : 200);
    };
    window.addEventListener('touchend', end);
    window.addEventListener('touchcancel', () => { if (s?.active) { place(s.el, 0, true); const el = s.el; setTimeout(() => clear(el), 240); } s = null; });
    return { enabled };
})();

// Pull down at the top of a page to refresh it, with a spinner, like native lists. A page opts in with
// watch(dotnetRef, method); only the latest watcher is live (one page at a time).
window.nxtweek.pullRefresh = (() => {
    let current = null, next = 1, s = null, indicator = null, busy = false;
    const reduce = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const el = () => {
        if (!indicator) {
            indicator = document.createElement('div');
            indicator.className = 'mk-ptr';
            indicator.setAttribute('aria-hidden', 'true');
            indicator.innerHTML = '<svg viewBox="0 0 24 24"><path d="M20 12a8 8 0 1 1-2.34-5.66"/><path d="M20 4v4h-4"/></svg>';
            document.body.appendChild(indicator);
        }
        return indicator;
    };
    const show = (pull, armed) => {
        const i = el();
        i.style.transition = 'none';
        i.style.opacity = String(Math.min(1, pull / 48));
        i.style.transform = `translate(-50%, ${pull - 44}px) rotate(${pull * 4}deg)`;
        i.classList.toggle('is-armed', armed);
    };
    const hide = () => {
        const i = el();
        i.style.transition = reduce() ? 'none' : 'transform .2s ease, opacity .2s ease';
        i.style.transform = 'translate(-50%, -44px)'; i.style.opacity = '0';
        i.classList.remove('is-armed', 'is-refreshing');
    };
    window.addEventListener('touchstart', e => {
        s = null;
        if (!current || busy || e.touches.length !== 1 || window.scrollY > 0) return;
        if (e.target.closest?.('.nxt-sheet-backdrop, .mk-addbar, input, textarea')) return;
        s = { x: e.touches[0].clientX, y: e.touches[0].clientY, active: false, armed: false };
    }, { passive: true });
    window.addEventListener('touchmove', e => {
        if (!s || document.documentElement.classList.contains('mk-is-dragging')) { s = null; return; }
        const p = e.touches[0], dy = p.clientY - s.y, dx = p.clientX - s.x;
        if (!s.active) {
            if (dy < 6) { if (dy < -4) s = null; return; }
            if (Math.abs(dx) > dy || window.scrollY > 0) { s = null; return; }
            s.active = true;
        }
        if (e.cancelable) e.preventDefault();
        const pull = Math.min(110, dy * 0.5), armed = pull >= 64;
        if (armed && !s.armed) window.nxtweek.buzz(10);
        s.armed = armed;
        show(pull, armed);
    }, { passive: false });
    window.addEventListener('touchend', () => {
        if (!s) return;
        const st = s; s = null;
        if (!st.active) return;
        if (!st.armed || !current) { hide(); return; }
        busy = true;
        const i = el();
        i.style.transition = reduce() ? 'none' : 'transform .2s ease';
        i.style.transform = 'translate(-50%, 18px)';
        i.classList.add('is-refreshing');
        const w = current;
        Promise.race([w.ref.invokeMethodAsync(w.method), new Promise(r => setTimeout(r, 10000))])
            .catch(() => { }).finally(() => { busy = false; hide(); });
    });
    return {
        watch(dotnetRef, method) { const id = next++; current = { id, ref: dotnetRef, method }; return id; },
        unwatch(id) { if (current?.id === id) current = null; }
    };
})();

// Opening the app on Week shows the week as it was left, at once, while .NET starts (index.html paints the saved copy
// into #mk-shell). Week saves a copy when it has loaded today; nothing derived from body data is kept: the rings' numbers
// and arcs and the day strip's progress arcs are blanked. Photos (data URLs) are dropped to keep it small.
window.nxtweek.shell = (() => {
    let timer = 0;
    const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
    return {
        save() {
            clearTimeout(timer);
            timer = setTimeout(() => {
                try {
                    const shell = document.querySelector('#app .app-shell');
                    if (!shell || document.querySelector('.nxt-sheet-backdrop')) return;
                    const copy = shell.cloneNode(true);
                    copy.querySelectorAll('.nxt-sheet-backdrop, .mk-tip, .mk-cele, .mk-offline, .mk-ring-arc, .mk-mini-arc, .mk-tp-more, .mk-drag-ghost')
                        .forEach(n => n.remove());
                    copy.querySelectorAll('.mk-ring-centre, .mk-ring-left').forEach(n => { n.textContent = ''; });
                    // a copy loses the strip's sideways scroll: keep only the week on screen
                    copy.querySelectorAll('.mk-dstrip-week[aria-hidden="true"]').forEach(n => n.remove());
                    copy.querySelectorAll('img[src^="data:"]').forEach(n => n.removeAttribute('src'));
                    copy.querySelectorAll('[id]').forEach(n => n.removeAttribute('id'));
                    const html = copy.outerHTML;
                    if (html.length > 250000) return;
                    localStorage.setItem('nxtweek.shell', JSON.stringify({
                        path: '/', day: today(), user: localStorage.getItem('nxtweek.activeUserKey') || localStorage.getItem('nxtweek.guestId'),
                        dir: document.documentElement.dir, lang: document.documentElement.lang, html
                    }));
                } catch { /* a full or blocked storage: no instant start next time */ }
            }, 700);
        },
        hide() {
            const el = document.getElementById('mk-shell');
            if (!el || el.dataset.hiding) return;
            el.dataset.hiding = '1';
            el.style.transition = 'opacity .15s ease';
            el.style.opacity = '0';
            setTimeout(() => el.remove(), 160);
        }
    };
})();

// iPhone feedback for the main taps happens inside the tap (iOS ignores it later); Android vibrates from the app code.
document.addEventListener('click', e => {
    if (!window.nxtweek.haptic.ios) return;
    if (e.target.closest?.('.mk-check, .mk-next .mk-btn, .mk-ring-figure.is-tap, .mk-buy-chip, .mk-trip-start, .mk-checkin .mk-btn, .mk-quickadd-add, .mk-pick-row'))
        window.nxtweek.buzz(10);
}, true);
