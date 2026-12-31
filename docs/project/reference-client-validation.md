# Validation against the reference client

Packets and their sizes, for the checks that still need a capture of a real client (S0-02, S2-36) and for the byte tests
(S0-09). First written on 19 Dec 2026, cut down on 26 Dec 2026. The rules of the game that stood here are out of date and
now live in [classic-parity.md](classic-parity.md).

## Open checks

| Packet | What to confirm with a capture | State |
|---|---|---|
| Attack CG 0x02 | 8 bytes (type, victim VID, check) or the 48 bytes we read | open (S0-02, S2-36); a client that sends 8 loses the stream |
| AttackBroadcast GC 0xDC | the original client does not know this header | open (S0-02, S2-36); see the option below |
| HackCheck CG 0x69 | a text of 256 bytes; we declare 255 | open (S0-02) |
| Encryption | whether the client starts a key exchange of its own | open (S0-02; see ADR-002 and ADR-005) |
| SetItem / UpdateItem sockets of jewellery | socket 0 = places filled, 1 = places open, 2 = seconds left of the newest ore (`docs/design/items/ore-in-jewellery.md`) | open |

### AttackBroadcast until the capture (built, S2-36)

- The option `Game:Battle:AttackBroadcast` has `All` (the default until the capture), `NewerClients` and `Off`.
- `NewerClients` sends it only to a connection that has sent a packet with a header from 0xE0 to 0xEF. A client that wants
  it before opening any window can send one request of the party finder.
- Tests: `AttackBroadcastModeTests` covers the three values (`HeadlessClient.AnnounceNewerClientAsync` announces the bot);
  `AttackAllocationTests` and `CombatTickTests` keep `All`.
- When the capture shows that the original client must not get 0xDC, the default becomes `NewerClients`.

## Expected sizes

With the header, server to client unless the client sends it: PartyInvite 5, PartyInviteRequest 5, PartyInviteAnswer 6,
PartyLeave 5, PartyAdd 30, PartyUpdate 21, PartyRemove 5, PartyLink/Unlink 9, PartyParameter 2, Pvp 10, ItemDestroy 4,
FlyTargeting 13, HackCheck 257, Shoot 2, TargetInfoLoad 5, AffectAdd 22, AffectRemove 6, CharacterUpdate 41,
CharacterInfo 56, SpawnCharacter 43, SetTarget 14, ShopItem 47 (ShopOpen with 40 items: 1888), TokenLogin 52, Version 67,
Handshake 13, Phase 2, GuildInvite 6, GuildInviteResponse 7. Packets the client sends carry one more byte, the sequence.

`src/Tests/Core.Tests/OriginalPacketSizeTests.cs` checks these sizes (S0-09). HackCheck, ShopItem, Attack and
AttackBroadcast are not in it.

Ids: PartyInviteRequest, PartyInvite, PartyInviteAnswer and GuildInvite carry a VID; PartyLeave, PartyAdd, PartyUpdate and
PartyRemove a PID; PartyLink/Unlink both.
