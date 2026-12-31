# ADR-007 - Server management API

Status: **proposed** (December 2026). Gives the backoffice and the website an internal door to read the state of the server and to ask
for a closed set of actions. It rests on [ADR-001](ADR-001-execution-model.md) (the world only changes on the tick),
[ADR-003](ADR-003-write-behind.md) and [ADR-004](ADR-004-session-and-saving.md) (write off the tick, "done" only after the commit) and
[ADR-006](ADR-006-signed-manifest.md) (ECDSA P-256 signature with its own label). Accounts and sanctions (S2-49, S2-50) already
exist; the item history (S2-48) comes in when it is in `main`.

## Decision

### 1. Where it lives and who gets in

- Each process exposes **its own part**, in the same format, under `/management/v1`: the auth process (accounts, sanctions,
  passwords) and the game process (status, characters, items, kick, notice). The web client joins the two addresses. In a single
  process (`Single`) both are on the same address.
- An internal HTTP server (Kestrel) started by the service itself, **off if `Management:Address` is not configured**. `http` only on
  `127.0.0.1`/`::1`; any other address needs `https` with a configured certificate, otherwise the service refuses to start. No Redis in
  between, no redirects, no CORS.
- **Three credentials**, one per scope: `Site`, `Read`, `Command` (`Management:Credentials:Site|Read|Command`, or `...File`), in the
  `ServiceCredential` pattern: 32 to 256 characters, compared in constant time, **two valid per scope** so they can be rotated without
  stopping (`Site`/`SiteNext`). The same value in two scopes refuses to start. A right credential on the wrong scope: 403. No credential
  or a wrong one: 401.
- Limits: maximum body (16 KiB for commands, 1 KiB elsewhere, 4 KiB for passwords), maximum response 1 MiB, requests per minute per
  credential scope (`Management:RequestsPerMinute:Site|Read|Command`; defaults 6000, 600 and 120), and a slow connection does not hold
  the service (header and body timeouts).
- A missing entity answers 404 **with a body and a stable code** (for example `{"error":"account-not-found"}`), so a client can tell
  it from a missing route (an empty 404).

### 2. Reads

Read from the database or from copies the tick publishes (an immutable snapshot swapped by reference); **never wait for the tick and
never touch the world**. Never returns a password hash, a character delete code, an IP, nor (outside the separate personal-data
request) the email. Search and paging are done on the server with a limited page size; text that looks like an email is refused.

### 3. Password check for the website

`POST /accounts/verify` (scope `Site`) uses **the same counters** as the login (`LoginFailures`, per account and per address, IPv6
by /64), with the address of the player that the Site sends (it is believed only because it comes with the Site credential). It
answers `ok`, `wrong` or `too-many-attempts`, the same for names that do not exist (they count too), and always computes the hash, on
at most a quarter of the cores at a time (above that, 429). The address must be one a player can have: the machine's own is refused.

### 4. Signed commands

`POST /commands` (credential `Command`), JSON body and signature in `X-Qcx-Signature` (ECDSA P-256, r || s, over SHA-256 of
`"QCX-COMMAND-1" || 0x00 || exact bytes of the body`). The public keys (at most two, for rotation) are in
`Management:Commands:PublicKeys`; with none the route does not exist. The server verifies **before reading**, refuses unknown or
repeated fields (400) and an invalid signature with 403 and no receipt. Then it decides again, without trusting the Admin: validity by
**its own** clock (at most 5 minutes in the future), realm, a closed list of types (`kick-character`, `send-notice`,
`sanction-account`, `lift-sanction`), the permission each type accepts (`character.kick`, `notice.send`, `account.mute`,
`account.suspend`, `account.ban`, `appeal.review`), the reason (up to 500), hourly limits **per author and per type**
(`Management:Commands:MaxPerHour`, 30) and a ceiling per type that does not depend on the author (`MaxPerHourPerType`, 200: the author
is text in the signed body), counted in the database after the command's row is stored, and it refuses to act on accounts with GM
permissions (those of a permission group: the `RankedSanctions` rule). Every signed command, refused or not, leaves a row in
`management_commands` (game database, 90 days).

