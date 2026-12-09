# Security model

Makdous keeps health data in the Firebase Realtime Database: body measurements (`body`), the nutrition profile
(`nutritionProfile`) and weekly progress photos (`progressPhotos`), next to plans and shopping lists. Until 3.21 the
rules were `".read": true, ".write": true`, so anyone with the database URL could read or change all of it, and
Settings → Recover moved a device onto any account once you typed its username. This page describes what replaced
that and how to switch it on.

## Identity

- **Every device signs in with Firebase Authentication, anonymously.** `wwwroot/firebase-email-auth.js` does this
  on start (`signInAnonymously`) and keeps the session in the browser. The uid identifies the device, not a person.
- **Every database request carries the device's ID token.** `FirebaseAuthHandler` adds `auth=<idToken>` (and, on
  the emulator, `ns=`) when the request is sent. It runs inside `OfflineHandler`, so the offline cache and outbox
  never store a token. Live updates (`nxtweek.watch`) add a fresh token every time they connect.
- **An account is a key with members.** Data stays at `users/{key}`. The key is opaque: new accounts are
  `guest_<32 hex>`, older ones may be a username or a sanitized e-mail. `members/{key}/{uid}` lists the devices
  that may use the key. A household that shares one account on two phones has two members. A synced friend is
  never a member. Sync gives access to a few paths only (see below).
- **`authKeys/{uid}` says which key a device uses.** The rules accept it only when the device is a member of that
  key. Rules that let one account see another's data use it to know who is asking.
- **Usernames are labels.** `usernames/{name}` → `{ userKey }`. Picking or changing a username no longer moves the
  data to a new key. Only the reservation and `users/{key}/username` change, so friends, sync and requests keep
  pointing at the same key.

## Who may read and write what (`database.rules.json`)

| Path | Read | Write |
|---|---|---|
| `MealCatalog/*` | anyone | signed-in devices; never a delete (the app archives) |
| `MealPhotos/*` | anyone | signed-in devices; must be a `data:image/` URL under 1 MB |
| `PhotoQuota/{key}` | members of `{key}` | only the photo worker (database secret) |
| `usernames/{name}` | signed-in devices | take a free name for a key you are a member of; change or free it only as a member of its key |
| `authKeys/{uid}` | that device | that device, pointing only at a key it is a member of |
| `members/{key}` | members | see "Joining an account" |
| `recovery/{key}` | **nobody** | members of `{key}` |
| `users/{key}` (everything, health data included) | members | members |
| `users/{key}/uid`, `username`, `displayName` | signed-in devices (already public in `usernames/`) | members |
| `users/{key}/days`, `weeklyPlan`, `favoriteMealIds`, `selectedMealIds`, `friendIds`, `friendKeys`, `firstWeekAutoFilled`, `shareNutrition`, `shareStats`, `sharedReview`, `sync` | members, and friends: devices whose key is in `users/{key}/friendKeys` | members; the sync partner also writes `days` |
| `users/{key}/shopping`, `shoppingRoutes`, `shoppingHistory`, `shoppingDismissed` | members and the sync partner (`users/{key}/sync/partner`) | the same |
| `users/{key}/incomingFriendRequests/{sender}` | members, and the sender | members, and the sender (sends or withdraws it) |
| `users/{key}/friendKeys/{me}` | (as above) | members; also the one who accepts a request, while that request is still waiting |
| `users/{key}/syncRequest` | members, and the friend it is from | members; a friend writes its own request or withdraws it |
| `users/{key}/syncOutgoing` | members, and the friend it was sent to | members; the friend it was sent to may clear it |
| `users/{key}/sync` | members and friends | members; the friend who was asked creates it (only while the request waits); either partner deletes it |
| anything else | nobody | nobody |

Friends never see `body`, `nutritionProfile`, `progressPhotos`, `mealPhotos`, `mealPrefs` or anything not listed
above. A friend can read `days`, though, so they can work out calories from a week even when sharing nutrition is
off. That was already true before 3.21. Moving shared numbers out of `days` would fix it.

Nobody writes another person's lists. When you accept a request, you add yourself to the sender's `friendKeys`.
The sender's own `friendIds` and outgoing list catch up on their next start (`IUserService.ReconcileFriendsAsync`,
rules in `FriendLists`). That same step copies `friendIds` into `friendKeys` for friendships made before 3.21.

## Joining an account

A device becomes a member of a key in exactly three ways:

1. **A new key.** A device may claim `guest_<32 hex>` when it has no members, no data and no recovery code. That is
   every new guest. `AccountAccess.EnsureAsync` does it on start, before anything is written under `users/{key}`.
2. **An existing member adds it.**
3. **A recovery code.** The device writes a hash into `members/{key}/{uid}`. The rules accept it only when it equals
   `recovery/{key}/hash`, which no device can read.

### Recovery codes

