# Changes to the management API

What a website or a backoffice has to change when it updates the server, newest first. The API itself is in
[ADR-007](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/decisions/ADR-007-management-api.md). Only what stops an existing client from working is here: new
routes and new fields are not, so a client should ignore the fields it does not know.

**A PR that breaks a route adds its own entry at the top:** the route, what a client must send or expect now, and the PR.

## The history routes are asked by POST (PR 619)

| | |
|---|---|
| Routes | `.../item-movements`, `.../yang-movements`, `/items/{id}/movements`, `/guilds/{id}/money-moves`, credential `Read`, game process |
| Before | `GET`, with `staff`, `reason`, `before-id`, `from`, `to` and `max` in the address |
| Now | `POST` with `{"staff": "...", "reason": "...", "beforeId": ..., "from": "...", "to": "...", "max": ...}`; only the first two are required, and an unknown name is refused (400) |
| Also expect | 429 with `Retry-After` past the ceilings; 503 when the reads cannot be counted or their log line would not be written |

## The health answer says how old the oldest unsaved change is (PR 105)

Nothing breaks: `GET /health` of the game has a new last field, `WriteQueueOldestSeconds` (a number, `0` when nothing waits), next to `WriteQueueLength`.
A client that does not know it ignores it. It is the number to alert on: a queue that is long but young is a burst, one that is old is a database that
does not keep up (see `Configuration/write-behind.md`).

## The owner's personal data asks for the password (PR 76)

| | |
|---|---|
| Route | `/accounts/mine/{id}/personal-data`, credential `Site`, auth process |
| Before | `GET`, and the data was the answer |
| Now | `POST` with `{"password": "...", "playerAddress": "..."}`. The data is in `data` of `{"result": "ok", "data": {...}}` |
| Also expect | `{"result": "wrong-password"}` and `{"result": "too-many-attempts"}` (10 an hour for an account), both with status 200; 404 `account-not-found`; 429 when too many passwords are being checked |

The credential of the site alone no longer reads an email. If the site has a second step at the sign-in, it asks for that code itself before the call.

## The staff's reading of an email says who and why (PR 55)

| | |
|---|---|
| Route | `/accounts/{id}/personal-data`, credential `Read`, auth process |
| Before | `GET` without a body, in the first version of the PR; it was never in a release |
| Now | `POST` with `{"staff": "...", "reason": "..."}`, both required, cut to 64 and 200 characters and written to the server's log. The answer is still `{"email": "..."}` |
| Also expect | 400 without a name or a reason; 429 above 60 an hour or 300 a day for the whole credential, or 10 an hour for an account |

## A guild of the ranking may come without a leader (PR 51)

| | |
|---|---|
| Route | `GET /rankings/guilds`, credential `Site`, game process |
| Now | `leader` is `null` when the account of the leader is banned. Before, it was always a name |

Characters of banned accounts are no longer in `GET /rankings/level`.