- **Receipt and repeat.** The `id` is the key of the row. The same `id` with the same content (ignoring validity and the audit line)
  returns the stored receipt, also after a restart, because the decision reads from the database and not from memory. With other
  content it returns a "refused" receipt and the stored row stays as it was. A final state never changes
  (`UPDATE ... WHERE state = accepted`).
- **Receipt and effect do not fit one unit.** The receipt is in the game database and the sanction in the auth one. So the command's
  `id` goes to the sanction, in a unique column (`CommandId`, and `RevokeCommandId` for lifting), and
  `ISanctionService.ApplyAsync`/`LiftAsync` accept it and are idempotent: the same `id` returns the same sanction. This changes the
  plugin API (see `docs/project/API-BREAKS.md`). The receipt is written **before** the effect ("accepted") and becomes "applied" **after** the
  effect is in the database; it does not go through the tick's write queue because none of the effects belongs to the world.
- **Refuse only what is certain.** An unexpected failure while running a command does not refuse it, because the effect may already be
  saved: it stays "accepted" and the recovery resolves it (a sanction by asking the auth server for the `id`, the rest once the command
  expired with the margin). An unknown account is an explicit refusal (`account-not-found`). A mute needs the permission its
  duration requires, decided by the server: up to 7 days `account.mute` (or a stronger one), without an end or longer `account.ban`.
- **Owner.** Each row keeps the `Owner` (realm and channel). Each instance only recovers its own; the others' only after
  `Management:Commands:RecoverOthersAfterMinutes` (10) without finishing.
- **Restart half way.** At startup (and every 10 seconds, if the auth server does not answer yet), a sanction or lift command left
  "accepted" **is resolved by asking the auth server for that `id`**: if the sanction exists it becomes "applied"; if it does not, it
  never happened and becomes "refused" **only after the command expired, with one minute of margin** (a call in flight may still
  write). It is never refused blindly. Calls that fail because the auth server does not answer are repeated (they are idempotent) and,
  when the attempts run out, stay "accepted" until this resolution. A **notice** leaves no effect in the database: if the server
  falls between showing it and storing the receipt, the receipt becomes "refused" (interrupted) even if the notice was shown. The same
  for kick.
- **Execution.** The HTTP handler records and puts the work in a **bounded queue** (`Management:Commands:QueueSize`, 256); when full,
  the command is refused with a receipt and the answer is 503. A single worker runs them in order. What touches the world (showing the
  notice) goes to the tick queue, which takes **at most `Management:Commands:MaxPerTick` per tick** (4). Network and database calls
  never run on the tick.
- **States.** requested (on the Admin side) -> accepted -> applied | refused. "unknown" is the 404 answer to `GET /commands/{id}` for
  an `id` never seen. The answer waits up to 5 s: 200 with the final receipt or 202 with `accepted`.
- **Kick on any core.** Resolves the character to the account in the game database; the shared key `account:token:{account}` says
  whether it is in the game; `account:drop-connection` (existing, from inside the cluster) is published, the core that has the session
  closes it and saves the character, and the receipt only becomes "applied" when the key disappears, which happens after saving. If
  the player changes core during the command, the key follows and the command waits for it wherever it is. If it does not leave in
  15 s, "refused".
- **Notice on all channels.** The core that received it shows it through the tick and publishes in the shared cache **only the exact
  body and signature**; each core repeats the full check (signature, permission, text, maximum validity, realm and channel) and ignores
  an `id` it already showed. Nothing from the cache is worth anything without the signature. The receipt of a notice for another
  channel says it was published and that nobody confirmed.
- **Sanction:** the auth server writes the sanction (with the `id`) and only then drops the session on every core. The reason of the
  request is internal; what the player reads comes in the command. Lifting first confirms the sanction belongs to that account.

### Status (credential `Site`, game process)

`GET /management/v1/status` answers what the site shows to everyone, and nothing that is not public:

| Field | Meaning |
|---|---|
| `realm`, `online` | the realm's name and whether the process answers |
| `playersOnline`, `channels[]` | players now (published by the tick about once a second) and the same by channel (`name`, `online`, `players`) |
| `sash.maxAbsorption` | the most a sash absorbs, in percent (BAL-11) |
| `rates.exp[]` | the experience rate in force (BAL-01) by level range: `{from, rate}`, `rate` in percent (250 is x2.5), from `from` up to the next band. Without a configuration: one band, `{from: 0, rate: 100}` |
| `rates.item`, `rates.goldDrop`, `rates.goldAmount` | the rates of the items that fall by chance, of the chance that a kill drops yang and of each pile of yang (BAL-01), in percent (100 is x1) |

