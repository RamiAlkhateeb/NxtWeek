// What the database lets whom do (database.rules.json), asked over REST like the app does, in the local emulator:
//   npx firebase-tools@15 emulators:exec --project demo-makdous --only database "node --test rules-test/*.test.js"
// Nothing here talks to the real database.
import { test, beforeEach } from "node:test";
import assert from "node:assert/strict";

const host = `http://${process.env.FIREBASE_DATABASE_EMULATOR_HOST || "127.0.0.1:9000"}`;
const ns = "ns=demo-makdous-default-rtdb";
const b64 = o => Buffer.from(JSON.stringify(o)).toString("base64url");
const token = uid => {
  const now = Math.floor(Date.now() / 1000);
  return `${b64({ alg: "none", typ: "JWT" })}.${b64({ iss: "https://securetoken.google.com/demo-makdous", aud: "demo-makdous", sub: uid, user_id: uid, iat: now, exp: now + 3600, auth_time: now, firebase: { sign_in_provider: "anonymous", identities: {} } })}.`;
};
async function ask(uid, method, path, body, query = "") {
  const r = await fetch(`${host}/${path}.json?${ns}${uid ? `&auth=${token(uid)}` : ""}${query}`, { method, body: body === undefined ? undefined : JSON.stringify(body) });
  const text = await r.text();
  if (r.status !== 200 && r.status !== 401) throw new Error(`${method} ${path}: ${r.status} ${text}`);
  return r.status === 200;
}
const seen = async path => (await fetch(`${host}/${path}.json?${ns}`, { headers: { Authorization: "Bearer owner" } })).json();
const seed = async (path, value) => { const r = await fetch(`${host}/${path}.json?${ns}`, { method: "PUT", headers: { Authorization: "Bearer owner" }, body: JSON.stringify(value) }); assert.equal(r.status, 200, await r.text()); };
const yes = async p => assert.equal(await p, true), no = async p => assert.equal(await p, false);
const guest = "guest_" + "a".repeat(32), guest2 = "guest_" + "b".repeat(32);
const photo = "data:image/jpeg;base64,AAAA";

// rami and sara are friends; omar knows nobody; lina has asked rami; old_one has not opened the new version yet.
const RAMI = "uid-rami", SARA = "uid-sara", OMAR = "uid-omar", LINA = "uid-lina", NEW = "uid-new";
const world = () => ({
  authUsers: { [RAMI]: "rami", [SARA]: "sara", [OMAR]: "omar", [LINA]: "lina" },
  owners: { rami: RAMI, sara: SARA, omar: OMAR, lina: LINA },
  usernames: Object.fromEntries(["rami", "sara", "omar", "lina", "old_one"].map(n => [n, { userKey: n }])),
  users: {
    rami: {
      username: "rami", friends: { sara: true }, incomingFriendRequests: { lina: { senderUid: "lina", senderDisplayName: "lina" } },
      body: { "2026-12-01": { weight: 80 } }, nutritionProfile: { age: 35 }, progressPhotos: { "2026-11-30": photo }, mealPrefs: { ramadan: false },
      days: { "2026-12-22": { water: 2 } }, avatar: "photo:1", avatarPhoto: photo, shareNutrition: true, invite: { code: "abc123", expires: Date.now() + 1e9 },
      chats: { sara: { 1: { id: "1", text: "hi", sentAtUtc: "x" } } }, chatInbox: { sara: { last: { id: "1", text: "hi" }, readId: "1" } }, shopping: { s1: { name: "Store" } }
    },
    sara: { username: "sara", friends: { rami: true }, days: { "2026-12-22": { water: 1 } }, body: { x: 1 }, avatarPhoto: photo, chats: { rami: { 1: { id: "1", text: "hi", sentAtUtc: "x", mine: true } } }, chatInbox: { rami: { last: { id: "1", text: "hi", mine: true } } } },
    omar: { username: "omar", days: { "2026-12-22": { water: 9 } } },
    lina: { username: "lina", requested: { rami: true }, avatarPhoto: photo },
    old_one: { username: "old_one", body: { x: 1 } },
    [guest]: { uid: guest }
  },
  MealCatalog: { m1: { name: "Soup", createdBy: "", isSeed: true, mealType: "Vegetarian", ingredients: ["water"] }, r1: { name: "Rami's pie", createdBy: "rami", nutrition: { kcal: 500 }, ingredientLines: [{ id: "flour" }], steps: [{ text: "Bake" }], preparationMinutes: 40 } }, MealPhotos: { m1: photo }, PhotoQuota: { rami: { "2026-12-21": 3 } }
});
beforeEach(() => seed("", world()));

