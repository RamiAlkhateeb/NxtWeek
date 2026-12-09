# Makdous (مكدوس)

Makdous (formerly NxtWeek) is a weekly meal planner for family home cooking, available in **Arabic (RTL), English
and German**. It is a Blazor WebAssembly PWA with a mobile-first interface styled after the sibling Syrian Radio app:
a light grey page, white rounded cards, near-black text, a pink-red accent and black round primary buttons.

## Screenshots

<p align="center">
  <img src="https://ramialkhateeb.github.io/assets/projects/nxtweek/2.webp" alt="Week plan" width="260">
  <img src="https://ramialkhateeb.github.io/assets/projects/nxtweek/3.webp" alt="Shopping list" width="260">
  <img src="https://ramialkhateeb.github.io/assets/projects/nxtweek/1.webp" alt="AI Assistant" width="260">
</p>

More screens, in Arabic and dark mode, are in [`docs/screenshots`](docs/screenshots).

## What it does

- **Week**: four meal slots a day, calorie, protein and water rings, the next meal with one-tap "Mark as eaten", a
  day strip that swipes a week at a time, Month view, moving and copying meals, Surprise my week, and a Sunday review.
- **Meals**: search, meal-type chips, favourites, "Your top meals", meal pages with ingredients, nutrition, recipe
  steps and a cooking mode with timers. AI photos come from the photo worker; a flat illustration is the fallback.
- **Shopping**: shopping by servings from the week's meals, stores with logos, Buy again, Buy later, sharing as text.
- **Progress**: weight and waist, the weekly summary, badges and a private weekly photo.
- **Friends**: friend requests by username, friends' weeks, optional sharing of calories and protein, a protein
  challenge, and sync with one friend (mirrored meals and a shared shopping list).
- Guest mode first: no sign-up needed. Offline reads and an outbox for writes. Undo for changes that are easy to regret.

`CLAUDE.md` describes every feature and its rules in detail.

## Routes

| Route | Purpose |
|---|---|
| `/` | Week |
| `/month` | Month view |
| `/meals` | Meal library |
| `/meal/{mealId}` | Meal page: ingredients, nutrition, recipe steps |
| `/meal/{mealId}/cook` | Cooking mode |
| `/shopping` | Shopping list by store |
| `/progress` | Weight, waist, weekly summary, badges, weekly photo |
| `/progress/log` | Log weight and waist |
| `/review?week=` | Sunday review of a week |
| `/friends` | Friends, requests, sync |
| `/ai-plan` | On-device assistant |
| `/setup`, `/welcome` | First-run setup: goal, about you, meal times, targets |
| `/settings` | Settings (You, App, Account, recovery code) |
| `/settings/profile` | Body data and targets |
| `/settings/meals` | Meal times |
| `/settings/install` | Add-to-home-screen guide |
| `/settings/recover` | Open your plan on this device with a recovery code |
| `/signin` | E-mail sign-in |

## Data

Firebase Realtime Database is the source of truth, reached over its REST API through `FirebaseRest`. Each account
lives under `users/{key}`. Shared data sits at the top level:

| Data | Path |
|---|---|
| Meal catalog (shared) | `MealCatalog/{id}` |
| AI meal photos (shared) | `MealPhotos/{mealId}` |
| Photos drawn per account per week (photo worker) | `PhotoQuota/{key}/{monday}` |
| Username reservations | `usernames/{name}` → `{ userKey }` |
| Devices allowed to use an account | `members/{key}/{uid}` |
| The account a device uses | `authKeys/{uid}` |
| Recovery code hash (never readable) | `recovery/{key}/hash` |
| Day slots and water | `users/{key}/days/{yyyy-MM-dd}` (old `weeklyPlan` is still read) |
| Favourites | `users/{key}/favoriteMealIds` |
| Meal times and preferences | `users/{key}/mealPrefs` |
| Body data, goal, targets (health data) | `users/{key}/nutritionProfile` |
| Weight and waist (health data) | `users/{key}/body/{yyyy-MM-dd}` |
| Weekly progress photo (health data) | `users/{key}/progressPhotos/{monday}` |
| Shopping list, store routes, purchase history | `users/{key}/shopping`, `shoppingRoutes`, `shoppingHistory` |
| Friends | `users/{key}/friendIds`, `friendKeys`, `incomingFriendRequests`, `outgoingFriendRequestIds` |
| Sharing and sync | `users/{key}/shareNutrition`, `shareStats`, `sharedReview`, `sync`, `syncRequest`, `syncOutgoing` |

