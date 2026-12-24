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

    return isIos && !isStandalone && !this.isInvite() && localStorage.getItem(storageKey) !== 'true';
  },
  // Somebody who opens an invitation sees the invitation; how to install waits for the next start.
  isInvite: () => location.pathname.startsWith('/invite/'),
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
    if (isStandalone || this.isInvite()) return false;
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
    const backdrops = document.querySelectorAll('.nxt-sheet-backdrop, .mk-pop-veil');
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

// Bottom sheets that move like native ones. A tall sheet opens at about 60% of the screen (the "half" detent) with its
// content scrolling inside, so every button stays reachable; dragging its top (the grab handle and title) up opens it to
// full height. Dragging down (from the top, or from content scrolled to its top) follows the finger; on release a flick
// or the nearest resting place decides: full, half, or closed. While a sheet is open the page behind scales back.
(function nativeSheets() {
  const reduce = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const vh = () => window.innerHeight;
  const halfH = () => Math.round(vh() * 0.6);
  const fullH = sheet => Math.min(sheet.scrollHeight, Math.round(vh() * 0.9));
  // The meal panel is short and its main button must show, so it never rests at half height.
  const restsAtHalf = sheet => sheet.scrollHeight > vh() * 0.75 && !sheet.classList.contains('mk-meal-sheet');
  const ease = 'cubic-bezier(.2,.9,.3,1)';
  const animate = (sheet, on) => {
    sheet.style.transition = on && !reduce() ? `translate .3s ${ease}, max-height .3s ${ease}` : 'none';
  };
  const setHalf = (sheet, half) => {
    sheet.dataset.detent = half ? 'half' : 'full';
    sheet.classList.toggle('is-half', half);
    sheet.style.maxHeight = half ? `${halfH()}px` : '';
  };
  const close = sheet => {
    animate(sheet, true);
    sheet.style.translate = `0 ${sheet.offsetHeight}px`;
    setTimeout(() => sheet.closest('.nxt-sheet-backdrop')?.click(), reduce() ? 0 : 280);
  };

  // New sheets: tall ones rest at half height; the page behind is marked for the scale-back.
  const seen = new WeakSet();
  const scan = () => {
    const open = document.querySelectorAll('.nxt-sheet-backdrop').length > 0;
    document.documentElement.classList.toggle('mk-sheet-open', open);
    const page = document.querySelector('#app .mk-page');
    if (page) {
      if (open && !page.style.transformOrigin) page.style.transformOrigin = `50% ${Math.round(window.scrollY + vh() * 0.35)}px`;
      if (!open) page.style.removeProperty('transform-origin');
    }
    document.querySelectorAll('.nxt-sheet').forEach(sheet => {
      if (seen.has(sheet)) return;
      seen.add(sheet);
      requestAnimationFrame(() => {
        animate(sheet, false);
        setHalf(sheet, restsAtHalf(sheet));
      });
    });
  };
  new MutationObserver(scan).observe(document.documentElement, { childList: true, subtree: true });

  // More content unfolded in a sheet: open it fully and bring the end of that content into view.
  window.nxtweek.sheetReveal = el => {
    const sheet = el?.closest?.('.nxt-sheet');
    if (!sheet) return;
    animate(sheet, true);
    setHalf(sheet, false);
    requestAnimationFrame(() => sheet.scrollTo({ top: sheet.scrollHeight, behavior: reduce() ? 'auto' : 'smooth' }));
  };

  let drag = null;
  const scrolledToTop = (el, sheet) => {
    for (let n = el; n && n !== sheet.parentElement; n = n.parentElement)
      if (n.scrollTop > 0) return false;
    return true;
  };
  document.addEventListener('touchstart', e => {
    const sheet = e.target.closest?.('.nxt-sheet');
    if (!sheet || e.touches.length !== 1 || e.target.closest('input, textarea, select, [role="slider"], .mk-crop-view')) return;
    const y = e.touches[0].clientY;
    const grip = y - sheet.getBoundingClientRect().top < 56;   // the handle and the title
    if (!grip && !scrolledToTop(e.target, sheet)) return;
    drag = { sheet, grip, half: sheet.dataset.detent === 'half', startH: sheet.offsetHeight, x: e.touches[0].clientX, y, samples: [[performance.now(), y]], dy: 0, mode: null };
  }, { passive: true });
  document.addEventListener('touchmove', e => {
    if (!drag) return;
    const p = e.touches[0], dx = p.clientX - drag.x, dy = p.clientY - drag.y;
    if (!drag.mode) {
      if (Math.abs(dx) > Math.abs(dy)) { if (Math.abs(dx) > 8) drag = null; return; }
      if (Math.abs(dy) < 6) return;
      if (dy < 0) {
        if (!(drag.grip && drag.half)) { drag = null; return; }   // up on content is scrolling it
        drag.mode = 'grow';
      } else drag.mode = 'down';
      animate(drag.sheet, false);
    }
    drag.dy = dy;
    drag.samples.push([performance.now(), p.clientY]);
    if (drag.samples.length > 6) drag.samples.shift();
    if (drag.mode === 'grow') drag.sheet.style.maxHeight = `${Math.min(fullH(drag.sheet), drag.startH - dy)}px`;
    else drag.sheet.style.translate = `0 ${Math.max(0, dy)}px`;
    if (e.cancelable) e.preventDefault();
  }, { passive: false });
  const end = () => {
    if (!drag) return;
    const { sheet, mode, half, startH, dy, samples } = drag;
    drag = null;
    if (!mode) return;
    const [t0, y0] = samples[0], [t1, y1] = samples[samples.length - 1];
    const v = (y1 - y0) / Math.max(1, t1 - t0);   // px per ms; down is positive
    animate(sheet, true);
    if (mode === 'grow') {
      const toFull = v < -0.3 || -dy > (fullH(sheet) - startH) / 2;
      setHalf(sheet, !toFull);
      return;
    }
    // down
    const canHalf = !half && restsAtHalf(sheet);
    const gap = Math.max(0, startH - halfH());
    if (half) {
      if (dy > Math.min(140, startH * 0.3) || (v > 0.6 && dy > 40)) return close(sheet);
    } else if (canHalf && (dy > gap + 120 || v > 1.4)) return close(sheet);
    else if (canHalf && (dy > gap / 2 || v > 0.5)) { sheet.style.translate = ''; setHalf(sheet, true); return; }
    else if (!canHalf && (dy > Math.min(140, startH * 0.3) || (v > 0.6 && dy > 40))) return close(sheet);
    sheet.style.translate = '';
  };
  document.addEventListener('touchend', end);
  document.addEventListener('touchcancel', end);
})();

