# Makdous (مكدوس)

A weekly family meal planner, shipped as a **Blazor WebAssembly PWA**. Formerly
"NxtWeek". Arabic-first and RTL-capable, also available in English and German.
There is no mascot; do not add one.

## Layout

| Project | What lives there |
|---|---|
| `MealPlanner.Shared` | **All** pages, components, models and service interfaces. A Razor class library — this is where nearly every change goes. |
| `rules-test` | Tests of `database.rules.json` in Firebase's local emulator (see `docs/accounts.md`). |
| `MealPlanner.Tests` | xUnit tests, mostly for the pure logic in `MealPlanner.Shared/Nutrition` (targets, day totals, slots, stamps and check-in, weight trend, weekly summary, suggestions, shopping amounts). |
| `MealPlanner.Web` | The WASM host: `Program.cs` (DI), `App.razor`, `MainLayout`, `wwwroot` (CSS, icons, illustrations, service worker), and the browser-specific service implementations. |

```bash
dotnet build MealPlanner.slnx
dotnet run --project MealPlanner.Web      # http://localhost:5186
dotnet test MealPlanner.Tests
```

There is no npm and no bundler. Nutrition maths (targets, totals, and later suggestions and
shopping quantities) lives in `MealPlanner.Shared/Nutrition` as pure static code with tests. Bootstrap is vendored under
`wwwroot/lib` (only `bootstrap.min.css`, the one file the app loads) but the app is styled almost entirely by
`MealPlanner.Web/wwwroot/css/app.css`.

## Translation — the one rule that matters

Every user-facing string goes through `ILocalizationService`, with an entry for
**all three** languages (`ar`, `en`, `de`) in the `Translations` dictionary in
[`LocalizationService.cs`](MealPlanner.Shared/Services/LocalizationService.cs):

```razor
<h1>@Loc["week_title"]</h1>
<p>@Loc.T("meals_added_toast", meal.Name, dayLabel)</p>
```

**Never write an inline language ternary** (`Loc.IsArabic ? "..." : "..."`).
The app was full of them and every one silently fell back to Arabic the moment a
third language existed. `Loc.IsArabic` remains only for genuine RTL behaviour —
prefer `Loc.IsRtl` or `Loc.Direction` for that.

Sentences with values use positional `{0}` placeholders and `Loc.T(key, args)`,
never string concatenation: German word order is not English word order.

Dates go through the service too — `Loc.FormatDayDate`, `Loc.FormatMonthYear`,
`Loc.GetDayName`, `Loc.GetShortDayName`. Do not add another month-name array to
a page.

CSS uses logical alignment (`text-align: start`), never `right`.

## Data

Firebase Realtime Database is the **source of truth**, reached over its REST API
with an `HttpClient` that carries the account's token (`AuthHandler`, see Accounts). Every service reaches it through `FirebaseRest` (`Key` escapes a path key; `Get`,
`Put`, `Patch`, `Delete` throw on failure, `Try…` return false or null; multi-path `Patch` on a parent or `""` for changes
that must happen together). Do not build database URLs or call `HttpClient` for the database anywhere else. The offline cache (below) is a convenience only — never treat
it as authoritative.

Identity keys in `localStorage` (do **not** rename these; they are live user data):

```text
nxtweek.guestId        # "guest_<guid>" or the chosen username
nxtweek.activeUserKey
nxtweek.session        # the phone's Firebase account: uid, tokens, e-mail. Losing it means losing an account without e-mail
nxtweek.protected      # the database rules are in place (looked up again at every start)
nxtweek.language       # "ar" | "en" | "de"
nxtweek.theme
nxtweek.installOffer   # first visit, number of no's and the last one, for the offer to add the app to the Home Screen
nxtweek.accountOffer   # number of no's and the last one, for the offer to protect the account
nxtweek.offerAnswered  # the day either was answered
```