### Rankings, accesses and personal data (credential `Site`)

- `GET /rankings/level` and `GET /rankings/guilds` (game process): lines `{rank, name, level, class, kingdom, guild}` and
  `{rank, name, level, members, leader}`, by level then experience then who came first. `max` (1 to 100, 50 by default) and `offset`
  (0 to 1000). A character of an account with a ban in force is not listed, and a guild whose leader has one comes with `leader` null; a suspension, which ends by
  itself, changes nothing. The bans are asked of the auth server once per read of the list; without an answer in 2 seconds the ranking goes out with the bans known from
  the last time, and the log has a warning. The pages are cut from one list of the first 1,100 lines, read once for everybody and kept 30 seconds, from an index with the order of the ranking. No id and no account in a line; characters with any permission group and guilds with no
  member are not listed.
- `GET /accounts/mine/{id}/logins?max=` (auth process): the last logins of the account, newest first, `{atUtc, result}` with `result`
  `ok` or `wrong-password`. The table `account_logins` keeps the time and the result only, **no address**, for 90 days; the row is written after
  the login has answered (a known name takes no longer than an unknown one), and rows older than that are deleted by time, every hour. A login that the password cleared but a lock, a suspension or an unconfirmed email stopped is not written.
- `POST /accounts/mine/{id}/personal-data` with `{password, playerAddress}` (auth process), because the credential of the site alone must not read an email: the password
  is checked here, with the counters of the login and at most 10 times an hour per account. A wrong one answers `{"result": "wrong-password"}`; the right one
  `{"result": "ok", "data": ...}`, and leaves `personal-data-read` among the events the owner sees. The code of the second step lives in the site, which asks for it
  before; this server does not know it. In `data`: what the server keeps that belongs to the owner: user name, **the email in
  full**, whether it is confirmed, language, creation date, last login, deletion date if asked, the sanctions in force with their reason (as in
  `GET /accounts/mine/{id}`), the last login that succeeded (whatever came after it), the last 100 logins and the last 100 things done through the site. Never the password hash, the delete code,
  an address, nor the staff's own notes: the owner sees the reason of a sanction in force, nothing else the staff wrote. The characters are the game's (`/accounts/mine/{id}/characters`).
- For the staff, with the credential `Read` (auth process): `GET /accounts/{id}/logins?max=`, the same lines as the owner's, and `POST /accounts/{id}/personal-data`
  with `{staff, reason}`, which answers `{email}` in full. The second is apart so that whoever only looks at an account never gets the email; the backoffice writes who asks and why **before** it asks, and
  the auth server writes a line in its log each time, with the name and the reason (one line, 64 and 200 characters) and without the email. The whole credential has 60 an hour
  and 300 a day, and 10 an hour of the same account (fixed hours and days, in UTC, that start over by themselves); past that it answers 429 and the log has a warning, so a stolen credential cannot list the emails. Later: a scope of its
  own for the personal data, so that the credential that only looks never opens this route.

### Movements and guild money (credential `Read`, game process)

What the movement log (docs/design/items/item-history.md) and the guild's money moves say, newest first. Every route is a `POST` with a JSON body,
read as strictly as the other bodies: `{"staff", "reason", "beforeId", "from", "to", "max"}`, the last four optional. Nothing is asked in the
address, which proxies and the host's own request log write down.

| Route | Lines | Read by the index |
|---|---|---|
| `POST /characters/{id}/item-movements`, `.../yang-movements` | of one character | (player, date), one side at a time |
| `POST /accounts/{id}/item-movements`, `.../yang-movements` | of the characters the account has now (a deleted one is read by its id) | the same, for each |
| `POST /items/{id}/movements` | of one item | (item, id) |
| `POST /guilds/{id}/money-moves` | money into and out of one guild's funds, `{id, atUtc, playerId, amount}` | (guild, date) |

- `staff` and `reason` are required (64 and 200 characters, with at least one letter or digit): the server writes a line in its log for each
  read, with them, the route's id, the period, `beforeId` and `max`, and a warning when the read fails or is refused. The category
  `Pallasite.Game.Management` must stay at Information: otherwise no read is answered (503), so that none goes without its line.
