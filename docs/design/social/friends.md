# Friends on the wire (S2-61)

The messenger (friends list), as the client speaks it and as the server does it (S2-61, built). The packets have byte
tests (`ClientPacketTests`); the rules are in `FriendsManager`, the scenarios in `Game.Tests/Friends/FriendsTests.cs` and
`E2E/Friends/FriendsTests.cs`.

## Packets

Client to server (header 0x43, sub header after the header, trailing sequence byte):

| Sub | Class | Fields | Meaning |
|---|---|---|---|
| 0 | `MessengerAddByVid` | vid (u32) | the player clicked "add friend" on another player in view |
| 1 | `MessengerAddByName` | name (24 bytes) | the player typed a name |
| 2 | `MessengerRemove` | name (24 bytes) | the player removed a friend (the key is the friend's name) |

Server to client (header 0x4A, `size` is the whole packet, no sequence byte):

| Sub | Class | After the 4 bytes | Meaning |
|---|---|---|---|
| 0 | `MessengerList` | per friend: state (u8), length (u8), name | the whole list, sent when the player enters the game |
| 1 | `MessengerLogin` | length (u8), name | the friend came online |
| 2 | `MessengerLogout` | length (u8), name | the friend went offline |

The 4 bytes are `header (1) + size (2) + sub header (1)`. A name is a length byte and that many characters, **no
terminator**, at most 24. States are bits: 0 offline, 1 online (2, mobile, is not used). An empty list is the 4 bytes
alone (size 4). Sub header 3 of the original (an invitation) and 4 (mobile) are not sent: the invitation is a chat command
(below), and mobile is not part of the project.

## Flow

1. On entering the game the server sends one `MessengerList` with every friend and its state, and the chat command
   `setblockmode N` when the player blocks something (the options window shows it).
2. Add by name or by vid (a player in view): the server checks the rules below, tells the asker "request sent" and
   asks the other player with the chat command `messenger_auth <asker>`. The client shows its question and answers
   with the chat command `/messenger_auth y <asker>` or `/messenger_auth n <asker>`.
3. On `y` both lists get the friendship (two rows, one per side) and both clients get `MessengerLogin` (or
   `MessengerLogout` for a friend who is offline), which is how a client adds a name to its list. On `n` the asker is
   told it was refused. A request that is not answered in `RequestSeconds` ends with "did not answer" for the asker.
4. Remove: the client removes the name from its own list when it sends 0x43/2; the server removes the friend from
   that player's stored list. The other side keeps its row, as in the original, but from then on sees the remover
   offline, hears no login or logout of it and gets no online state at login: presence is shown only while both
   lists have each other. If the remover asks the other player again and that one still lists the remover, the missing
   row is written at once, no question is asked, both are told and presence works again. If the other one asks the
   remover, it is a normal request.
5. While the player is in the game, every login and logout of one of the friends sends `MessengerLogin` or
   `MessengerLogout`, also when the friend is on another core.
6. `/setblockmode N` keeps the mask with the character and echoes it. Only the friend-request bit (16) acts here.

## Rules (all server side)

- The name is at most 24 characters; it must be a player online (this core or another). Not oneself, not a player
  already on the list, not while the list is full (`Game:Friends:MaxFriends`).
- A request lives in the shared cache while it waits (`friends:req:<asker>:<target>`): an answer consumes it, so one that
  comes after the request expired, or was withdrawn because the asker left, changes nothing.
- The pace of requests per minute is counted by character in the shared cache, not by session or core.
- A character that exists but is offline gets the same answers as an online one that does not reply ("request sent",
  later "did not answer"); only a name that belongs to no character is said so.
- An asker who was not answered cannot reach the same player again for `RepeatSeconds` (shown as sent, delivered to
  nobody); an answer lifts it. A few accounts cannot keep one player's waiting places full.
- One pending request per pair: a second one to the same player while the first waits is refused with a text.
- `RequestsPerMinute` limits every request a player sends, whatever follows; `MaxPendingPerTarget` limits how many
  wait on one player. A request that goes over is dropped without a word to the other player.
- A player who blocks friend requests, whose list is full or who has too many pending is never questioned, and the
  asker gets the same "request sent" and later the same "did not answer": the answer does not reveal the block.
- The friendship is kept by character id, so it survives a rename (the list shows the current name) and is erased
  with the character (cascade), on both sides.
- Who is online: the shared cache key `friends:online:<name>` (renewed while the player plays, deleted on exit) and
  the channel `friends` between cores. The tick never queries either: the list is read while the player loads.
- **Before the list is read**, what is asked by or of that player on the same process waits for it. A read that fails (the database or the cache) is not an
  empty list: asks, answers and removals by or of that player answer "try again in a moment". It is read again after 10, 20, 40 and then 55 s, plus
  up to 4.9 s of the character's own. A member of the staff who watches unseen is answered for as one who is offline. A request to a player on another
  process whose list is not read gets "request sent" and then "try again in a moment"; nothing of it stays, so asking again works. Our choice, no public
  source.
- Whispers do not depend on the list. The key of who is online also tells them whether a name is on another process ([whispers.md](whispers.md)); it is written
  again if the cache lost it.
