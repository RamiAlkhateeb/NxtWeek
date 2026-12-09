// Checks a Realtime Database export before the strict rules are deployed (docs/security.md, "Migration", step 5).
// Usage: node tools/audit-members.mjs export.json [maxMembers]
// Reads only the local file; it never talks to Firebase.
import { readFileSync } from "node:fs";

const [file, maxArg] = process.argv.slice(2);
if (!file) {
  console.error("Usage: node tools/audit-members.mjs <database-export.json> [maxMembersPerKey=4]");
  process.exit(2);
}
const maxMembers = Number(maxArg ?? 4);
const db = JSON.parse(readFileSync(file, "utf8"));
const users = db.users ?? {};
const members = db.members ?? {};
const recovery = db.recovery ?? {};

const keys = Object.keys(users);
const unclaimed = keys.filter(k => !members[k] || Object.keys(members[k]).length === 0);
const crowded = Object.entries(members).filter(([, m]) => Object.keys(m ?? {}).length > maxMembers);

const keysByUid = new Map();
for (const [key, m] of Object.entries(members))
  for (const uid of Object.keys(m ?? {})) keysByUid.set(uid, [...(keysByUid.get(uid) ?? []), key]);
const busyUids = [...keysByUid].filter(([, ks]) => ks.length > 1);

const named = k => users[k]?.username ? ` (@${users[k].username})` : "";
console.log(`${keys.length} accounts, ${Object.keys(members).length} with members, ${Object.keys(recovery).length} with a recovery code.\n`);

console.log(`Accounts with data but no members (${unclaimed.length}); they are locked out once the rules are deployed:`);
for (const k of unclaimed) console.log(`  ${k}${named(k)}`);

console.log(`\nDevices that are members of more than one account (${busyUids.length}); a device that switched accounts, or someone collecting them:`);
for (const [uid, ks] of busyUids.sort((a, b) => b[1].length - a[1].length)) console.log(`  ${uid}: ${ks.length} → ${ks.join(", ")}`);

console.log(`\nAccounts with more than ${maxMembers} members (${crowded.length}):`);
for (const [k, m] of crowded) console.log(`  ${k}${named(k)}: ${Object.keys(m).length}`);
