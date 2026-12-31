# Auth Settings

The [`Hosting`](common.md#hosting) settings also apply, among them `Hosting:MaxConnectionsPerIp` (connections per IP, counted by this server alone) and the login failure limits (`Hosting:MaxLoginFailuresPerIp` and the others, counted by the auth and the game servers together).

## Account service (calls from the game)

Section: `Auth`

The game asks the auth server whether a delete code is right: `POST /internal/delete-code/check` with `{"accountId", "code"}` in the body and the credential as `Authorization: Bearer <credential>`. The answer is `{"match": true|false}` and nothing else; a wrong code, an unknown account and too many attempts (5 wrong codes per account in 15 minutes) give the same `false`. The answer carries no account data.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Credential`|`string`||outside Development|a random value of 32 or more characters|The same value as in the game server. Compared in constant time. Without it, outside Development, the endpoint is not mapped and the start logs a warning. Without `CodeKey`, the key of the stored one-time codes of the site accounts is derived from it|
|`CredentialFile`|`string`||`false`|`/run/secrets/pallasite-auth-credential`|Path of a file that holds it; used instead of `Credential` when set|
|`CodeKey`|`string`||`false`|a random value of 32 or more characters|Keys the stored one-time codes (email confirmation, password recovery). Give it to the login server only. From 32 to 256 printable characters. Without it, the key is derived from `Credential`; with neither, the codes are stored without a key and the start logs a warning outside Development. It is read at the start: a new one needs a restart of the login server. Changing it ends the codes that are waiting (whoever had one asks again); two login servers on one database need the same one|
|`CodeKeyFile`|`string`||`false`|`/run/secrets/pallasite-auth-code-key`|Path of a file that holds it; used instead of `CodeKey` when set|

This HTTP port is not for players: it listens on `localhost:5000` by default (the Docker image listens on `5000` inside its network; do not publish it). In Development, without a credential, the endpoint answers without one, but only to requests from this machine (loopback); any other address gets 401. The health endpoints (`/health`, `/alive`) exist only in Development and say `Healthy` or not, nothing more.

## Words of a refused login

The login failure packet (header `0x07`) carries a word of at most 8 letters. A word that says something of the account is sent
only to whoever proved the password. The auth server answers and leaves the connection to the client; the game server sends
the word and closes.

|Word|Server|When|
|---|---|---|
|`WRONGPWD`|auth|wrong password, or no account of that name|
|`BLOCK`|auth|too many failed logins (no reason given), or, after the right password, a sanction in force|
|`NOMAIL`|auth|after the right password: the email of the account is not confirmed|
|`DELETE`|auth|after the right password: the account waits to be deleted|
|`ALREADY`|auth|the account is in the game and its session did not end in time, or another login took it|
|`FULL`|auth, game|too many password checks wait, or the channel is full|
|`VERSION`|auth|a client older than `Hosting:MinClientVersion`|
|`BLOCK`|game|a sanction in force|
|`RETRY`|game|the sanctions could not be read, or the session ended while the player entered: log in again|
|`ENDING`|game|the account's old session did not end in time|
|`NOMAP`|game|no map of this core holds the character's position (sent at the entry into the game)|

A bad, used, late or foreign login token gets no word: the game server only closes.

### What the classic client shows

- `BLOCK` and `FULL` have texts of their own: a banned account, and too many players.
- `NOMAIL`, `DELETE`, `RETRY` and `ENDING` are unknown to it: it shows its general "unknown reason" text with the word after
  it, so the player and the support see the word. A client with a text for each can say it properly.
- `NOMAP` comes during the entry into the game, where the classic client does not read this packet: the player is put back at
  the login screen without a text, as before the word was sent. A client that reads it there can say why.

## Sanctions (suspend, ban, mute)

The sanctions of accounts live in the auth database (`account_sanctions`, never deleted: lifting one fills who and when).
The game server never opens that database: it asks the auth server over HTTP, with the same `Credential` as the delete code
check (`/internal/sanctions/...`). In the single process it is the same service, called directly.

- **Login:** a suspension or ban in force answers with the blocked-account code, after the password was right; the reason is never sent.
- **Door of the game:** `TokenLogin` asks again, so a token issued before the sanction, the one of a warp between cores and a login that raced the sanction do not enter. If the auth server does not answer, the entry is refused (the token is kept for a new try).
- **Open sessions:** the sanction is written first and only then is the account dropped on every core. A core that lost the message checks its sessions every 5 minutes (one call, outside the tick). If the auth server does not answer, the sessions stay as they are and the next pass tries again.
- **Mute:** holds for the chat line, the shout and the whisper. If the auth server does not answer, the last mute known stays (none if there was never one) and the next read waits 10 seconds.
- **Who may sanction whom:** the permissions are in the game's database, so the rule (not your own account, nor one with the same permissions or more than yours) is in the game's `RankedSanctions`, which the commands use. Rank: Operator 2, any other group 1, none 0. The auth server trusts the game's credential and does not repeat it.

## GM command log

`gm_command_log` is in the game database, written outside the tick by a queue of its own (a failing database logs a warning and the game goes on). Commands every player may use are not recorded. `GmCommandLog:RetentionDays` (default `0`, keep everything) removes older lines once a day when set.

A line also says what the command changed, in its `detail` (255 characters; the management API returns it in `/gm-commands`): the state of an event before and after, how far the quiz prize got, the sanction given or lifted, the hold on a market account before and after, and the yang, levels and items given, set or destroyed. For a refused or failed command it says why. The values after a command are those the server held in memory when it ended, whose write to the database may still be queued. The detail names accounts by their id.