test("without a key nothing can be read or written", async () => {
  for (const path of ["", "users", "users/rami", "users/rami/body", "users/rami/avatar", "usernames", "owners", "authUsers", "MealCatalog", "MealPhotos"]) await no(ask(null, "GET", path));
  await no(ask(null, "GET", "users/rami", undefined, "&shallow=true"));
  await no(ask(null, "PUT", "users/rami/username", "x"));
  await no(ask(null, "PUT", "MealCatalog/m2", { name: "x" }));
});

test("the owner reads and writes the whole account", async () => {
  await yes(ask(RAMI, "GET", "users/rami", undefined, "&shallow=true"));
  await yes(ask(RAMI, "GET", "users/rami/days", undefined, `&orderBy="$key"&startAt="2026-12-01"`));
  for (const path of ["users/rami", "users/rami/body", "users/rami/chats/sara", "users/rami/progressPhotos", "PhotoQuota/rami/2026-12-21", "authUsers/" + RAMI, "usernames", "owners/sara", "MealCatalog", "MealPhotos/m1"]) await yes(ask(RAMI, "GET", path));
  await yes(ask(RAMI, "PUT", "users/rami/body/2026-12-22", { weight: 79 }));
  await yes(ask(RAMI, "PATCH", "users/rami", { avatar: "beard", avatarPhoto: null, "shopping/s1/name": "Lidl" }));
  await yes(ask(RAMI, "DELETE", "users/rami/progressPhotos"));
});

test("nobody lists accounts, owners or keys", async () => {
  for (const path of ["", "users", "owners", "authUsers", "authUsers/" + SARA, "PhotoQuota"]) await no(ask(RAMI, "GET", path));
  await no(ask(RAMI, "GET", "users", undefined, "&shallow=true"));
});

test("a friend reads the meals and what is shared, nothing else", async () => {
  for (const p of ["days", "weeklyPlan", "hearts", "avatar", "avatarPhoto", "shareNutrition", "shareStats", "sharedReview", "sync", "chats/sara", "chatInbox/sara"]) await yes(ask(SARA, "GET", "users/rami/" + p));
  for (const p of ["", "/body", "/nutritionProfile", "/progressPhotos", "/mealPrefs", "/shopping", "/shoppingHistory", "/chats", "/chatInbox", "/chats/omar", "/friends", "/invite", "/incomingFriendRequests", "/username"]) await no(ask(SARA, "GET", "users/rami" + p));
  for (const p of ["days/2026-12-22", "username", "shareNutrition", "friends/omar", "avatar", "shopping/s1/name", "sharedReview", "invite"]) await no(ask(SARA, "PUT", "users/rami/" + p, "x"));
});

test("a stranger reads only the drawn avatar", async () => {
  await yes(ask(OMAR, "GET", "users/rami/avatar"));
  for (const p of ["days", "weeklyPlan", "hearts", "avatarPhoto", "shareNutrition", "shareStats", "sync", "body", "invite", "chats/sara/1", "chats/sara", "chatInbox/sara", "shopping"]) await no(ask(OMAR, "GET", "users/rami/" + p));
  await no(ask(OMAR, "PUT", "users/rami/days/2026-12-22", {}));
  await no(ask(OMAR, "DELETE", "users/rami"));
  await yes(ask(RAMI, "GET", "users/lina/avatarPhoto")); // she asked rami
  await no(ask(LINA, "GET", "users/rami/avatarPhoto"));
});

test("a key without an account opens nothing, also where a field is empty", async () => {
  await no(ask(NEW, "PUT", "users/sara/days/2026-12-23", { a: 1 }));
  for (const p of ["days", "shopping", "chats/rami", "syncRequest"]) await no(ask(NEW, "GET", "users/sara/" + p));
  for (const p of ["shopping/x", "sync", "syncRequest", "syncOutgoing", "friends/x", "requested/x", "hearts/2026-12-22/m1/x"]) await no(ask(NEW, "PUT", "users/sara/" + p, "x"));
  await no(ask(NEW, "DELETE", "users/sara/syncRequest"));
});