| Data | Path |
|---|---|
| Meal catalog (shared by all users) | `MealCatalog/{id}` |
| Weekly plan | `users/{key}/weeklyPlan/{yyyy-MM-dd}` |
| Favorites | `users/{key}/favoriteMealIds` |
| Shopping list (stores with items; a store's `logoDomain` and `emoji` come from the AI) | `users/{key}/shopping` |
| Which store an item goes to, by ingredient key or name | `users/{key}/shoppingRoutes/{key}` |
| Plan items removed before 3.17 (no longer read or written) | `users/{key}/shoppingDismissed/{ingredientKey}` |
| What the household bought (name, count, first and last time, amount, hidden), for "Buy again" | `users/{key}/shoppingHistory/{ShoppingHistory.Key}` |
| Items bought in the last two days, kept whole with who bought them, for "Bought today" | `users/{key}/shoppingBought/{itemId}` |
| Friends and people I asked, as maps (`true`, or the invite code that made us friends) | `users/{key}/friends/{friend}`, `users/{key}/requested/{friend}` (`friendIds` and `outgoingFriendRequestIds` are read and moved once) |
| Whose account it is: Firebase uid to key, and key to uid | `authUsers/{uid}`, `owners/{key}` |
| Accounts the owner unlocked by hand in the console | `claimable/{key}` |
| Who may change every shared meal and photo, set by hand in the console | `admins/{uid}` |
| Code of my invite link, when it was made and when it runs out (`expires`, for the rules) | `users/{key}/invite` |
| Hearts friends gave to my meals: who and when | `users/{key}/hearts/{yyyy-MM-dd}/{mealId}/{from}` |
| My copy of every message with a friend (text, time, `mine`, the meal it is about) | `users/{key}/chats/{friend}/{Chats.NewId}` |
| The friend's last message of each chat (`last`), the last one of theirs I saw (`readId`) and my last one (`sentId`, only for my other phone) | `users/{key}/chatInbox/{friend}` |
| Day slots (Meal 1, afternoon snack, dinner, evening snack) and glasses of water (`water`, personal, never mirrored) | `users/{key}/days/{yyyy-MM-dd}` (old `weeklyPlan` entries read as Meal 1) |
| Meal times, which meals are on, track carbs and fat, Ramadan mode (not health data, guests too) | `users/{key}/mealPrefs` |
| Body data, goal and target overrides (health data, signed-in only) | `users/{key}/nutritionProfile` |
| Weight and waist (signed-in only, never localStorage) | `users/{key}/body/{yyyy-MM-dd}` |
| Weekly progress photo, JPEG data URL (signed-in only, never localStorage, never shared) | `users/{key}/progressPhotos/{monday}` |
| Picture beside the name: an avatar id or `photo:{when}` / the photo itself, 256 px JPEG data URL (never localStorage) | `users/{key}/avatar`, `users/{key}/avatarPhoto` |
| Share daily calories and protein with friends (off by default) | `users/{key}/shareNutrition` |
| AI meal photos, shared by all users (480 px JPEG data URL) | `MealPhotos/{mealId}` |
| Recipe steps (text and optional minutes), shared with the meal | `MealCatalog/{id}/steps` |
| Photos drawn per account per week (Monday, UTC), written by the photo worker | `PhotoQuota/{key}/{yyyy-MM-dd}` |
| Sync with one friend: partner and whose list is shared (both sides) | `users/{key}/sync` |
| Waiting sync request (with the person asked) / the one I sent | `users/{key}/syncRequest`, `users/{key}/syncOutgoing` |
| Protein-challenge count, only while sharing nutrition | `users/{key}/shareStats` |
| Week shared from the Sunday review: Monday, days logged, most eaten meal (never calories or weight) | `users/{key}/sharedReview` |

Makdous is about meals only: there are no training or rest days, and one daily target. The afternoon snack is
stored under its first name, `PostWorkout`. Fields from before 3.1 (`days/*/type`, and `mealTimes`, `offSlots`,
`trainingDays`, `overrides/rest` in `nutritionProfile`) are still read but never written; `INutritionStore.GetMealPrefsAsync`
builds `mealPrefs` from them once. A slot entry is planned, eaten or skipped; skipped counts nowhere.

Four bottom tabs: Home, Week, Meals, Shopping. Your picture at the start of Home's header (`#home-menu`) opens the menu: Profile,
then Friends (with the number of requests), Messages (with the number of new chats; only once the database is protected),
Progress, Month view and Settings (with a dot on the picture, and a count on the Home tab, for a friend request or
a chat with a new message). Beside it are the weekday and the date; `ViewState.Me` keeps the name and picture for the session. The picture and the
calorie circle at the other end are raised buttons (`--mk-raised`, flat while pressed or while the menu is open). Which tab a deeper screen belongs to is written twice, in
`BottomNav` (`NxtNavTab.Children`) and `nxtweek.nav` (`tabRoots`, `children`): keep them the same.
A new user starts at `/setup` (goal, about you, meal times, targets; `/welcome` is the same page). Meal times
save for everyone; goal and body data are saved only for a signed-in user. A guest who entered some is asked for an account
at the end, one who changed nothing is not, and without one the default targets apply. Settings is grouped as You, App, Help (feedback to the developer) and Account; the picture, body data
and targets are on Profile (`/settings/profile`), not in Settings.

Home (`/`) and Week (`/week`) are one component, `PlanPage`, so they share data and sheets and switching is instant; it draws
one or the other from the address (`Nav.LocationChanged`, since the plain `RouteView` keeps the instance). A `Cell` (date
and slot) says which meal an open sheet is about. Both load one range, 8 weeks back to next week, with one `GetDaysAsync`
(older weeks are in Month view), and `ViewState.PlanUrl` says where a meal just planned is shown.

Home shows three days, each a white card on a grey page. Today's card starts with what is left of the day ("1,500 kcal left",
"1 of 3 eaten") and then has a meal per slot, by time: the next one to eat (`DayStatus.NextMeal`) is large (photo, time until
it, calories, protein, minutes, a full-width "Mark as eaten"), the others are small rows with a check that always shows and a
word under it ("Eaten?", then green "Eaten"). The whole card opens the meal (`.mk-cover`); only the button (`.mk-eat`) does
something else. A meal just ticked stays large and green for a second (`held`) before the next one grows. That button is the
only answer (there is no "Did you eat this?"; the slot sheet has the same one, not for future days; old `Skipped` entries
still show struck through and ticking makes them eaten). Tomorrow and the day after are a card of photos each
(`EntryPicture`: photo or drawing, a bolt for a quick add, a dashed box with a plus for an empty place). The small circle
(`CalorieCircle`, arcs from `DayStatus.RingArcs`: eaten solid, planned faint), the line of what is left and a day's heading
all open `DayPanel` in an `NxtPopover` under what was tapped, with calories, protein (carbs and fat when `mealPrefs.trackMacros`
is on) and water with a glass less or more (`DayStatus.WaterGoal` 8, up to `WaterMax`; not for future days). What is left
comes from body data: without it (offline) the circle is empty, the line says what was eaten, and the panel only has water.
New hearts from friends, the Sunday review and the Ramadan iftar countdown are one text line each under the date, only when they apply.
New messages are white rows between the header and the meals (`.mk-home-msgs`: picture, "New message from sara", the text on one line), one per
friend, each opening its chat; after three, one row leads to Messages. A row that arrives unfolds (`justCame`), so the meals do not jump.