// Live updates without polling: Firebase's REST streaming (Server-Sent Events) on one narrow path.
// The callback runs when the data there changes (not for the first snapshot, nor for a reconnect that
// brings the same data), and when the tab becomes visible again after being hidden. The address carries the account's
// key, which runs out after an hour: Firebase then closes the stream, and it is opened again with a new address.
(function liveWatch() {
  const watches = new Map();
  let next = 1;
  window.nxtweek.watch = (dotnetRef, method, address) => {
    const id = next++;
    const w = { last: undefined, timer: 0, retry: 0, wait: 2000, source: null, done: false, opened: 0 };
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
    const open = async () => {
      clearTimeout(w.retry);
      w.source?.close();
      w.source = null;
      // The address takes a moment, and the retry and a return to the app can both ask for one: only the last one opens.
      const mine = ++w.opened;
      let url;
      try { url = await dotnetRef.invokeMethodAsync(address); } catch { return; }
      if (w.done || mine !== w.opened) return;
      let source;
      try { source = w.source = new EventSource(url); } catch { return; /* no streaming: the visibility reload below still works */ }
      const again = () => {
        if (w.done || w.source !== source) return;
        source.close();
        w.source = null;
        w.retry = setTimeout(open, w.wait);
        w.wait = Math.min(w.wait * 2, 300000);
      };
      source.addEventListener('put', e => { w.wait = 2000; onPut(e); });
      source.addEventListener('patch', () => { w.last = null; fire(); });
      source.addEventListener('auth_revoked', again);
      source.addEventListener('cancel', again);
      source.addEventListener('error', () => { if (source.readyState === EventSource.CLOSED) again(); }); // else the browser reconnects
    };
    open();
    w.visible = () => {
      if (document.visibilityState !== 'visible') return;
      if (!w.source) { w.wait = 2000; open(); }
      fire();
    };
    document.addEventListener('visibilitychange', w.visible);
    watches.set(id, w);
    return id;
  };
  window.nxtweek.unwatch = id => {
    const w = watches.get(id);
    if (!w) return;
    w.done = true;
    clearTimeout(w.timer);
    clearTimeout(w.retry);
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

// One tab at a time: resolves when it is this one's turn, with release() for the next. A tab the phone has put to sleep
// must not hold up the others, so after a while it goes on without waiting any longer.
window.nxtweek.turn = name => new Promise(resolve => {
    const free = { release() { } };
    if (!navigator.locks) { resolve(free); return; }
    const patience = new AbortController();
    const timer = setTimeout(() => patience.abort(), 15000);
    navigator.locks.request(name, { signal: patience.signal }, () => {
        clearTimeout(timer);
        return new Promise(done => resolve({ release: done }));
    }).catch(() => resolve(free));
});

// Another account opens on this phone, or this one leaves it: everything kept of it goes, so nobody finds it later.
// The language, the look and the gesture tips are the phone's own and stay. The Gemini key is a person's, so it goes.
window.nxtweek.forgetAccount = () => {
    const mine = ['nxt.ai.key', 'nxtweek.geminiApiKey', 'nxtweek.shell', 'nxtweek.heartsSeen', 'nxtweek.shopTrip', 'nxtweek.shopCollapsed', 'nxtweek.photoOwnerCode', 'nxtweek.protectSeen'];
    for (const key of Object.keys(localStorage))
        if (mine.includes(key) || key.startsWith('nxtweek.offline.')) localStorage.removeItem(key);
};

// A changed username used to leave a copy of the whole account here, body data included (OfflineMerge.IsWholeAccount).
try { Object.keys(localStorage).filter(k => /^nxtweek\.offline\.get:users\/[^/?]+$/.test(k)).forEach(k => localStorage.removeItem(k)); } catch { }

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

// Swipe the week's days (.mk-wk) sideways for another week: towards the reading start for a later one. They follow the
// finger a little; vertical scrolling, taps and a lifted meal (dragMeal) are left alone.
window.nxtweek.swipeWeeks = (() => {
    const watched = new Map();
    let next = 1;
    return {
        watch(root, dotnetRef, method) {
            const id = next++;
            let s = null;
            const dragging = () => document.documentElement.classList.contains('mk-is-dragging');
            const start = e => {
                const grid = e.target.closest?.('.mk-wk');
                s = grid && e.touches.length === 1 ? { grid, x: e.touches[0].clientX, y: e.touches[0].clientY, t: performance.now(), dx: 0, active: false } : null;
            };
            const move = e => {
                if (!s) return;
                if (dragging()) { s.grid.style.transform = ''; s = null; return; }
                const dx = e.touches[0].clientX - s.x, dy = e.touches[0].clientY - s.y;
                if (!s.active) {
                    if (Math.abs(dy) > 10 && Math.abs(dy) >= Math.abs(dx)) { s = null; return; }
                    if (Math.abs(dx) < 12) return;
                    s.active = true;
                    s.grid.style.transition = 'none';
                }
                s.dx = dx;
                s.grid.style.transform = `translateX(${dx * 0.35}px)`;
                if (e.cancelable) e.preventDefault();
            };
            const end = () => {
                if (!s) return;
                const st = s; s = null;
                if (!st.active) return;
                st.grid.style.transition = 'transform .18s ease-out';
                st.grid.style.transform = '';
                const fast = Math.abs(st.dx) > 30 && Math.abs(st.dx) / Math.max(1, performance.now() - st.t) > 0.4;
                if (Math.abs(st.dx) < 70 && !fast) return;
                const later = (getComputedStyle(root).direction === 'rtl') ? st.dx > 0 : st.dx < 0;
                dotnetRef.invokeMethodAsync(method, later ? 1 : -1).catch(() => { });
            };
            root.addEventListener('touchstart', start, { passive: true });
            root.addEventListener('touchmove', move, { passive: false });
            root.addEventListener('touchend', end);
            root.addEventListener('touchcancel', end);
            watched.set(id, () => {
                root.removeEventListener('touchstart', start);
                root.removeEventListener('touchmove', move);
                root.removeEventListener('touchend', end);
                root.removeEventListener('touchcancel', end);
            });
            return id;
        },
        unwatch(id) { watched.get(id)?.(); watched.delete(id); }
    };
})();

// A panel that opens under the button it belongs to (Popover.razor): centred on the button as far as the screen allows, and
// above it when there is no room between the button and the tab bar. Closing gives the focus back to the button.
window.nxtweek.popover = {
    open(panel, anchorId) {
        const anchor = document.getElementById(anchorId);
        if (!panel) return;
        if (anchor) {
            const r = anchor.getBoundingClientRect(), gap = 8, edge = 14;
            const w = panel.offsetWidth, h = panel.offsetHeight;
            const floor = (document.querySelector('.mk-nav')?.getBoundingClientRect().top ?? window.innerHeight) - gap;
            const left = Math.max(edge, Math.min(r.left + r.width / 2 - w / 2, document.documentElement.clientWidth - w - edge));
            const above = r.bottom + gap + h > floor && r.top - gap - h > edge;
            const top = above ? r.top - gap - h : Math.max(edge, Math.min(r.bottom + gap, floor - h));
            // right, not inset-inline-end: in Arabic that is the left edge, and would undo it.
            Object.assign(panel.style, { left: `${left}px`, top: `${top}px`, right: 'auto', transformOrigin: `${r.left + r.width / 2 - left}px ${above ? '100%' : '0'}` });
        }
        panel.classList.add('is-placed');
        panel.focus({ preventScroll: true });
    },
    closed(anchorId) { document.getElementById(anchorId)?.focus({ preventScroll: true }); }
};

// Drag a meal: hold a planned meal of the week ([data-cell][data-drag]) until it lifts, then drag it onto any other
// place ([data-cell], "yyyy-MM-dd/Slot"). Before it lifts, moving the finger scrolls as usual; once
// lifted the page does not scroll (it creeps near the top and bottom edges instead). Release over a target calls
// dotnetRef[method](fromCell, toCell); anywhere else puts it back. The click that follows is swallowed.
window.nxtweek.dragMeal = (() => {
    const watched = new Map();
    let next = 1;
    const reduce = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    return {
        watch(root, dotnetRef, method, holdMs = 380) {
            const id = next++;
            let s = null; // { el, cell, x, y, timer, lifted, ghost, dx, dy, target, raf, lastX, lastY }
            const targetAt = (x, y) => {
                const hit = document.elementFromPoint(x, y);
                const t = hit?.closest?.('[data-cell]');
                return t && t !== s.el && !t.closest('[inert]') ? t : null;
            };
            const lift = () => {
                s.timer = 0; s.lifted = true;
                const r = s.el.getBoundingClientRect();
                const g = s.el.cloneNode(true);
                g.removeAttribute('data-cell'); g.removeAttribute('data-drag');
                g.classList.add('mk-drag-ghost');
                Object.assign(g.style, { position: 'fixed', left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px', margin: 0, pointerEvents: 'none', zIndex: 2000 });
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
                    dotnetRef.invokeMethodAsync(method, st.cell, t.dataset.cell).catch(() => { });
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
                s = { el, cell: el.dataset.cell, x, y, lastX: x, lastY: y, lifted: false, target: null };
                s.timer = setTimeout(lift, holdMs);
            };
            const pending = (x, y) => s && !s.lifted && Math.hypot(x - s.x, y - s.y) > 8;
            // touch
            const tStart = e => {
                if (e.touches.length !== 1) return finish(false);
                const el = e.target.closest?.('[data-cell][data-drag]');
                if (!el || !root.contains(el)) return;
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
                const el = e.target.closest?.('[data-cell][data-drag]');
                if (!el || !root.contains(el)) return;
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


// The chat (ChatPage) fills exactly what the keyboard and the offline banner leave free, so its header stays in view and
// its text box sits on the keyboard, whether the browser shrinks the page or slides it. Enter sends on a computer; on a
// phone it starts a new line. The keyboard stays open while sending.
window.nxtweek.chat = (() => {
    let root = null, stop = null;
    const field = () => root?.querySelector('textarea');
    const fit = () => { const f = field(); if (f) { f.style.height = 'auto'; f.style.height = Math.min(f.scrollHeight + 2, 140) + 'px'; } };
    const close = () => { stop?.(); stop = root = null; };
    return {
        open(el) {
            close();
            if (!el) return;
            root = el;
            const vv = window.visualViewport;
            const place = () => {
                const banner = document.querySelector('.mk-offline')?.offsetHeight ?? 0;
                el.style.setProperty('--chat-top', (vv?.offsetTop ?? 0) + banner + 'px');
                el.style.setProperty('--chat-h', (vv?.height ?? window.innerHeight) - banner + 'px');
            };
            const later = () => { place(); setTimeout(place, 400); };
            const abort = new AbortController(), on = { signal: abort.signal };
            vv?.addEventListener('resize', place, on);
            vv?.addEventListener('scroll', place, on);
            for (const name of ['online', 'offline', 'orientationchange']) window.addEventListener(name, later, on);
            el.addEventListener('input', fit, on);
            el.addEventListener('mousedown', e => { if (e.target.closest('.mk-chat-send')) e.preventDefault(); }, on);
            el.addEventListener('keydown', e => {
                if (e.key !== 'Enter' || e.shiftKey || e.isComposing || e.target !== field() || !window.matchMedia('(hover: hover) and (pointer: fine)').matches) return;
                e.preventDefault();
                field().form.requestSubmit();
            }, on);
            later();
            stop = () => abort.abort();
        },
        close,
        fit,
        focus: () => field()?.focus({ preventScroll: true }),
        toEnd: () => requestAnimationFrame(() => { const list = root?.querySelector('.mk-chat-scroll'); if (list) list.scrollTop = 0; }),
        seen: () => document.visibilityState === 'visible'
    };
})();

// ---------------------------------------------------------------------------------------------------------------
// Navigation that feels native, without slowing Blazor down:
// - going deeper slides the new screen in from the reading end, going back slides it out (View Transitions; the tab
//   bar stays put); switching tabs is instant;
// - going back, or returning to a tab, puts the scroll where it was; a new screen starts at the top;
// - tapping the tab you are on scrolls to the top (or, from a screen under it, goes back to the tab's home).
// The slide is started here, before Blazor sees the navigation: link clicks are taken first and handed to
// Blazor.navigateTo once the old screen is captured, and a back (popstate) is held and replayed to Blazor the same way.
// No LocationChanging handler is registered in .NET: with one, Blazor undoes every back navigation and redoes it after
// the handler, which made the app jump back and forth. The layout calls ready() once and arrived() after each new page.
window.nxtweek.nav = (() => {
    const tabRoots = ['/', '/week', '/meals', '/shopping'];
    // The same map is in BottomNav.razor.
    const children = { '/': ['/friends', '/invite', '/chat', '/progress', '/settings', '/signin', '/review', '/ai-plan'], '/week': ['/month'], '/meals': ['/meal'], '/shopping': [] };
    const pathOf = href => new URL(href, location.href).pathname.replace(/\/+$/, '') || '/';
    const tabOf = path => tabRoots.includes(path) ? path
        : Object.keys(children).find(root => children[root].some(c => path === c || path.startsWith(c + '/'))) ?? null;
    const reduce = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const supported = typeof document.startViewTransition === 'function';
    const root = document.documentElement;
    if (supported) root.classList.add('vt-on');
    try { history.scrollRestoration = 'manual'; } catch { }
    const positions = new Map();
    let ready = false, lastPath = null, popped = false, skipNext = false, replaying = false, moving = false, movingTimer = 0;
    let kind = null, finish = null, scrollRaf = 0;

    // From the moment the address changes until the new page has its scroll, scroll events belong to no page.
    const startMoving = () => { moving = true; clearTimeout(movingTimer); movingTimer = setTimeout(() => { moving = false; }, 3000); };
    for (const name of ['pushState', 'replaceState']) {
        const original = history[name].bind(history);
        history[name] = (...args) => { startMoving(); return original(...args); };
    }
    window.addEventListener('scroll', () => {
        if (moving || scrollRaf) return;
        scrollRaf = requestAnimationFrame(() => { scrollRaf = 0; if (!moving) positions.set(location.href, window.scrollY); });
    }, { passive: true });

    const canSlide = () => supported && ready && !reduce() && typeof window.Blazor?.navigateTo === 'function';
    const kindOf = (from, to) => {
        if (from === to) return 'same';
        if (tabRoots.includes(to)) return tabOf(from) === to && !tabRoots.includes(from) ? 'back' : 'tab';
        return 'forward';
    };
    // Runs update() once the old screen is captured, and lets the slide play once the new page has rendered.
    const slide = (k, update) => {
        kind = k;
        root.classList.add('vt-' + k);
        const done = new Promise(r => { finish = r; });
        try {
            const t = document.startViewTransition(() => { update(); return Promise.race([done, new Promise(r => setTimeout(r, 700))]); });
            t.finished.catch(() => { }).finally(() => root.classList.remove('vt-forward', 'vt-back'));
            t.ready.catch(() => { });
        } catch { root.classList.remove('vt-forward', 'vt-back'); update(); }
    };
    const go = (href, k) => {
        if (!canSlide() || k === 'tab' || k === 'same') { window.Blazor?.navigateTo ? window.Blazor.navigateTo(href) : (location.href = href); return; }
        startMoving();
        slide(k, () => window.Blazor.navigateTo(href));
    };

    // Back and forward buttons, swipes and history.back(): held here (before Blazor's own listener), then replayed.
    window.addEventListener('popstate', e => {
        if (replaying) return;
        startMoving();
        if (skipNext || !canSlide()) { skipNext = false; popped = true; return; }   // Blazor handles it as it comes
        e.stopImmediatePropagation();
        const state = history.state;
        slide('back', () => {
            replaying = true;
            try { window.dispatchEvent(new PopStateEvent('popstate', { state })); } finally { replaying = false; }
        });
    }, true);

    // Restores the scroll once the page is tall enough (up to 2 s), unless the person starts scrolling first.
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

    // Taps on links: the tab you are on scrolls to the top; a link deeper (or back to a tab's home) slides.
    document.addEventListener('click', e => {
        if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
        const a = e.target.closest?.('a[href]');
        if (!a || (a.target && a.target !== '_self') || a.hasAttribute('download')) return;
        const url = new URL(a.href, location.href);
        if (url.origin !== location.origin) return;
        const tab = a.classList.contains('mk-nav-item');
        if (tab) window.nxtweek.buzz(8);
        const from = pathOf(location.href), to = pathOf(url.href);
        if (tab && from === to) {
            e.preventDefault();
            window.scrollTo({ top: 0, behavior: reduce() ? 'auto' : 'smooth' });
            return;
        }
        if (url.pathname === location.pathname && url.search === location.search) return;   // same page or an anchor
        const k = kindOf(from, to);
        if (k === 'tab' || !canSlide()) return;   // Blazor navigates as usual, at once
        e.preventDefault();   // Blazor leaves a handled click alone; its @onclick handlers still run
        go(url.href, k);
    }, true);

    return {
        ready() { ready = true; lastPath = pathOf(location.href); window.nxtweek.statusBar?.(); },
        // After each new page's first render (from the layout).
        arrived() {
            ready = true;
            const path = pathOf(location.href);
            let k = kind; kind = null;
            if (!k) k = popped ? 'back' : lastPath === null ? 'forward' : kindOf(lastPath, path);
            popped = false;
            lastPath = path;
            if (k === 'back' || k === 'tab') restore(location.href);
            else { if (k === 'forward') window.scrollTo(0, 0); moving = false; }
            finish?.(); finish = null;
            window.nxtweek.statusBar?.();
        },
        // For navigations made in code: the same slide as a link.
        go(href) { go(new URL(href, location.href).href, kindOf(pathOf(location.href), pathOf(href))); },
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
        if (e.target.closest?.('.nxt-sheet-backdrop, .mk-pop-veil, .mk-pop, .mk-addtop, input, textarea')) return;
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

// Opening the app on Home shows it as it was left, at once, while .NET starts (index.html paints the saved copy into
// #mk-shell). Home saves a copy when it has loaded today; nothing derived from body data is kept: the arcs of the calorie
// circles and what is left of the day (.mk-health) are left out, so are new messages and hearts (they may be read by then), and no copy is made while a panel is open. Photos (data URLs) are dropped to keep it small.
window.nxtweek.shell = (() => {
    let timer = 0;
    const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
    return {
        save() {
            clearTimeout(timer);
            timer = setTimeout(() => {
                try {
                    const shell = document.querySelector('#app .app-shell');
                    if (!shell || document.querySelector('.nxt-sheet-backdrop, .mk-pop') || !document.querySelector('#app .mk-home')) return;
                    const copy = shell.cloneNode(true);
                    copy.querySelectorAll('.nxt-sheet-backdrop, .mk-tip, .mk-cele, .mk-offline, .mk-home-line.is-friend, .mk-home-msgs, .mk-cal-arc, .mk-drag-ghost')
                        .forEach(n => n.remove());
                    copy.querySelectorAll('.mk-health').forEach(n => { n.textContent = '\u00a0'; });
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
    if (e.target.closest?.('.mk-check, .mk-eat, .mk-glass-add, .mk-buy-chip, .mk-trip-start, .mk-quickadd-add, .mk-pick-row, button.mk-heart, .mk-chat-send'))
        window.nxtweek.buzz(10);
}, true);

// Large titles, as in native apps: once a page's big title has scrolled away, a slim frosted bar slides in at the top
// with the title (and a back arrow on screens that have one), so you always know where you are.
window.nxtweek.topbar = (() => {
    const bar = document.createElement('div');
    bar.className = 'mk-topbar';
    bar.setAttribute('aria-hidden', 'true');
    bar.innerHTML = '<button type="button" class="mk-topbar-back" tabindex="-1"><svg viewBox="0 0 24 24"><path d="M15 6l-6 6 6 6"/></svg></button><span class="mk-topbar-title"></span>';
    const title = bar.querySelector('.mk-topbar-title'), back = bar.querySelector('.mk-topbar-back');
    let watched = null, observer = null;
    const attach = () => document.body && !bar.isConnected && document.body.appendChild(bar);
    back.addEventListener('click', () => document.querySelector('#app .mk-page .mk-header .mk-back')?.click());
    const bind = () => {
        attach();
        const h1 = document.querySelector('#app .mk-page .mk-header .mk-title');
        if (h1 === watched) { if (h1) title.textContent = h1.textContent.trim(); return; }
        observer?.disconnect();
        watched = h1;
        document.documentElement.classList.remove('mk-topbar-on');
        if (!h1 || !('IntersectionObserver' in window)) return;
        title.textContent = h1.textContent.trim();
        bar.classList.toggle('has-back', !!document.querySelector('#app .mk-page .mk-header .mk-back'));
        // Gone means above this line. A small title (the weekday on Home) is less than 20 px high, so its top is still on the screen then.
        const line = 20;
        observer = new IntersectionObserver(([entry]) => {
            const box = entry.boundingClientRect;
            document.documentElement.classList.toggle('mk-topbar-on', !entry.isIntersecting && box.height > 0 && box.top < line);
        }, { rootMargin: `-${line}px 0px 0px 0px` });
        observer.observe(h1);
    };
    let pending = 0;
    new MutationObserver(() => { if (!pending) pending = requestAnimationFrame(() => { pending = 0; bind(); }); })
        .observe(document.documentElement, { childList: true, subtree: true, characterData: true });
    return { bind };
})();

// The status bar takes the colour at the top of the screen (the header's card, or the board on Home and Week), so both read
// as one surface.
(() => {
    const sync = window.nxtweek.statusBar = () => {
        const surface = document.querySelector('#app .mk-cards, #mk-shell .mk-cards') ? '--mk-board' : '--nxt-card';
        const card = getComputedStyle(document.documentElement).getPropertyValue(surface).trim();
        if (card) document.querySelectorAll('meta[name="theme-color"]').forEach(m => { if (m.getAttribute('content') !== card) m.setAttribute('content', card); });
    };
    new MutationObserver(sync).observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
    sync();
})();

// The profile photo: a picture from the camera or the phone's photos, moved and zoomed under a circle, saved as a
// small square JPEG. Drawing it on a canvas also drops what the file says about where and when it was taken.
window.nxtweek.photoCrop = (() => {
  let image = null;    // the picked picture on a canvas of at most 1600 px, so moving it stays smooth
  let view = null;     // { canvas, range, zoom, x, y }: the point of the picture (0..1) in the middle of the circle

  const pick = camera => new Promise(resolve => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'image/*';
    if (camera) input.setAttribute('capture', 'user');
    input.hidden = true;
    document.body.append(input);   // iOS may drop a picker that is not in the page
    const done = answer => { input.remove(); resolve(answer); };
    input.addEventListener('cancel', () => done('cancelled'));
    input.addEventListener('change', () => {
      const file = input.files && input.files[0];
      if (!file) { done('cancelled'); return; }
      const url = URL.createObjectURL(file), img = new Image();
      img.onload = () => {
        const scale = Math.min(1, 1600 / Math.max(img.naturalWidth, img.naturalHeight));
        const copy = document.createElement('canvas');
        copy.width = Math.max(1, Math.round(img.naturalWidth * scale));
        copy.height = Math.max(1, Math.round(img.naturalHeight * scale));
        const pen = copy.getContext('2d');
        pen.fillStyle = '#fff';   // a see-through PNG would turn black as a JPEG
        pen.fillRect(0, 0, copy.width, copy.height);
        pen.drawImage(img, 0, 0, copy.width, copy.height);
        URL.revokeObjectURL(url);
        image = copy;
        done('ok');
      };
      img.onerror = () => { URL.revokeObjectURL(url); done('unreadable'); };
      img.src = url;
    });
    input.click();
  });

  // The square of the picture that is shown: its side, kept inside the picture whatever the zoom and place.
  const square = () => {
    const side = Math.min(image.width, image.height) / view.zoom;
    const hx = side / 2 / image.width, hy = side / 2 / image.height;
    view.x = Math.min(1 - hx, Math.max(hx, view.x));
    view.y = Math.min(1 - hy, Math.max(hy, view.y));
    return { side, left: view.x * image.width - side / 2, top: view.y * image.height - side / 2 };
  };
  const paint = (canvas, size) => {
    const { side, left, top } = square();
    const pen = canvas.getContext('2d');
    pen.imageSmoothingQuality = 'high';
    pen.drawImage(image, left, top, side, side, 0, 0, size, size);
  };
  const draw = () => { if (view && image) paint(view.canvas, view.canvas.width); };
  const zoomTo = value => {
    view.zoom = Math.min(+view.range.max, Math.max(1, value));
    view.range.value = view.zoom;
    draw();
  };

  const start = (canvas, range) => {
    if (!image) return;
    const dpr = Math.min(3, window.devicePixelRatio || 1);
    canvas.width = canvas.height = Math.round(canvas.clientWidth * dpr);
    // Faces are usually a little above the middle of a tall photo.
    view = { canvas, range, zoom: 1, x: 0.5, y: image.height > image.width ? 0.42 : 0.5 };
    range.value = 1;
    range.addEventListener('input', () => zoomTo(+range.value));
    const move = (dx, dy) => {
      const perPx = square().side / canvas.clientWidth;
      view.x -= dx * perPx / image.width;
      view.y -= dy * perPx / image.height;
      draw();
    };
    const fingers = new Map();
    const spread = () => { const [a, b] = [...fingers.values()]; return Math.hypot(a.x - b.x, a.y - b.y); };
    canvas.addEventListener('pointerdown', e => { canvas.setPointerCapture?.(e.pointerId); fingers.set(e.pointerId, { x: e.clientX, y: e.clientY }); });
    canvas.addEventListener('pointermove', e => {
      const last = fingers.get(e.pointerId);
      if (!last) return;
      const before = fingers.size === 2 ? spread() : 0, share = fingers.size;
      fingers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (before > 0) zoomTo(view.zoom * spread() / before);
      move((e.clientX - last.x) / share, (e.clientY - last.y) / share);
    });
    for (const type of ['pointerup', 'pointercancel']) canvas.addEventListener(type, e => fingers.delete(e.pointerId));
    canvas.addEventListener('wheel', e => { e.preventDefault(); zoomTo(view.zoom * (e.deltaY < 0 ? 1.08 : 1 / 1.08)); }, { passive: false });
    canvas.addEventListener('keydown', e => {
      const step = { ArrowLeft: [12, 0], ArrowRight: [-12, 0], ArrowUp: [0, 12], ArrowDown: [0, -12] }[e.key];
      if (!step) return;
      e.preventDefault();
      move(...step);
    });
    draw();
    window.nxtweek.sheetReveal(canvas);
  };

  const result = size => {
    const out = document.createElement('canvas');
    out.width = out.height = size;
    paint(out, size);
    return out.toDataURL('image/jpeg', 0.82);
  };

  return { pick, start, result, stop() { image = null; view = null; } };
})();