test("claiming: a new name, a guest account, never a named account of somebody else", async () => {
  const claim = (uid, key) => ask(uid, "PATCH", "", { [`authUsers/${uid}`]: key, [`owners/${key}`]: uid });
  await no(claim(NEW, "rami"));
  await no(claim(NEW, "old_one"));
  await no(ask(NEW, "PUT", "owners/old_one", NEW));
  await no(ask(NEW, "PUT", "authUsers/" + NEW, "rami"));
  await no(claim(NEW, "Bad Name"));
  await yes(claim(NEW, guest));
  await yes(ask(NEW, "GET", "users/" + guest));
  await no(claim("uid-2", guest));
  await no(claim(NEW, guest2)); // one key, one account
  await yes(claim("uid-2", guest2));
  await yes(ask("uid-2", "PATCH", "users/" + guest2, { uid: guest2 }));
});

test("the person who runs Makdous can unlock an account that missed the change", async () => {
  await seed("claimable/old_one", true);
  await yes(ask(NEW, "PATCH", "", { [`authUsers/${NEW}`]: "old_one", "owners/old_one": NEW }));
  await no(ask(OMAR, "PATCH", "", { [`authUsers/${OMAR}`]: "old_one", "owners/old_one": OMAR, "owners/omar": null }));
  await no(ask(NEW, "PUT", "claimable/rami", true));
});

test("a friend request is mine to send and to take back", async () => {
  const request = { senderUid: "omar", senderDisplayName: "omar", sentAtUtc: "x" };
  await yes(ask(OMAR, "PATCH", "", { "users/rami/incomingFriendRequests/omar": request, "users/omar/requested/rami": true }));
  await no(ask(OMAR, "PUT", "users/rami/incomingFriendRequests/lina", { ...request, senderUid: "lina" }));
  await no(ask(OMAR, "PUT", "users/rami/incomingFriendRequests/omar", { ...request, senderUid: "sara" }));
  await no(ask(OMAR, "PUT", "users/rami/friends/omar", true));
  await no(ask(OMAR, "GET", "users/rami/days"));
  await yes(ask(OMAR, "GET", "users/rami/incomingFriendRequests/omar"));
  await no(ask(OMAR, "GET", "users/rami/incomingFriendRequests/lina"));
  await yes(ask(OMAR, "DELETE", "users/rami/incomingFriendRequests/omar"));
});

const befriend = (me, them, proof) => ({ [`users/${me}/friends/${them}`]: true, [`users/${me}/requested/${them}`]: null, [`users/${me}/incomingFriendRequests/${them}`]: null, [`users/${them}/friends/${me}`]: proof, [`users/${them}/requested/${me}`]: null, [`users/${them}/incomingFriendRequests/${me}`]: null });

test("accepting a request makes friends on both sides; without one it does not", async () => {
  await yes(ask(RAMI, "PATCH", "", befriend("rami", "lina", true)));
  assert.deepEqual([await seen("users/lina/friends"), await seen("users/lina/requested")], [{ rami: true }, null]);
  await no(ask(RAMI, "PATCH", "", befriend("rami", "omar", true)));
  await yes(ask(RAMI, "DELETE", "users/lina/friends/rami"));
});

test("an invite link makes friends with its code, until it runs out", async () => {
  await no(ask(OMAR, "PATCH", "", befriend("omar", "rami", "wrong")));
  await no(ask(OMAR, "PATCH", "", befriend("omar", "sara", "abc123")));
  await yes(ask(OMAR, "PATCH", "", befriend("omar", "rami", "abc123")));
  await yes(ask(OMAR, "GET", "users/rami/days"));
  await yes(ask(OMAR, "PATCH", "", befriend("omar", "rami", "abc123"))); // twice does no harm
  await seed("users/rami/invite/expires", Date.now() - 1000);
  await no(ask(LINA, "PUT", "users/rami/friends/lina", "abc123"));
});

test("hearts only from friends and only in their own name", async () => {
  await yes(ask(SARA, "PUT", "users/rami/hearts/2026-12-22/m1/sara", "2026-12-22T10:00:00Z"));
  await yes(ask(SARA, "DELETE", "users/rami/hearts/2026-12-22/m1/sara"));
  await no(ask(SARA, "PUT", "users/rami/hearts/2026-12-22/m1/omar", "x"));
  await no(ask(OMAR, "PUT", "users/rami/hearts/2026-12-22/m1/omar", "x"));
});

const send = (from, to, id, message, theirs = message) => ({ [`users/${from}/chats/${to}/${id}`]: { ...message, mine: true }, [`users/${from}/chatInbox/${to}/sentId`]: id, [`users/${to}/chats/${from}/${id}`]: theirs, [`users/${to}/chatInbox/${from}/last`]: theirs });

