# Friends on the wire (S2-61)

The messenger (friends list) as the client speaks it. The packets exist and have byte tests (`ClientPacketTests`);
until the feature is built the three client packets of it get one "not available yet" text
(`FriendsNotAvailableHandler`). Take them out of that class when you add the real handler.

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
alone (size 4). Sub header 3 of the original (an invitation) and 4 (mobile) are not sent: the client has no
handler for the invitation, and mobile is not part of the project.

## Flow

1. On entering the game the server sends one `MessengerList` with every friend and its state.
2. Add by name or by vid: the server looks the player up, checks the rules below and, on success, tells the client
   with `MessengerLogin` (friend online) or `MessengerLogout` (friend offline). The client adds the name to its
   list when it sees either one. On failure it sends a chat line (the original has no wire answer for it).
3. Remove: the client removes the name from its own list when it sends 0x43/2; the server removes it from the
   stored list and tells nothing back.
4. While the player is in the game, every login and logout of one of his friends sends `MessengerLogin` or
   `MessengerLogout` to him, across channels when the server has them.
5. The client has no invitation window, so adding is one-sided and immediate; a design with confirmation needs a
   new packet and a client change, which this document does not plan.

## Limits the server must enforce

- Names are read as 24 bytes; the server uses up to 24 characters (the character name limit is 24) and rejects
  anything that is not an existing character.
- A maximum number of friends per player (the wire allows far more: about 150 in one list packet before the buffer
  of 4096 bytes). Choose a number and tell the client's window can hold it; the original does not state one on the
  wire.
- Not oneself, not twice, not a game master hiding as a normal player.
- The vid must be a player in view of the sender (same map, near), like every packet that names a vid.
- A packet rate limit applies as for all packets (S2-35); adding is not free for the server (a database write
  through the write-behind queue, never in the tick).
- Persistence: the list belongs to the account's character; loading it is part of entering the game, not of the
  tick (ADR-001).