Week is a card per day with a photo per meal (`DayStatus.WeekColumns`: a column per main meal, and one column the snacks
share, split when both are on), the weekday in full and the date inside the day's circle; eaten meals of past days carry a small check. Today is
a larger card with a red outline, what is left of the day and a tick per meal. Arrows or a sideways swipe
(`nxtweek.swipeWeeks`) change the week; "This week" appears two or more weeks away. Above the days of a week that is not over:
"17 of 21 meals planned" and "Fill the gaps", which after a confirmation puts a random meal that suits it into every empty
place from now on (`SurprisePicks.Gaps` and `Fill`, `IWeekFillService`, saved once per day by `PlaceMealsAsync`), with Undo
(`TakeBackAsync`). An empty week also offers "Copy last week".

An empty place opens `AddMealSheet` (search, suggestions with a reason, Rediscover, "Plan my day" when the day still has open
protein and more than one empty slot, Browse all meals, Quick add). The slot sheet is the meal's photo, name, three numbers
(calories, protein, minutes), one main button (Mark as eaten, which closes the sheet; Recipe for a coming day), Recipe and
Change meal; servings, meal prep, nutrition, move, copy, edit and remove are under More options, which unfolds in place
(`nxtweek.sheetReveal`). It has no leftover switch any more (the `Leftover` field is still read). Every bottom sheet closes
with a swipe down (`nxtweek.js`).
A meal is moved or copied to another slot or day through `IDayPlanService.MoveEntryAsync` / `CopyEntryAsync`
(rules in `PlanMoves`: a move onto a taken slot swaps, a copy replaces). A meal in the week grid can also be held until it
lifts and dragged onto any other cell (`nxtweek.dragMeal`, `data-cell="yyyy-MM-dd/Slot"`, `data-drag`), which moves it the same
way, with Undo. The assistant (`/ai-plan`) only has the
two on-device asks; there is no free-text Gemini chat.

Meals: search, the meal types as text tabs (All, Meat, Chicken, Fish & seafood, Vegetarian) and a plain list with one action per
row: a tap opens the meal, or picks it when a place in the plan is waiting for one (then ⓘ opens its page). The list is in
one order (`MealFiltering.Recommended`: favourites with a small heart, then most eaten, then name); there is no sort or
nutrition filter, and nutrition is on the meal's own page. Meals in other languages show from one link after the list.
The details call also fills a missing cooking time. A meal's page has an Edit button (name and type); in its sheet a meal the
user added (`CreatedBy`) can be deleted and a shared built-in meal hidden, both after a confirmation and with Undo. Both
only set `IsArchived`, so days that already use the meal keep showing it. Once the database is protected, what a meal already
has (name, type, nutrition, steps, photo, hidden) is changed only by whoever added it and by an admin (`admins/{uid}`):
`IMealCatalogService.MayChangeAsync` decides which buttons show, `database.rules.json` enforces it. Everybody may still
fill in what a meal lacks, so `UpdateMealAsync` sends only the fields that changed, never the whole meal. "Edit meal" in the slot sheet opens the meal's
page with its editor (`meal/{id}?edit=1`). After a rename the sheet offers to recalculate: `MealDetailsMapper.ForgetForNewName`
clears the ingredient lists, cooking time and an estimated nutrition on a fresh copy (typed nutrition stays), then
`IMealDetailsService.FillMissingAsync` fills them for the new name; a failure changes nothing.

Progress is one page: weight and waist with the weekly check, the weekly summary with the days logged this week, "Your top meals" (`MealFiltering.TopMeals`, the last 12 weeks), badges (`Badges`, pure: first full
week, protein 7 days in a row, 10 different meals, first batch cook, shared a week; computed from eaten meals only, so a
missed day never takes one away) and the private weekly photo.

Come-back features, all without notifications, with their rules in `ComeBack` and `PlanMoves.CopyWeek` (pure, tested):
the stamp line on Progress counts logged days (`DayStatus.Stamps`: every slot of the day ticked, or the day is over and at least one is, `DayLogged`; a missed day never resets anything); the Sunday review
(`/review?week=`) is announced on Home from Sunday 18:00 through Monday until opened (`mealPrefs.reviewSeen`), and its
"Plan next week" copies meals and servings into the empty slots of the following week from today on; "Copy this week" shows
on an empty next week; `CelebrationOverlay` marks day complete and protein reached (no animation under reduced motion).
Ramadan mode (`mealPrefs.ramadan`) renames Meal 1, Dinner and the evening snack to suhoor, iftar and late snack with
their own `ramadanTimes`: show slot names with `Loc[prefs.NameKey(slot)]` and times with `prefs.TimeOf(slot)`, never
`"nut_slot_" + slot` directly.