test("chat: friends write to each other, nobody changes or invents a message", async () => {
  const m = { id: "2", text: "Recipe?", sentAtUtc: "x", meal: { mealId: "m1", date: "2026-12-22" } };
  await yes(ask(SARA, "PATCH", "", send("sara", "rami", "2", m)));
  await no(ask(OMAR, "PATCH", "", send("omar", "rami", "2", m)));
  await no(ask(SARA, "PUT", "users/rami/chats/sara/2", { ...m, text: "other" }));
  await no(ask(SARA, "DELETE", "users/rami/chats/sara/2"));
  await no(ask(SARA, "DELETE", "users/rami/chats/sara"));
  await no(ask(SARA, "PUT", "users/rami/chats/sara/3", { ...m, id: "3", mine: true })); // as if rami had written it
  await no(ask(SARA, "PUT", "users/rami/chats/omar/3", m));
  await no(ask(SARA, "PUT", "users/rami/chats/sara/3", { ...m, text: "x".repeat(1001) }));
  await no(ask(SARA, "PUT", "users/rami/chats/sara/3", { ...m, text: "" }));
  await no(ask(SARA, "PUT", "users/rami/chatInbox/sara/readId", "1"));
  await yes(ask(RAMI, "PUT", "users/rami/chatInbox/sara/readId", "2"));
});

test("sync: ask, accept, change each other's plan and list, stop", async () => {
  const link = (partner, listHost) => ({ partner, listHost, since: "2026-12-22" });
  await no(ask(OMAR, "PUT", "users/rami/syncRequest", { from: "omar" })); // not friends
  await no(ask(SARA, "PUT", "users/rami/sync", link("sara", "rami"))); // rami did not ask
  await yes(ask(RAMI, "PUT", "users/sara/syncRequest", { from: "rami", fromName: "rami" }));
  await no(ask(RAMI, "PUT", "users/sara/syncRequest", { from: "lina" }));
  await yes(ask(RAMI, "PUT", "users/rami/syncOutgoing", "sara"));
  await yes(ask(RAMI, "GET", "users/sara/syncRequest"));
  await yes(ask(SARA, "GET", "users/rami/syncOutgoing"));
  await no(ask(OMAR, "GET", "users/rami/syncOutgoing"));
  await no(ask(OMAR, "GET", "users/sara/syncRequest"));
  await no(ask(SARA, "PUT", "users/rami/days/2026-12-23", { water: 1 }));
  await yes(ask(SARA, "GET", "users/rami/shopping"));
  await yes(ask(SARA, "PUT", "users/rami/shopping/s1/items/i1", { name: "Bread" }));
  await no(ask(OMAR, "PUT", "users/rami/sync", link("omar", "rami")));
  await yes(ask(SARA, "PATCH", "", { "users/rami/sync": link("sara", "rami"), "users/sara/sync": link("rami", "rami"), "users/sara/syncRequest": null, "users/rami/syncOutgoing": null }));
  await yes(ask(SARA, "PUT", "users/rami/days/2026-12-23", { water: 1 }));
  await yes(ask(RAMI, "PUT", "users/sara/days/2026-12-23", { water: 1 }));
  await yes(ask(SARA, "PATCH", "users/rami", { "shopping/s1/items/i1": null, "shoppingHistory/bread": { count: 1 }, "shoppingBought/i1": { name: "Bread" } }));
  await yes(ask(SARA, "GET", "users/rami/shoppingRoutes"));
  await yes(ask(SARA, "PATCH", "", { "users/rami/shopping/s1/items/i2": { name: "Milk" }, "users/rami/shoppingRoutes/milk": "s1" }));
  await no(ask(SARA, "GET", "users/rami/body"));
  await no(ask(OMAR, "GET", "users/rami/shopping"));
  await no(ask(OMAR, "DELETE", "users/rami/sync"));
  await yes(ask(SARA, "DELETE", "users/rami/sync"));
  await no(ask(SARA, "PUT", "users/rami/days/2026-12-24", { water: 1 }));
  await no(ask(SARA, "GET", "users/rami/shopping"));
});