- Ceilings, for the whole staff together: `Management:HistoryReads:PerHour` (600, 1 to 10000), counted first and refused reads included, and
  `Management:HistoryReads:AtOnce` (2, 1 to 10) reads at one time (the next waits 2 s). Past either, 429 with `Retry-After`. When the shared cache
  does not count within 2 s, 503. A read is up to some 20 queries, one after the other, on one database connection at a time.
- `max` (1 to 200, 100 by default) and `beforeId` (the last `id` of the page before): there is no offset. A period is `from` (included) and
  `to` (not included), in UTC, always inside one of the above: the log has no index by date alone, and no route reads it whole.
- A line has ids, numbers, the name of the reason and instants; no character name, address, email or key. The totals of pooled items and yang are
  not an item's or a character's: the empty item id and the numbers of the storage and the market answer an empty list.
- `beforeId` is the last `id` of the page before, of the same route. One that is somebody else's line only moves the date: the answer is
  still of what was asked. One that no longer exists (the retention) answers an empty list.
- Among guild moves of one instant the order is the database's own order of ids.

Query plans in SQLite over tables of a million lines (2,000 players, pages of 200): every read is a search of the index above, without a sort
and under 1 ms; only the guild's moves sort the last term (the id, among moves of one instant). Not measured on MySQL or PostgreSQL.

### 5. Player account (credential `Site`)

Principle: whoever holds the site process must not be able to take over accounts. The Site credential alone can neither set a password,
nor confirm an email, nor close an account, nor read an email. **The auth server issues and checks the proof itself**; the rate limits
only slow things down. The routes (all under `/management/v1`, answers are `{"result": "..."}`; a missing account is a 404 with
`{"error":"account-not-found"}`):

