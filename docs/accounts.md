# Accounts

How Makdous knows whose data is whose (since 4.5), and the few things that are done by hand in the
[Firebase console](https://console.firebase.google.com) for the project `meal-planner-af799`.

## How it works

- Every phone gets a hidden Firebase account on its first start. Nobody has to do anything, guests included.
- The first phone that opens an account with 4.5 or later keeps it.
- "Protect your account" (Settings, or the card on Home once there is something to lose) adds an e-mail and a password. They open the account on another
  phone. "Forgot password" sends an e-mail.
- The address does not have to be confirmed. The app shows it once and asks whether it is right; a wrong one can be changed
  in Settings, which sends a link to the new address.
- The e-mail address stays with Firebase Authentication. It is not written into the database.
- `database.rules.json` says who may read and write what. Its tests run in Firebase's local emulator:

  ```bash
  npx firebase-tools@15 emulators:exec --project demo-makdous --only database "node --test rules-test/*.test.js"
  ```

## Setting it up, in this order

### 1. Switch on the two ways to sign in (before the release)

1. Firebase console → the project → **Build → Authentication**. The first time: **Get started**.
2. Tab **Sign-in method** → **Add new provider** → **Email/Password** → switch on the first switch only → **Save**.
3. **Add new provider** → **Anonymous** → switch it on → **Save**. If it offers to delete anonymous accounts after 30 days,
   leave that off: people who never add an e-mail are anonymous accounts.
4. The gear beside "Project overview" → **Project settings** → tab **General** → copy the **Web API key**.
   It goes into `MealPlanner.Web/Program.cs` (`FirebaseOptions.ApiKey`). It is public by design: every visitor's browser gets it.

Optional: **Authentication → Templates** sets the sender's name and the text of the e-mails, and **Templates → language**
their language where the app does not send one.

### 2. Release, and let everybody open the app once

Each phone claims its account the first time it opens 4.5. Ask everybody to add an e-mail and a password as well.
Keep this step short, a few days at most.

### 3. Publish the rules

1. Firebase console → **Build → Realtime Database** → tab **Rules**.
2. Copy what is there now into a note. Pasting it back undoes this step.
3. Replace everything with the content of `database.rules.json` → **Publish**.
4. Open Makdous on two phones and check that each shows its own week.

The deploy workflow only publishes the website, never the rules. Paste them again after every change to the file.

The chat with friends appears by itself on the next start after this (`AccountSession.IsDatabaseProtectedAsync`).

### 4. Make yourself the admin of the shared meals

With the rules in place a meal can be renamed, hidden or changed only by whoever added it, and the built-in meals by nobody.
Everybody can still add meals and fill in what a meal lacks. To look after all meals and photos yourself:

1. Realtime Database → tab **Data** → `owners` → your username. Copy the value, your **User UID**.
2. Hover over the root → **+**. Name: `admins`, and below it that UID with the value `true` (not in quotes).
3. Open Makdous again. Every meal has its "Edit" button now.

A new username does not change the UID. A guest account that is replaced by another account does.

## Unlocking an account

Two people may need help. Their data is still there.

**The phone still has the account, but shows the sign-in page** (it did not open 4.5 before step 3):

1. Realtime Database → tab **Data** → hover over the root → **+**. Name: `claimable`, and below it the username with the
   value `true`.
2. They open Makdous again on that phone. The account is theirs now; ask them to add an e-mail.
3. Delete `claimable` again.

**The phone is gone and the account had no e-mail:**

1. On the new phone they open Makdous and add an e-mail and a password (Settings → Protect account).
2. **Authentication → Users**: find that e-mail and copy its **User UID**.
3. Realtime Database → **Data**: set `owners/{username}` to that UID, and `authUsers/{UID}` to the username.
4. On the phone: Settings → Sign out, then sign in with the same e-mail. The old account opens.

Be sure it is really them: this hands over the whole account.