Shopping (`/shopping`) is shopping by servings: the meals still to cook from today to Sunday (not eaten, skipped or
leftover) folded into one line ("Meals this week: n", opening a sheet of them), one list in shop order, and the add box
on top (`mk-addtop`), so nothing is stacked above the tab bar. "Start shopping" turns on shopping mode for the trip (`nxtweek.shopTrip`, kept for 8 hours across a reload): big rows,
the screen kept on (`nxtweek.keepAwake`), a sticky "4 of 10 bought" bar, and Done, which offers to move what is left to
Later. An empty list shows one action, "Add this week's ingredients". Share, Add store, Clear bought and Clear list are in
the header's ⋯ menu. Nothing goes on the list by itself: a meal's sheet (servings, meal prep) has "Add ingredients to the
list" and the meals line has "Add ingredients" for the week; both open a picker of the ingredients with check boxes, none
ticked ("Already on the list" marked, Select all), and only the ticked ones are added: one meal's amounts on top of what is
there, the week's raising what is already there to what the plan needs (`ShoppingAggregator.AddFromPlan`, pure and tested). Ticking an item buys it: it leaves the list
with Undo, and the purchase is recorded in `shoppingHistory` in the same write (`BuyItemsAsync`). "Buy again" opens under the add box while its text box
has focus: two scrolling rows of one-tap chips from that history (`ShoppingHistory.Suggest`, pure and tested: what is due by its usual interval first,
then the most bought; never what is on the list or hidden; the `nut_staples` list fills a short history; typing filters
them; nothing shows there otherwise); a chip adds the item to its remembered store with the amount bought last time, and Edit hides one. "Buy later" in an item's sheet
sets its `later` flag (`SetLaterAsync`): it waits in a collapsed "Later" section at the end of the list, not counted, shared or
swiped, with "Move to list" per item and "Move all back"; it stays a list item. With more than one store the list is grouped by store, each store's head folds its rows away (remembered on the device in
`nxtweek.shopCollapsed`; Collapse / Expand all in the ⋯ menu; a store opens when an item is added to it), and the add box shows which store typed items go to (tap to change); moving an item
to a store remembers it for next time (`users/{owner}/shoppingRoutes/{StoreRoute.Key}`), and plan items without a
remembered store go to the first store made (`ShoppingStores`, pure and tested). Moving an item and deleting a store
(its items go to the default store) are single multi-path writes, so no reader ever sees an item in two stores. Items are
read and written through `IShoppingListService`, stores through `IShoppingStoreService`, and whose list it is through
`IShoppingListOwner`. Each store shows a picture (`StoreThumb`): Gemini with the user's key (else the worker's `/store`) names the chain's web
domain and an emoji (`IStoreLogoService`, cleaned by `StoreLogo.Clean`), the logo is the site's icon from Google's
favicon service, else the emoji, else the first letter; asked once per store (`logoChecked`), again after a rename.
"Bought today" is a folded line at the very end (`BoughtToday`, pure and tested): what was bought today by the phone's
clock, each with "Move to list", which puts the item back in its store (the default store when that is gone) and takes the
purchase out of the history (`ShoppingHistory.TakeBack`); the next purchase forgets entries older than two days. While a
list is shared, each item shows the small picture of who added it (`ShoppingItem.AddedBy`; older items show none), and
Bought today who bought it.
Any item can be deleted, and "Clear list" empties every store in one write, both with Undo. Rows swipe (`nxtweek.swipeRows`): towards the reading end buys an item,
towards the start removes it.
The page runs one change at a time and applies a live update that arrives meanwhile right after it. Items ticked before 3.15 still show struck through and can be unticked; "Clear bought"
removes them. Old accounts with several stores see all their items together.

The picture beside a name is `<UserAvatar>`: the person's photo, one of the 20 drawn avatars (`Avatars.All`,
`wwwroot/img/avatars/{id}.svg`, each with an `avatar_{id}` string; add one by adding all three) or the first letter. It is
chosen in `AvatarSheet`, opened from the top of Profile and from Friends (a guest without a name shows a figure): camera, a photo from the phone, or an avatar,
saved at once with Undo. A photo is moved and zoomed under a circle first (`nxtweek.photoCrop`), which also drops its place and
time. Another person's photo is shown only when it is an embedded JPEG (`Avatars.IsSafePhoto`), never a web address. Friends,
friend requests and sync show it; "People on Makdous" keeps letters, so nobody's picture is read before they are connected.

