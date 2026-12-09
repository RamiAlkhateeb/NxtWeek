// Firebase Authentication for Makdous. Every visitor is signed in anonymously, so each database request carries an
// ID token and the security rules (database.rules.json) know which device is asking; see docs/security.md.
// The config comes from appsettings(.Development).json through nxtweek.firebase.init, called from Program.cs.
(() => {
  window.nxtweek ??= {};
  const SDK = 'https://www.gstatic.com/firebasejs/12.18.0';
  let config = null, auth = null, sdk = null, error = '';
  let resolveConfig, resolveUser;
  const configured = new Promise(r => { resolveConfig = r; });
  const signedIn = new Promise(r => { resolveUser = r; });

  const ready = (async () => {
    config = await configured;
    if (!config?.apiKey) { resolveUser(null); return null; } // not configured: requests go without a token
    try {
      const [appSdk, authSdk] = await Promise.all([import(`${SDK}/firebase-app.js`), import(`${SDK}/firebase-auth.js`)]);
      sdk = authSdk;
      const app = appSdk.getApps().length ? appSdk.getApp() : appSdk.initializeApp({
        apiKey: config.apiKey, authDomain: config.authDomain, projectId: config.projectId, appId: config.appId, databaseURL: config.databaseUrl
      });
      auth = authSdk.getAuth(app);
      if (config.authEmulatorUrl) authSdk.connectAuthEmulator(auth, config.authEmulatorUrl, { disableWarnings: true });
      authSdk.onAuthStateChanged(auth, async current => {
        if (current) { resolveUser(current); return; }
        try { await authSdk.signInAnonymously(auth); }
        catch (e) { error = e?.message || 'Anonymous sign-in failed.'; resolveUser(null); }
      });
      return auth;
    } catch (e) { error = e?.message || 'Firebase could not start.'; resolveUser(null); return null; }
  })();

  // The signed-in user. Only the first call waits, at most 10 s, for the first sign-in (offline, a remembered user is
  // there at once); later calls answer straight away, so a failed sign-in never slows every request.
  let firstWait = null;
  const current = async () => {
    await ready;
    if (!auth) return null;
    if (auth.currentUser) return auth.currentUser;
    firstWait ??= Promise.race([signedIn, new Promise(r => setTimeout(r, 10000))]);
    await firstWait;
    return auth.currentUser ?? null;
  };
  const token = async () => { try { const u = await current(); return u ? await u.getIdToken() : null; } catch { return null; } };

  window.nxtweek.firebase = {
    init(options) { resolveConfig(options || {}); },
    async uid() { return (await current())?.uid ?? null; },
    idToken: token,
    // The query the database needs on a URL built in JS (live streaming): the token and the emulator namespace.
    async dbQuery() {
      await ready;
      const parts = [];
      const t = await token();
      if (t) parts.push(`auth=${encodeURIComponent(t)}`);
      if (config?.namespace) parts.push(`ns=${encodeURIComponent(config.namespace)}`);
      return parts.join('&');
    },
    lastError() { return error; }
  };

  // E-mail link sign-in (kept from before; no link is sent by the app today). The anonymous user is upgraded in place,
  // so the device keeps its uid and with it the accounts it is a member of.
  const user = async u => u && !u.isAnonymous ? ({ uid: u.uid, authUid: u.uid, email: u.email || '', displayName: u.email || '', idToken: await u.getIdToken(), isGuest: false }) : null;
  const pending = () => auth && sdk.isSignInWithEmailLink(auth, window.location.href);
  const pendingUsername = () => { const url = new URL(window.location.href); const direct = url.searchParams.get('linkUsername'); if (direct) return direct; const continueUrl = url.searchParams.get('continueUrl'); return continueUrl ? new URL(continueUrl).searchParams.get('linkUsername') || '' : ''; };
  window.nxtweek.emailAuth = {
    async getCurrentUser() { return user(await current()); },
    async hasPendingLink() { await ready; return Boolean(pending()); },
    async getPendingUsername() { await ready; return pendingUsername(); },
    async completeStoredLink() { await ready; const email = localStorage.getItem('nxtweek.emailForSignIn'); return email && pending() ? this.completeLink(email) : null; },
    async completeLink(email) {
      await ready;
      if (!auth) throw new Error(error || 'Firebase is not configured.');
      if (!pending()) return null;
      const now = await current();
      const result = now?.isAnonymous
        ? await sdk.linkWithCredential(now, sdk.EmailAuthProvider.credentialWithLink(email, window.location.href))
        : await sdk.signInWithEmailLink(auth, email, window.location.href);
      localStorage.removeItem('nxtweek.emailForSignIn');
      return user(result.user);
    },
    // Signing out of the app only forgets the e-mail on this device. The Firebase session stays: it is what makes
    // this device a member of its account, and dropping it would lock the device out of its own data.
    async signOut() { }
  };
})();