test("a new username takes everything along in one change", async () => {
  await seed("users/rami/sync", { partner: "sara", listHost: "rami", since: "x" }); await seed("users/sara/sync", { partner: "rami", listHost: "rami", since: "x" });
  await seed("users/lina/incomingFriendRequests/rami", { senderUid: "rami", senderDisplayName: "rami" });
  const all = await seen("users/rami"), theirs = await seen("users/sara/chats/rami");
  const change = {
    ["authUsers/" + RAMI]: "rami2", "owners/rami2": RAMI, "owners/rami": null, "usernames/rami2": { userKey: "rami2" }, "usernames/rami": null,
    "users/rami2": { ...all, username: "rami2", sync: { ...all.sync, listHost: "rami2" } }, "users/rami": null,
    "users/sara/friends/rami2": true, "users/sara/friends/rami": null, "users/sara/chats/rami2": theirs, "users/sara/chats/rami": null,
    "users/sara/chatInbox/rami2": await seen("users/sara/chatInbox/rami"), "users/sara/chatInbox/rami": null,
    "users/sara/sync/partner": "rami2", "users/sara/sync/listHost": "rami2",
    "users/lina/requested/rami2": true, "users/lina/requested/rami": null,
    "users/lina/incomingFriendRequests/rami2": { senderUid: "rami2", senderDisplayName: "rami2" }, "users/lina/incomingFriendRequests/rami": null,
    "MealCatalog/r1/createdBy": "rami2"
  };
  await no(ask(RAMI, "PATCH", "", { ...change, "users/sara/chats/rami2": { 1: { id: "1", text: "something else", sentAtUtc: "x", mine: true } } }));
  await no(ask(RAMI, "PATCH", "", Object.fromEntries(Object.entries(change).map(([k, v]) => [k.replaceAll("rami2", "omar"), JSON.parse(JSON.stringify(v).replaceAll("rami2", "omar"))]))));
  await no(ask(OMAR, "PATCH", "", { ["authUsers/" + OMAR]: "omar2", "owners/omar2": OMAR, "owners/omar": null, "users/sara/friends/omar2": true }));
  await yes(ask(RAMI, "PATCH", "", change));
  await yes(ask(RAMI, "GET", "users/rami2/body"));
  await no(ask(RAMI, "GET", "users/rami"));
  await yes(ask(RAMI, "GET", "users/sara/days"));
  await yes(ask(SARA, "GET", "users/rami2/days"));
  await yes(ask(SARA, "PUT", "users/rami2/days/2026-12-25", { water: 1 }));
  assert.deepEqual(await seen("users/sara/chats"), { rami2: theirs });
  await yes(ask(RAMI, "PATCH", "MealCatalog/r1", { name: "Pie" })); // still their meal
});

const ADMIN = "uid-admin";

test("shared meals: everybody adds, under their own name", async () => {
  await yes(ask(OMAR, "PUT", "MealCatalog/m2", { name: "Bread", createdBy: "omar", isArchived: false }));
  await yes(ask(OMAR, "PATCH", "MealCatalog/m2", { name: "Flatbread", isArchived: true, steps: [{ text: "Bake" }] }));
  await yes(ask(OMAR, "PATCH", "MealCatalog/m2", { isArchived: false, nutrition: null }));
  await no(ask(OMAR, "PUT", "MealCatalog/m3", { name: "Rice" }));
  await no(ask(OMAR, "PUT", "MealCatalog/m3", { name: "Rice", createdBy: "rami" }));
  await no(ask(OMAR, "PUT", "MealCatalog/m3", { name: "Rice", createdBy: "rami", isSeed: true }));
  await no(ask(OMAR, "PATCH", "MealCatalog/m2", { createdBy: "rami" }));
  await no(ask(OMAR, "PUT", "MealCatalog/m2", { name: "x".repeat(201), createdBy: "omar" }));
  await no(ask(NEW, "PUT", "MealCatalog/m3", { name: "Rice", createdBy: "" })); // a key without an account
  await no(ask(NEW, "PUT", "MealCatalog/m3", { name: "Rice", isSeed: true, createdBy: "" }));
});

test("shared meals: the built-in ones come from any phone, and stay as they are", async () => {
  await yes(ask(OMAR, "PUT", "MealCatalog/m90", { name: "Maqluba", createdBy: "", isSeed: true, ingredients: ["rice"], servingsYield: 1 }));
  await no(ask(OMAR, "PUT", "MealCatalog/m90", { name: "Maqluba", createdBy: "", isSeed: true, ingredients: ["mud"], servingsYield: 1 }));
  await no(ask(OMAR, "PUT", "MealCatalog/m90", { name: "Maqluba", createdBy: "omar", isSeed: true }));
});