Friends: each friend's week shows their meals and, only when they share, calories and protein. A meal's photo or name opens
it, a heart is sent or taken back with one tap (`IHeartService`, rules in `Hearts`, pure and tested), and "I want this too"
puts it in your own plan: the same day as theirs when that is free, else the first free place it suits until the end of
next week, with Undo. The cook sees hearts, only from their friends: a line on Home until opened (last look
in `nxtweek.heartsSeen` on the device), a small heart on the meal's photo, and who sent it in the slot sheet.
The comment button on a meal opens the chat with that friend (`/chat/{friend}?meal=&day=`, `ChatPage`) with the meal quoted;
the button on their card opens it without one. `/chat` (`ChatsPage`, "Messages" in the menu) lists the chats: one row per
friend with the last message, whoever wrote it, newest first (`Chats.Lines`; `GetLinesAsync` reads a message of mine only
where the chat ends with it), a dot on new ones, live, and under them the friends without a chat yet. Going back from a
chat leads there. Messages are written to both people's accounts in one patch
(`IChatService.SendAsync`; rules in `Chats`, pure and tested) and say only `mine`, never a name, so `RenameUserAsync` just
moves the friends' side to the new key. The chat shows only once the database is protected
(`AccountSession.IsDatabaseProtectedAsync`). Only friends can be written to or are announced: a row on Home that opens
the chat, the count on the Home tab and a dot on their card, until the chat was on a
visible screen. The page is live (`LiveWatch` on the chat's `last`), shows the last 50 with "Show earlier messages", and is
exactly as tall as what the keyboard and the offline banner leave free (`nxtweek.chat`: `--chat-top`, `--chat-h`; the list
is `column-reverse`, so it stays at its end). A chat has no tab bar, the list of chats has one. Messages are not encrypted,
so an empty chat says not to send secrets.
"Invite a friend by link" shares `/invite/{username}?c={code}&l={language}` (`InviteLink`, pure and tested; `IInviteService`;
`InvitePage`). With the code of the inviter's account, valid for 30 days, accepting makes both friends at once
(`IUserService.BecomeFriendsAsync`; the rules check the code); without it, it sends a normal friend request. Somebody new picks a username on that page
and goes on to the setup; the link's language counts only on a phone that never chose one. An iPhone opens links in Safari,
which does not share data with the home-screen app, so the page also offers to copy the link, and the add box on Friends
takes a pasted one. `/invite` has no tab bar, and the steps after signing in wait until it is done. The protein challenge shows when you and a friend both share; each side publishes just its protein-day count
(`FriendShare.ProteinDays`). Sync (`ISyncService`) links one friend at a time: the one asked accepts after a confirmation, and
their meals from today on become the requester's (`SyncMerge.Adopt`). From then on `DayPlanService` mirrors every change to a
catalog meal on a day from today on into the partner's day (`SyncMerge.Mirror`). Servings, eaten, skipped, meal prep,
leftovers and quick adds stay personal, and an answered entry is never changed. Both use the requester's shopping list
(`IShoppingListService.GetListOwnerAsync`), and "Add all ingredients" counts both people's servings. Stopping gives the other side a copy
of the list. Live updates use `LiveWatch` (Firebase REST streaming on one narrow path, plus a reload when the tab is shown
again): Home and Week watch this week's days, Shopping watches the shared list and both plans.

The built-in meals (`CatalogSeeder`, `NutritionSeedMeals` in three languages, `ArabicSeedMeals`: 40 Arab home dishes, `m50`–`m89`,
whose nutrition is worked out from their amounts per serving) are seeded by `ICatalogSeeder`, once per version of the seed data on each device (a fingerprint in
`nxtweek.catalogSeed`) and in the background on Home; "Fill the gaps" picks with `SurprisePicks` (pure, tested). The
meal library is kept in memory while the app is open (`CatalogMemory` in `FirebaseMealCatalogService`, tested): one
download per session, writes through the service update it, after five minutes it is still served and read again in the
background, and `RefreshAllMealsAsync` (pull to refresh) reads it now. Callers always get their own copies.

Write day slots only through `IDayPlanService` (or `IMealAssignService`, which picks a slot):
it saves the whole day, so a legacy `weeklyPlan` day becomes the new shape on its first edit.
Direct `weeklyPlan` writes are invisible once a day exists under `days`; nothing writes `weeklyPlan` any more.

Another user's data is read narrowly: `GetProfileAsync` does a `?shallow=true` read (Firebase answers every
child with `true`, so it only tells which fields exist) and then reads each profile field on its own, so `days`, `body`, `nutritionProfile` and `shopping` never travel with a profile, and people are
discovered from the `usernames` node, never by reading `users`. Friends see your meals; calories and
protein only when `users/{key}/shareNutrition` is on; weight never. Of somebody else only `GetFriendAsync` (picture and
sharing) and `ExistsAsync` are read. `CreateProfileAsync` never writes an empty username or display name. `RenameUserAsync` is one patch on the root:
the account, the username, `owners`, the friends' side, chats, requests and the sync partner.

## Accounts

Since 4.5 every phone has a Firebase account without knowing it (anonymous sign-in over REST, `FirebaseAuth`; no SDK).
`AccountSession` creates it on the first start, claims the account on the phone (`authUsers/{uid}` and `owners/{key}` in one
patch; the first phone wins; one tab at a time, `nxtweek.turn`) and hands out the token, which `AuthHandler` (under `OfflineHandler`) adds as `auth=` to
requests for the database, and only those. The photo worker gets it as `token` and uses it for its own reads.
"Protect your account" (`SignInPage`; `AccountCard` in Settings, and the offer on Home, see below) links an e-mail and password to that same account; the
address stays with Firebase and is never written into the database. Nobody has to confirm it: the page shows it once and asks
whether it is right, before it is used. Mails are sent only for a new password and for a change of address. `/signin` also signs in and sends the mail for a new
password; `?mode=signin`, `?return=`, and `?away=1` when the database turned the phone away. States: `Ready`, `Taken`
(another phone has it), `Locked` (nobody claimed it before the rules were published), `Expired` (new password elsewhere).
Only a refused read of the phone's own account sets `MustSignIn`, and then every page leads to `/signin`. Sign-in and
sign-out call `nxtweek.forgetAccount` (the Gemini key goes too; both pages say so) and start the app again. Signing in to another account sends what still waits, then
asks first when this phone's account has no e-mail (nothing opens it again) or changes would be lost. A new username is
noted in the session while it is saved (`Renaming`): when the answer gets lost, `authUsers/{uid}` says whether the account
moved, and if so (`MovedFrom`) the app starts again under the new key and the outbox follows (`OfflineMerge.Renamed`). Without an API key, or with sign-in switched off in the
console, the app works on without a token.