- A code is 20 characters of Crockford base32 (100 random bits), shown as `XXXX-XXXX-XXXX-XXXX-XXXX`
  (`RecoveryCode`, tested). Typing forgives case, spaces, dashes, `O` for `0`, and `I`/`L` for `1`.
- The code is shown once: right after a username is chosen when the account has none yet, or from Settings →
  Recovery code. Only `sha256("makdous-recovery-v1:{key}:{code}")` is stored, at `recovery/{key}/hash`. Making a
  new code replaces the old one.
- Settings → Recover My Plan asks for the username (or the e-mail the account is keyed by) **and** the code. A
  username alone no longer opens anything.
- Known limit: the stored hash works as the verifier. Someone with an admin export of the database could use it to
  join. A Cloud Function that hashes the code on the server would close that gap. For now, keep exports private.

### Why legacy keys cannot be claimed by "first one to ask"

The obvious migration is to let any device claim a key nobody holds yet. That puts the takeover back. While the
database was open, every key could be listed (`GET /users.json?shallow=true`), and usernames are public anyway. The
first device to claim `sara` would get Sara's data, whoever it belongs to. So the rules have no such path. Existing
data is claimed only while the old open rules are still live (when the new rules add nothing), or by the owner.

## Migration (what the owner does)

1. **Enable Anonymous sign-in.** Firebase Console → Authentication → Sign-in method → Anonymous → Enable. Check that
   the app's domains are under Authentication → Settings → Authorized domains (`meal-planner-af799.web.app`,
   `meal-planner-af799.firebaseapp.com`, any custom domain, `localhost`).
2. **Fill in the Web App config** in `MealPlanner.Web/wwwroot/appsettings.json` (`ApiKey`, `AppId`; from Project
   settings → Your apps → Web app). These values are public identifiers, not secrets. Until they are set, the app
   sends no token and keeps working against the open rules.
3. **Deploy the app, not the rules.** The hosting workflows deploy hosting only. Every device that opens the new
   version signs in and becomes a member of the key it already uses: under the open rules the claim always
   succeeds. It also fills `authKeys` and `friendKeys`. People with a username are asked to save a recovery code
   right away; everyone else finds it under Settings → Recovery code.
4. **Wait** (two to four weeks is reasonable) so that regular users open the app at least once.
5. **Audit before closing the door.** Export the database (Console → Realtime Database → ⋮ → Export JSON) and run
   `node tools/audit-members.mjs export.json`. It lists keys with data but no members (they will be locked out), uids
   that claimed several keys (a device that switched accounts, or someone grabbing accounts while the database was
   open), and keys with unusually many members. Remove a suspicious member entry in the console.
6. **Deploy the rules:** `firebase deploy --only database` (with `.firebaserc` pointing at `meal-planner-af799`).
   From then on, each request is checked.
7. **Give the photo worker a credential.** It reads `users/{key}` and writes `PhotoQuota`, which the rules now keep
   private. Set a database secret (Console → Project settings → Service accounts → Database secrets) as the worker
   secret: `wrangler secret put FIREBASE_AUTH`, or in the Cloudflare dashboard as a secret named `FIREBASE_AUTH`. Do
   this before step 6, because the worker sends it whenever it is set.
8. **People who were locked out** see "This device can't open its plan" with their device ID. If they still have a
   recovery code, it opens the plan. Otherwise, check out of band that it is really them, then add
   `members/{key}/{deviceId}: true` (and nothing else) in the console. "Start a new plan on this device" gives them
   a fresh account in the meantime.

To roll back, deploy the previous `database.rules.json`. The new paths (`members`, `authKeys`, `recovery`,
`friendKeys`) do no harm under open rules.

## Running locally without touching production

`dotnet run --project MealPlanner.Web` runs as **Development** and loads `wwwroot/appsettings.Development.json`.
That file points at the **Firebase Emulator Suite** with the demo project `demo-makdous`. The `demo-` prefix means
the emulators never reach a real project. Start the emulators first (they need Java 11+):

```bash
npx firebase-tools emulators:start --project demo-makdous --only auth,database
dotnet run --project MealPlanner.Web          # http://localhost:5186, emulator data and rules
```

The emulator loads `database.rules.json`, so local runs exercise the real rules. The emulator UI at
http://127.0.0.1:4000 shows the data and lets you edit it. The catalog seeder fills the empty emulator on the first
run. The photo worker still reads the production database, so meal photos, steps and details from the worker say
"unknown account" for emulator accounts.

To run against another Firebase project (a staging copy, say), put its values in `appsettings.Development.json` and
leave `Namespace` and `AuthEmulatorUrl` empty. Production is used only by a published build
(`dotnet publish -c Release`), or on purpose with
`dotnet run --project MealPlanner.Web --no-launch-profile -e ASPNETCORE_ENVIRONMENT=Production` (remember that seeding then writes catalog rows to production).