test("shared meals: others only fill in what is missing", async () => {
  for (const change of [{ name: "x" }, { isArchived: true }, { mealType: "Meat" }, { createdBy: "omar" }, { isSeed: false }, { photoUrl: "https://example.com" }, { language: "de" }, { ingredients: ["mud"] }, { ingredients: null }, { tags: ["x"] }, { other: 1 }])
    await no(ask(OMAR, "PATCH", "MealCatalog/m1", change));
  await no(ask(OMAR, "PATCH", "MealCatalog/m1", { nutrition: { kcal: 100 }, name: "x" })); // all or nothing
  await yes(ask(OMAR, "PATCH", "MealCatalog/m1", { nutrition: { kcal: 100 }, ingredientLines: [{ id: "water" }], servingsYield: 4, suitableSlots: ["Dinner"], preparationMinutes: 20 }));
  await yes(ask(OMAR, "PATCH", "MealCatalog/m1", { steps: [{ text: "Boil" }] }));
  for (const change of [{ nutrition: { kcal: 1 } }, { nutrition: null }, { "nutrition/kcal": 1 }, { ingredientLines: [{ id: "mud" }] }, { servingsYield: 9 }, { suitableSlots: ["Meal1"] }, { preparationMinutes: 1 }, { steps: [{ text: "x" }] }, { "steps/0/text": "x" }, { "steps/1": { text: "x" } }])
    await no(ask(OMAR, "PATCH", "MealCatalog/m1", change));
  for (const change of [{ name: "x" }, { isArchived: true }, { nutrition: { kcal: 1 } }, { steps: null }, { createdBy: "omar" }]) await no(ask(OMAR, "PATCH", "MealCatalog/r1", change));
  await no(ask(OMAR, "PATCH", "MealCatalog/none", { nutrition: { kcal: 1 } }));
  await no(ask(NEW, "PATCH", "MealCatalog/m1", { sideDishes: ["x"] }));
  await no(ask(NEW, "PATCH", "MealCatalog/r1", { suitableSlots: ["Dinner"] }));
});

test("shared meals: nobody deletes one, and whoever runs Makdous may change any", async () => {
  for (const uid of [OMAR, RAMI, ADMIN]) for (const path of ["MealCatalog", "MealCatalog/m1", "MealCatalog/r1", "MealPhotos/m1", "MealPhotos"]) await no(ask(uid, "DELETE", path));
  await no(ask(ADMIN, "PATCH", "MealCatalog/m1", { isArchived: true }));
  await no(ask(ADMIN, "PUT", "admins/" + ADMIN, true)); // only by hand in the console
  await seed("admins/" + ADMIN, true);
  await yes(ask(ADMIN, "PATCH", "MealCatalog/m1", { isArchived: true, nutrition: { kcal: 5 } }));
  await yes(ask(ADMIN, "PATCH", "MealCatalog/r1", { name: "Pie", nutrition: null }));
  await yes(ask(ADMIN, "PUT", "MealPhotos/m1", photo + "B"));
  await yes(ask(ADMIN, "GET", "admins/" + ADMIN));
  await yes(ask(OMAR, "GET", "admins/" + OMAR)); // nothing there
  for (const path of ["admins", "admins/" + ADMIN]) await no(ask(OMAR, "GET", path));
  await no(ask(ADMIN, "GET", "users/rami")); // the meals, not the accounts
});

test("meal photos: the first one from anybody, a new one from whoever added the meal", async () => {
  await yes(ask(OMAR, "PUT", "MealPhotos/r1", photo));
  await no(ask(OMAR, "PUT", "MealPhotos/r1", photo + "B"));
  await yes(ask(RAMI, "PUT", "MealPhotos/r1", photo + "B"));
  await no(ask(RAMI, "PUT", "MealPhotos/m1", photo + "B"));
  await no(ask(OMAR, "PUT", "MealPhotos/m2", "https://example.com/x.jpg"));
  await no(ask(NEW, "PUT", "MealPhotos/m2", photo));
});

test("the photo count only goes up by one, and only one's own", async () => {
  await yes(ask(RAMI, "PUT", "PhotoQuota/rami/2026-12-21", 4));
  await no(ask(RAMI, "PUT", "PhotoQuota/rami/2026-12-21", 1));
  await no(ask(RAMI, "DELETE", "PhotoQuota/rami"));
  await no(ask(OMAR, "PUT", "PhotoQuota/rami/2026-12-21", 5));
  await yes(ask(OMAR, "PUT", "PhotoQuota/omar/2026-12-21", 1));
});