`database.rules.json` is published **by hand** in the console, never by a workflow; the steps, how to undo them and how to
unlock somebody are in `docs/accounts.md`. Whoever changes what a page reads or writes checks it there and in
`rules-test/rules.test.js`: an owner reads and writes their node; friends read `days`, `weeklyPlan`, `hearts`,
`shareNutrition`, `shareStats`, `sharedReview`, `sync` and the photo; the sync partner also writes `days` and the shared
list; everybody else only sees usernames and the drawn avatar. Shared meals are changed by whoever added them. Hearts, requests and messages can only be written under
one's own name. Writes that touch two accounts go in one patch, and lists that others write are maps, one key per person.

> Running the app locally talks to the **production** database. Seeding in
> particular writes new catalog rows to it. Keep that in mind before `dotnet run`.

## The Home Screen and the account: two offers

A new visitor sees neither. `OfferCard`, the last card on Home, shows at most one of them, and which one is decided by pure,
tested code that gets today's date (`HomeOffers.Pick`, `InstallOffer`, `AccountOffer`; `OfferTests`); `Offers` keeps the
answers on the device.

- **Home Screen**: on a phone that can add the app and doesn't have it, once something is planned, after signing in, or on
  another day than the first visit. After "Not now" once more after 7 days, then never.
- **Account** (the same "Protect your account" as in Settings): without an e-mail, with three meals planned or added, or one
  and another day. After "Not now" once more after 14 days, then never.
- After an answer the other one waits for the next day. When both are due, an iPhone gets the account first, because the app
  on its Home Screen has its own storage and starts empty; everything else gets the Home Screen first. A card that is
  showing is not swapped for the other. Who used the app before 4.9 is no new visitor, and closing the old guide or
  opening the old line on Home was a first no (`HomeOffers.Begin`).

Nothing about installing or accounts opens by itself, with one exception: right after signing in or protecting the account,
`NextStepsSheet` lists what is left to do on this device, or stays away when there is nothing. It waits while `/setup` or
an invitation is being finished. `WelcomeCard` is on top of the setup and Home in the app on an iPhone's Home Screen while
it is signed out and empty, until "Not now".

There is one guide, `InstallGuide` (opened from the offer, the steps and Settings; `/settings/install` opens it too),
drawn by the library's `NxtInstallGuide`. The library's `nxt-install.js` (`nxtInstall`, in `<head>`, since the browser may hand over its install question before the app starts) says which
browser this is (`HomeScreen.Place`): Safari 27 (lines icon), 26 (three dots), older (Share), iPad, Chrome or another browser
on iOS, a page opened inside another app, or a browser that can ask itself. That question may only be asked straight from a tap
(`HomeScreen.AskAsync`), and once. Only Safari 27 has a recording (`install/iphone.mp4`, `iphone.jpg`): when it
changes, change the seconds in `InstallGuide` (`FilmTimes`) too. `HomeScreenHost` in the layout shows the guide and the steps;
both follow `HomeScreen.Changed`, since what the browser can do may change while they are open.

## Meal details

When a meal is added (Meals "New meal"), `IMealDetailsService` asks for ingredient lines (amount per serving, unit,
aisle, English camelCase `id` so shopping merges) and nutrition per serving: Gemini with the user's own key, otherwise,
or when Gemini fails, the photo worker's free `/details` (`IWorkerAi`; the choice is `AiFallback.RunAsync`, pure and
tested). The key is optional (Settings says so under it). `MealDetailsMapper` (pure, tested) rejects implausible replies
from either and only fills what the meal lacks, always as an estimate. A failure never loses the meal. "Estimate from
ingredients" uses the same call (`AiNutritionEstimator`) and falls back to the small `IngredientEstimate` table.

All Gemini calls go through Nxt.UI's `GeminiClient`: it tries the model chosen in Settings (saved as soon as it is
picked), then up to three chat models the key can reach, and reports a switch in `LastFallback`. Failures are
`GeminiApiException` with Google's own reason; show them with `NxtText.AiError(ex)`, never `ex.Message`.

## Undo and feedback

Changes that are easy to regret offer Undo for six seconds in the bar above the tabs (`UndoService` + `UndoBar` in the
layout, a Makdous component because Nxt.UI's toast has no action): removing a meal, moving or copying it, deleting or hiding a meal from the library, removing or buying a shopping item and Clear list. The offer replaces the usual toast. Marking a meal eaten, ticking an
item and swiping one away give a short vibration (`nxtweek.buzz`) where the phone supports it.

Gestures are taught once each by a `GestureTip` (`GestureTips`, seen list in `nxtweek.tipsSeen` on the device): swipe
to buy and fold a store on Shopping (not during a trip), and drag a meal on Week.
A tip goes for good on "Got it" or when the gesture is used; pages show at most one at a time (`FirstToShow`).

Feedback to the developer (Settings, Help) is the library's `NxtFeedback`; its words are the library's `FeedbackTexts`. It sends to the
feedback Worker in the Nxt.UI repository, which e-mails it and only takes messages from the live site, so a preview or a local run
cannot send. The bar after an error is the library's `nxt-error.js` and links to `settings?feedback=problem`.

## Recipe steps and cooking mode

A meal's page shows its steps (`MealCatalogItem.Steps`) with "Start cooking" (`/meal/{id}/cook`: one big step at a time,
the screen kept on with `nxtweek.keepAwake`, and a timer for steps with minutes that beeps and vibrates). Steps are
typed one per line (`RecipeSteps.Parse`, pure and tested: numbering dropped, "10 min" / "١٠ دقائق" / "10 Minuten"
becomes the timer) or fetched for free from the photo worker's `/steps` (`IRecipeService`). The worker's `/details` and
`/store` are text-only and save nothing; all three share Cloudflare's daily allowance, not the weekly photo limit.