| Route | Body | Results |
|---|---|---|
| `POST /accounts` | `userName`, `email`, `password`, `playerAddress`, `language` | `created`, `refused`, `name-taken`, `email-taken`, `too-many-attempts`, `email-unavailable` |
| `GET /accounts/mine/{id}` | | the owner's view: masked email, state, active sanctions (no characters, no raw email) |
| `POST /accounts/mine/{id}/email/send-code` | `language` | `sent`, `already-confirmed`, `too-many-attempts`, `email-unavailable` |
| `POST /accounts/mine/{id}/email/confirm` | `code` | `confirmed`, `invalid-code`, `too-many-attempts` |
| `PUT /accounts/mine/{id}/password` | `oldPassword`, `newPassword`, `playerAddress`, `language` | `changed`, `wrong-password`, `too-many-attempts`, `not-allowed` |
| `POST /accounts/forgot-password` | `identifier` (name or email), `playerAddress`, `language` | `accepted` (the same for any name; only the identifier is stored, the lookup and the mail happen after the answer), `too-many-attempts`, `email-unavailable`, `unavailable` |
| `POST /accounts/reset-password` | `identifier`, `code`, `newPassword`, `playerAddress`, `language` | `changed` (with `accountId`, so that the site closes that account's sessions on its side), `invalid-code`, `too-many-attempts`, `unavailable` |
| `POST /accounts/mine/{id}/deletion` | `password`, `playerAddress` | `scheduled` (with `dueUtc`), `wrong-password`, `too-many-attempts` |
| `POST /accounts/mine/{id}/deletion/cancel` | `password`, `playerAddress` | `cancelled`, `wrong-password`, `too-many-attempts` |
| `GET /accounts/mine/{id}/characters` (game) | | id, name, level, class, kingdom of each character: no items, no yang |

- **Proofs.** The old password is checked against the login's own failure counters (per account and per address), so the site is no
  shortcut to guess passwords. A forgotten password and an email confirmation use a **one-time code** the auth server creates and sends to
  the owner's email itself: 8 digits, stored only as a hash, valid 30 minutes (24 hours for the confirmation), used once, dead after 5
  wrong tries (counted per account and per address, so a stranger spends his own tries and cannot burn the owner's code). The recovery email names the account's user name. The answer to the site never says whether the account exists. Asking for or giving up a deletion needs the password. A
  deletion can be given up for as long as the deletion itself does not exist, also after the 30 days.
- **Accounts with GM permissions** (a character of the account has command permissions) are refused a password change through the site (`not-allowed`, only said after the old password was proved: before that a wrong password gets `wrong-password` as for anybody). For a forgotten password and a reset a staff account gets the same answers as everybody and no mail. In a single process the auth server asks the game's `IStaffAccounts` directly. With the two apart, the game server
  publishes the set of staff account ids in the shared cache (`staff:accounts`) at start and every `Management:StaffList:RefreshSeconds`
  (30), with an expiry of three times that, and the auth server reads it. **A permission given in the database reaches the auth server
  within one refresh (30 s by default): a new staff account can be reached through the site for that long at most.** A missing or expired
  list (the game server is down) is never read as "nobody is staff": the routes answer `unavailable` (the same for every identifier) and the
  auth server logs a warning, so an operator sees the cause.
- **Email.** A small outbox in the auth database: a row is saved in the same unit as the change that asks for it, a background worker
  sends it, tries again with a growing delay, and **erases the content once sent** (recipient, subject, body: the code is in it). Behind one
  interface with two implementations, chosen by configuration: SMTP (`Email:Smtp:Host|Port|User|Password|PasswordFile|From`, with .NET's own
  `SmtpClient`, STARTTLS always on: no new dependency; it does not do OAuth or provider APIs, a sender for one replaces it when a provider is
  chosen) and a local folder (`Email:Folder`), for development and tests. Without either, the routes that need email answer
  `email-unavailable`. Every password change sends a notice to the owner. An address is used only if `MailAddress` parses it to exactly the same text (accounts made in the game may hold any text as their email): otherwise the row is given up. A row that gave up, or whose code expired, loses its content. Each row is saved right after it is sent, and any failure except cancellation is caught per row. Codes and addresses never go to logs. Texts are in PT-PT and EN,
  together in one file (`EmailTexts`); the language comes in the request.
- **Caps that do not depend on `playerAddress`** (the site declares it): 10 per hour per account and per purpose, and per hour for the whole
  credential (300 per purpose, 200 registrations), besides 5 registrations an hour per address; for a forgotten password the counter per address comes first, then at most 3 mails an hour per account, and the cap for the whole credential only raises a warning in the log instead of blocking everybody. The player's address is required on every account route, and at most 1000 recovery requests wait at a time. A request that was taken and finds the staff list gone waits for it, at most 24 hours. Using a code is limited per address and per code, never per account, so that a stranger cannot use up the owner's tries. The login's failure limits also apply.
- **Record.** What is done through the site (password changed or reset, email confirmed, deletion asked or given up) is kept in
  `account_events`, in the database: no address, no code.
- **Rules still provisional (owner of the project):** a new account is born unconfirmed and does not enter the game until it confirms
  (the site still identifies it); after 24 hours unconfirmed, the name and email are free again; asking for deletion closes the game at once
  and gives 30 days (asking again does not move it); bcrypt cost 12; every change, and asking for a deletion, drops the unused login token and open sessions. An unconfirmed account is freed only when it has no unused code that is still valid. The codes are stored as HMAC-SHA-256 with `Auth:CodeKey`, a secret of the login server alone; without it, with a key derived for this use from `Auth:Credential` (which the game server also has, the site never); with neither they are SHA-256 and the start warns outside Development. Changing the key ends the codes that are waiting, and two login servers on one database need the same one.
- **Two-factor login** lives in the site's database and stays there. It protects the site session, not the game login: someone who knows
  the password still logs in to the game without it, and this server does not see it. That is one more reason the proofs above are
  checked here and not in the site.
- The route that returned an account's email by name or email was removed: nothing needs it.

## Erasing an account (S2-64)

Asking for a deletion starts 30 days. When they are over, a job in the login process (`AccountErasureWorker`, every 10 minutes) erases
the account, character by character of the game data and then the account itself. It reaches the game's tables because the login process
also registers the game database (same `Database` section: both live in one database today; a login process without it erases nothing and
logs a warning).

- **Per account, in this order, each step in one transaction and repeatable:** (1) claim the account (`DeletionClaimedUntil`, 15 minutes;
  another process, or the same one a minute later, skips it, and a crashed one loses the claim when the time passes); (2) the game half
  (`GameAccountEraser`); (3) the auth half. A cut after (2) is finished by the next run, which finds nothing left in the game.
- **Deleted in the game:** the characters and what hangs from them (items, skills, shortcuts, affects, quests, friends in both directions,
  guild news they wrote, their place in a guild), the account's storage, the records of characters it deleted earlier.
- **Guild leadership:** the guild goes on with the best ranked of the other members (leaders first, then rank, then oldest character) as owner
  and rank 1; with nobody else the guild ends with its last member.
- **Items and yang:** each item and each character's yang leaves with one line in the movement log (reason `AccountDeleted`), as for a
  deleted character. The log keeps character ids and item ids only (no name), so it stays whole.
- **Deleted in auth:** codes, unsent email (by address), forgotten-password requests (by name or address). The account row is not removed but
  becomes a tombstone: user name `del-...`, email `...@erased.invalid`, a password nobody knows, unconfirmed, no language, no delete code,
  `DeletedAt` set. The name and the address are free again.
- **Kept on purpose, with no name:** the sanctions (kind, times, author, lifting; the free-text reasons become `(erased)`), what was done
  through the site (`account_events`, plus an `erased` line), the movement lines. They point at the tombstone's random id and say nothing about who.
- **Not erased, looked at again later:** an account with a ban, suspension or mute in force (deleting would free a person the server decided to
  keep out; a permanent one therefore stays for good, as a record), and an account with a staff character (its commands are in the GM log).
- **GM log:** the target of a command that names an erased character becomes `(erased)`.
- **Later:** the market (when it exists, the listings of the account are cancelled and returned first), the logins table of the owner's
  accesses (PR for S2-63: its rows are deleted with the others), anything new that points at a character: the test
  `EveryTableThatPointsAtACharacterOrAnAccount_HasBeenThoughtThroughAsync` fails until it is decided.
- **Limits:** a character online in the game at the moment of the erasure (it cannot log in after the request, so only a very late
  session) would have its next save refused and its session ended, as for a deleted character (ADR-003). The ids of erased characters are not
  reused on MySQL and PostgreSQL; SQLite (development) may reuse the last one.

- **Cancel and repeat:** a cancel is refused (`deletion-claimed`) once the erasure has taken the account, also when a run was cut half way (the claim is only released when the account is kept). A cancel followed by a new request starts the 30 days again. A limit is not worth it: while the request stands the account is closed to the game and its sessions are dropped, each step needs the password and counts against the caps of the account, and an owner who gives up and asks again loses nothing that staff would want to keep.
- **Staff logs:** the names of the characters are replaced in the target, the arguments and the detail of the GM command log and in the reason and detail of the management commands.

## Delivery in parts

1. **Reads and base:** internal server, credentials, limits per scope (the Site's much higher), `/status`, `/health`,
   `/characters/{id}`, `/accounts/{id}`, sanctions, `/players`, `/accounts/find-by-email`, `/gm-commands` (paged by instant and `id`),
   `/accounts/verify`.
2. **Commands:** signature, receipts, queue, the four types, limits.
3. **Player account** (this one, on top of 2): register, email, password, forgotten password, delete, characters of an account.
4. **Rankings, accesses, personal data** (S2-63, above).
5. **Hiding from the ranking** (design only): a yes or no of each account, off by default, kept by the auth server with the account (a column, like the language of
   the account), so it covers all its characters and goes when the account is deleted. The owner asks for it in the site (`PUT /accounts/mine/{id}/ranking`, credential `Site`),
   and in the game when its options window has the box, through the same service. The ranking reads it together with the bans. The page shows nothing in its place:
   the line is not there and the places close up, because a "hidden player" in third place would tell who it is; a guild keeps its line, without the leader's name.
5. **Movements** (S2-63, below).

## Alternatives

- **Redis as the channel:** no; whoever got there would command the game.
- **A separate management service with database access:** it would duplicate the rules and change the database without going through
  the tick and the queue.
- **gRPC:** one more dependency and one more format; the web client already speaks JSON over HTTP.
- **No signature (credential only):** a stolen credential would command the game; the signing key lives only in the Admin.

## Open

- Does an account waiting to be deleted enter the game during the 30 days? What is kept of a sanctioned account that is deleted?
- Does an account with an unconfirmed email enter the game?