`CLAUDE.md` has the full list. Profile writes use `PATCH` and targeted paths, never a whole-node `PUT`, so sibling
subtrees are never dropped.

## Security model

The full design is in [`docs/security.md`](docs/security.md). In short:

- Every device signs in with **Firebase Anonymous Authentication**. Each database request carries its ID token.
- An account is a key with **members** (`members/{key}/{uid}`). Only members read or write `users/{key}`, health data
  included. Friends read a narrow set of paths (the week's meals, favourites and what the owner chose to share), only
  when the owner lists them in `friendKeys`. The sync partner also reads and writes the days and the shared shopping
  list. The catalog and meal photos stay public.
- A new device joins an existing account only with its **recovery code**. The code is shown once and only a hash is
  stored, which nobody can read. A username alone never opens an account.
- Existing accounts are claimed during a migration window before the rules are deployed. Rules that let the first
  device to ask claim a key would bring the takeover back. See "Migration" in `docs/security.md` for what the owner
  must do.

## Run locally

Requirements: .NET 10 SDK; for the database, Node and Java 11+ for the Firebase emulators.

```bash
npx firebase-tools emulators:start --project demo-makdous --only auth,database
dotnet run --project MealPlanner.Web      # http://localhost:5186
dotnet test MealPlanner.Tests
node --test photo-worker/test/*.test.js
```

`dotnet run` uses `wwwroot/appsettings.Development.json`, which points at the local emulators (`demo-makdous`, so
nothing ever reaches a real project). The emulator loads `database.rules.json`, and the seeder fills its empty
catalog. Production settings are in `wwwroot/appsettings.json` and are used by published builds. `docs/security.md`
explains how to run against a different project.

## Deployment

| Workflow | When | What |
|---|---|---|
| `.github/workflows/firebase-hosting-merge.yml` | push to `main` | `dotnet test`, `dotnet publish`, deploy to Firebase Hosting (live) |
| `.github/workflows/firebase-hosting-pull-request.yml` | pull request | `dotnet test`, `dotnet publish`, deploy a Firebase Hosting preview channel |
| `.github/workflows/photo-worker.yml` | push to `main` touching `photo-worker/` | test and deploy the Cloudflare photo worker |

The hosting workflows do not deploy the database rules. Deploy them with `firebase deploy --only database` once the
migration steps in `docs/security.md` are done. The photo worker is described in
[`photo-worker/README.md`](photo-worker/README.md).

## Architecture

```text
MealPlanner.slnx
├── MealPlanner.Shared/   Pages, components, models, services and the pure, tested rules (Nutrition/, Offline/)
├── MealPlanner.Web/      Blazor WebAssembly host: Program.cs, App.razor, wwwroot, browser services
├── MealPlanner.Tests/    xUnit tests
├── photo-worker/         Cloudflare Worker: AI meal photos, recipe steps, meal details, store logos
├── lib/Nxt.UI/           Shared UI components (git submodule)
└── tools/                Maintenance scripts (audit-members.mjs for the security migration)
```

## Tech stack

- C# and Razor, Blazor WebAssembly on `net10.0`
- Firebase Realtime Database (REST and streaming), Firebase Authentication (anonymous)
- Cloudflare Workers AI for photos and text
- PWA manifest and service worker

## License

[MIT](LICENSE) © 2026 Rami Alkhateeb