## Sharing the shopping list

The share button on Shopping sends the open items as plain text (`ShoppingText.Build`: grouped by store, amounts
included) through the phone's share sheet (`nxtweek.shareText`), or copies it where there is none.

## Offline

Every database request goes through `OfflineHandler` (registered in `Program.cs` as the `HttpClient`'s handler). Reads
are remembered in `localStorage` (`nxtweek.offline.get:{path}{query}`) and answered from there when the network fails,
also from a remembered parent or wider key range; writes that fail for lack of network wait in
`nxtweek.offline.outbox` and are sent in order before the next write, when the browser is back online, every 20 s and
on the next start. A write the rules refuse is dropped, but while the phone's account is locked, taken or expired
`AuthHandler` answers 503, so it stays until somebody signs in or the account is unlocked. A write across accounts (a patch on the root) is never queued,
except a chat message (`OfflineMerge.MayQueueAcross`). Pending writes are laid over cached reads (`OfflineMerge`, pure and tested), so the app shows its own
offline edits. `OfflineBanner` says when the app is offline and how much is waiting. Health data and photos
(`body`, `nutritionProfile`, `progressPhotos`, `mealPhotos`, `avatarPhoto`, `MealPhotos`, `PhotoQuota`) are never kept or queued
(`OfflineMerge.MayKeep`), nor is a read of a whole account (`IsWholeAccount`, a changed username); Home and Week leave the calorie circles empty when the body data cannot be read. The cache is a
convenience, never the source of truth.

## Meal pictures

Show a meal's picture with `<MealPhoto Meal="meal" />`, never a bare `<img>`. The order is the user's own private
photo (`IMealImageService`, `users/{key}/mealPhotos`), then the shared AI photo, then the illustration.

AI photos (`IMealPhotoService`) are shared by everyone at `MealPhotos/{mealId}`: one 480 px square JPEG data URL,
kept out of `MealCatalog` so the catalog download stays small. A shallow read says which meals have one; each photo is
fetched only when shown. They are drawn for free, without any user key, by the photo worker in `photo-worker/`
(Cloudflare Workers AI, Flux; deployed by `.github/workflows/photo-worker.yml`, tests with
`node --test photo-worker/test/*.test.js`): in the background when a meal is added, from "Make a photo" on the meal's
page, and for every meal without one from Settings → Advanced → Meal photos (`MealPhotosBulk`). An Arabic or German seeded dish shows
its English twin's photo (`MealTwins.EnglishTwinId`: `n12`/`de_n12` → `en_n12`), and the worker draws from the English
meal; the Arabic classics have curated English descriptions in `photo-worker/src/dishes.js` (add one when you seed an
Arabic meal). "New photo" sends `replace`. The worker only draws
catalog meals without a photo (unless replacing), for an existing account (`users/{key}`), from the app's own sites, with 10 photos per
account per week (`WEEKLY_LIMIT`, mirrored in `MealPhotoService.WeeklyLimit`; counted at `PhotoQuota`; the owner's code,
the worker's `OWNER_CODE` secret entered under Meal photos and kept in `nxtweek.photoOwnerCode`, lifts it), 30 a minute per
visitor and Cloudflare's daily allowance; its errors become
`MealPhotoException` and are shown with `MealPhotoException.MessageKey`. The illustration stays when no photo can be made.

`IMealImageService` resolves a flat SVG illustration from
`wwwroot/img/meals/` for every meal — user-supplied `PhotoUrl` first, then an
archetype `Tag`, then a name keyword (matched in all three languages), then the
`MealType`. Seeded meals carry a `Tags` entry so they resolve by tag.

## Look and feel

The app should feel native: screens fade in (opacity only, so pinned bars stay put), taps give (`:active` scale), UI
chrome cannot be selected or long-pressed for a callout, text fields are 16px (no iOS zoom), the tab bar is glass and
buzzes lightly on a tab change, and while typing `nxtweek.js` sets `.kb-open` and `--kb` on `<html>` so the tab bar steps
aside and Undo, toasts and sheets sit on the keyboard. The manifest has Today, Shopping and Meals shortcuts.

Since 4.0 it is minimal: Meals and Shopping are plain surfaces (`mk-flat`, `--nxt-card`) with thin lines instead of cards, one
action per row and no hint lines; deeper screens keep their cards. Home and Week (`mk-cards`, since 4.1) are white cards of
meal photos on a grey page (`--mk-board`); a ticked meal is `--mk-eaten`. The tab bar (`NxtBottomNav`) floats a little above the bottom edge as a rounded glass
rectangle: blurred, light on its edges, solid when the phone asks for reduced transparency, with a highlight that slides to
the open tab and a fade under it. Its height and gap are `--mk-bar-h` and `--mk-bar-gap`; place things above it with
`--mk-nav-h` plus the safe area. The update bar (`NxtVersionBanner`) sits there too and waits while something else needs the
place (Undo, toasts, "Add to plan", the keyboard, a chat, cooking): add whatever is pinned there to its rule in `mk.css`. A small panel under the button it belongs to is an `NxtPopover` (`nxtOverlay`).

What every app of the family has comes from `lib/Nxt.UI`: tab bar, profile button, menu, sheets, choices (`NxtSegmented`), switches
(`NxtToggle`), round buttons (`NxtIconButton`), number tiles, toast and Undo. Their colours and sizes here are the `--nxt-*` variables at
the top of `mk.css`; do not build a second one in this repository.

It should also behave like one (3.22, `nxtweek.js`):
- **Instant start.** Home saves a copy of its screen (`nxtweek.shell`; the calorie arcs and what is left of the day
  (`.mk-health`) left out, since they come from body data, new messages and hearts too, since they may be read by then, no copy while a panel is open, and photos dropped), and `index.html` paints it
  into `#mk-shell` on the next start (same day and user only) until the live Home has loaded. The page reads its data in
  parallel, and App makes sure a profile exists in the background.
- **Transitions.** Started in the browser, before Blazor sees a navigation (`nxtweek.nav`): internal link clicks are
  taken in the capture phase and handed to `Blazor.navigateTo` once the old screen is captured, a back (popstate) is held
  and replayed to Blazor the same way, and code navigations that should slide call `nxtweek.nav.go` (opening a meal,
  choosing a meal for a slot). Deeper screens slide in (View Transitions, `vt-forward` / `vt-back`, mirrored in RTL, the
  tab bar named `mk-tabbar` so it stays still); tabs switch instantly; no slide without the API or with reduced motion.
  `MainLayout` only calls `ready()` and `arrived()`. **Never register a .NET `LocationChanging` handler**: with one,
  Blazor undoes every back navigation and redoes it after the handler, so the app jumps back and forth.
- **Tabs keep their place.** Going back, or returning to a tab, restores the scroll position; a new screen starts at the
  top. `ViewState` keeps the week Week showed (that same day only) and Meals' search and type for the session. Tapping the tab you
  are on scrolls to the top, or goes back to the tab's home from a screen under it.
- **Edge swipe back** (`nxtweek.edgeBack`, the iPhone home-screen app only, or `nxtweek.edgeBack=on`): from the
  reading-start edge on any screen but a tab's home, or to close an open sheet.
- **Pull to refresh** (`nxtweek.pullRefresh`) on Home, Week, Shopping and Friends, without a skeleton.
- **Large titles.** Once a page's `.mk-header .mk-title` has scrolled away, a slim frosted bar (`nxtweek.topbar`,
  `.mk-topbar`) shows the title, with a back arrow on screens that have a `BackButton` (`.mk-back`).
- **Sheets.** A tall sheet opens at about 60% height with its content scrolling inside (so every button stays
  reachable); dragging its top up opens it fully; dragging down follows the finger, and a flick or the nearest stop
  decides full, half or closed (the slot sheet never rests at half: its main button must show). While one is open the page behind scales back (`html.mk-sheet-open`).
- **System font and status bar.** English and German use the system font (San Francisco, Roboto); Arabic keeps Cairo.
  The status bar takes the header's card colour, or the grey page on Home and Week (`theme-color`, `nxtweek.statusBar`).
- **No web tells.** No focus ring after a tap (keyboard focus still shows), no sticky hover on touch, a failed read is
  tried once more before any "Couldn't load" (`FirebaseRest.GetAsync`), switches are real checkboxes with Safari's
  `switch` (the native iOS switch on iPhone), and meal times use the phone's own time picker.
- **Haptics.** `nxtweek.buzz` goes through `nxtweek.haptic`: Android vibrates, iPhone flips a hidden `<input switch>`
  (iOS 18 plays a tap). iOS allows that only inside the tap, so the main taps (buy, the eaten tick, a glass of water, tabs, chips)
  get it from a click listener, and swipes from `swipeRows`' touchend.

The 2.0 redesign (see `docs/REDESIGN.md`) lives in `MealPlanner.Web/wwwroot/css/mk.css` (`mk-*` classes, loaded after `app.css`); new UI should use those
classes. `app.css` only keeps the colour tokens and what is shared by every page.

Originally styled to match the sibling `../Syrian-Radio` *player* (its light theme, not its
dark Ninar page): light grey page (`#f7f7f9`), white cards with ~28px radius,
near-black text (`#1c1c1e`), pink-red accent (`#ff2d55`), black round/pill primary
buttons, grey pill chips. Colours live in the `:root` tokens at the top of
`app.css`; new UI should use the tokens rather than hard-coded colours.

## Conventions

- Reuse the shared `Nxt*` components from the `Nxt.UI` submodule (`lib/Nxt.UI`,
  shared with NxtTask and Syrian Radio): `NxtButton`, `NxtCard`, `NxtBottomSheet`,
  `NxtEmptyState`, `NxtPageHeader`, `NxtTextInput`, `NxtChip`, `NxtSegmented`,
  `NxtIconButton`, plus `ToastService`, `AiChat` and `NxtSettingsPage`, rather than
  hand-rolling markup. Colours are `--nxt-*` tokens (light and dark) in
  `_content/Nxt.UI/nxt.css`; the `--color-*` names in `app.css` alias them.
  Change shared UI in the Nxt.UI repo, then bump the submodule in all three apps.
- Pages that read `Loc` subscribe to `Loc.OnLanguageChanged` and unsubscribe in
  `Dispose`.
- Bump `wwwroot/version.json` for a release; the service worker keys its cache
  off the generated asset manifest.
