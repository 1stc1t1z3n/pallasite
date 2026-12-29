# Client packets (S2-18)

Every packet the original client sends to the game server, what the server does with it, and what is left to
confirm against a capture of the real client. The layouts follow the client's packets, field by field, with no padding;
nothing here is copied from the client or from any other server.

## Reading the table

- **Handled**: a handler does the work.
- **Read, one text**: the packet is read to its end and the player gets one chat line in his language
  ("... is not available yet", `Texts`, Portuguese and English). The feature has its own document (see below).
- **Read, nothing**: the packet is read to its end and ignored. The connection stays.
- **Skipped by size**: not a game packet; `OriginalClientPackets` gives its size, the reader skips it, the
  connection stays (SEC-04).
- **Closes the connection**: the header is unknown. The reader cannot find the next header, so it ends the
  connection, as the original does. These are packets the client never sends in a game session.

A system of the core that arrives takes its packets out of `NotAvailableYetHandlers.cs` (`MallNotAvailableHandler`, `PrivateShopNotAvailableHandler`, `IgnoredClientPacketsHandler`) and gets its own
handler: the packet manager picks the last handler it finds for a packet, so a packet must not have two. A feature of
[ADR-008](../plan/ADR-008-features-as-modules.md) leaves them there: they are placeholders (`[PlaceholderHandler]`), and
its own handler takes over while it is on.

## Wire rules of the client

- The client appends one sequence byte (a zero) to almost every packet. Our packet classes say it with
  `Sequence = true`, and the reader consumes it. A few packets go without it (the guild mark connection, the
  symbol upload, the dragon soul refine): `Sequence = false`.
- An item position is 3 bytes: a window byte and a 16-bit cell (`WindowType` + `ushort`).
- Names are fixed-size byte arrays: the bytes after the name are zero, and the last byte is always zero.
- Variable-size packets: the symbol upload has a 16-bit size (the whole packet). The private shop build has no size:
  a count byte says how many 17-byte items follow. The server packets of the friend list and of the shop search
  carry a 16-bit size that counts the whole packet.
- The size of the packets is capped by `NetworkingConstants.BufferSize`. A count or size that does not fit ends
  the connection; a count that fits but is above the original's limit (40 shop items) is read and refused by the
  handler.

## Table

| Dec | Hex | Client packet | Our packet | Today | Notes |
|---|---|---|---|---|---|
| 1 | 0x01 | login | - | Skipped by size | Login of the original auth protocol; the auth server defines 0x6D and 0x6F. |
| 2 | 0x02 | attack | Attack | Handled |  |
| 3 | 0x03 | chat | ChatIncoming | Handled | A line of the kind talk that starts with `/` is a command; the case of its name does not matter. |
| 4 | 0x04 | player create | CreateCharacter | Handled |  |
| 5 | 0x05 | player destroy | DeleteCharacter | Handled |  |
| 6 | 0x06 | player select | SelectCharacter | Handled |  |
| 7 | 0x07 | character move | CharacterMove | Handled |  |
| 8 | 0x08 | sync position | SyncPosition | Handled |  |
| 9 | 0x09 | direct enter | - | Closes the connection | No caller in the client: the function that builds it is never used (the character is chosen with 0x06). |
| 10 | 0x0A | entergame | EnterGame | Handled |  |
| 11 | 0x0B | item use | ItemUse | Handled |  |
| 12 | 0x0C | item drop | ItemDropMoney | Read, nothing | feature not built yet |
| 13 | 0x0D | item move | ItemMove | Handled |  |
| 15 | 0x0F | item pickup | ItemPickup | Handled |  |
| 16 | 0x10 | quickslot add | QuickBarAdd | Handled |  |
| 17 | 0x11 | quickslot del | QuickBarRemove | Handled |  |
| 18 | 0x12 | quickslot swap | QuickBarSwap | Handled |  |
| 19 | 0x13 | whisper | WhisperIncoming | Handled | The line arrives as GC 0x22 with type 0, or 5 when the sender is staff. |
| 20 | 0x14 | item drop2 | ItemDrop | Handled |  |
| 21 | 0x15 | item destroy | ItemDestroy | Handled |  |
| 26 | 0x1A | on click | ClickNpc | Handled |  |
| 27 | 0x1B | exchange | ExchangeRequest | Handled |  |
| 28 | 0x1C | character position | CharacterPosition | Read, nothing | the client says that the figure sat down or stood up |
| 29 | 0x1D | script answer | QuestAnswer | Handled |  |
| 30 | 0x1E | quest input string | QuestInputString | Handled |  |
| 31 | 0x1F | quest confirm | QuestConfirmAnswer | Read, nothing | feature not built yet |
| 41 | 0x29 | pvp | - | Closes the connection | Nothing in the client sends it. |
| 50 | 0x32 | shop | ShopBuy (sub 0x01), ShopClose (sub 0x00), ShopSell (sub 0x03), ShopSellOne (sub 0x02) | Handled | sub header 0x02 read, nothing: the client sells with 0x03 |
| 51 | 0x33 | fly targeting | FlyTargeting | Handled |  |
| 52 | 0x34 | use skill | PlayerUseSkill | Handled |  |
| 53 | 0x35 | add fly targeting | AddFlyTargeting | Handled |  |
| 54 | 0x36 | shoot | Shoot | Handled |  |
| 55 | 0x37 | myshop | MyShopBuild | Handled: opens a private shop (`docs/design/private-shops.md`) | - |
| 60 | 0x3C | item use to item | ItemUseToItem | Handled |  |
| 59 | 0x3B | target info load | TargetInfoLoad | Handled | the client asks what the chosen monster can drop |
| 61 | 0x3D | target | TargetChange | Handled | Vid 0 lets the target go: answered with an empty `SetTarget` (vid 0, 0 %), and with nothing when there was no target. |
| 65 | 0x41 | warp | WarpRequest | Read, nothing | feature not built yet |
| 66 | 0x42 | script button | ScriptButton | Handled |  |
| 67 | 0x43 | messenger | MessengerAddByName (sub 0x01), MessengerAddByVid (sub 0x00), MessengerRemove (sub 0x02) | Handled (S2-61) | The friends list, see [friends.md](friends.md) |
| 69 | 0x45 | mall checkout | MallCheckout | Read, one text | "not available yet" (PT/EN) |
| 70 | 0x46 | safebox checkin | SafeboxCheckin | Handled (S2-60) | `StorageHandlers`: a check-in |
| 71 | 0x47 | safebox checkout | SafeboxCheckout | Handled (S2-60) | `StorageHandlers`: a check-out |
| 72 | 0x48 | party invite | PartyInviteRequest | Handled |  |
| 73 | 0x49 | party invite answer | PartyInviteAnswer | Handled |  |
| 74 | 0x4A | party remove | PartyLeave | Handled |  |
| 75 | 0x4B | party set state | PartySetState | Handled | the role of a member; [party-roles.md](party-roles.md) |
| 76 | 0x4C | party use skill | PartyUseSkill | Handled | skill 2 calls a member; skill 1 (the healing) is not built, on purpose; [party-roles.md](party-roles.md) |
| 77 | 0x4D | safebox item move | SafeboxItemMove | Handled (S2-60) | `StorageHandlers`: a move inside the storage |
| 78 | 0x4E | party parameter | PartyParameterIn | Handled |  |
| 80 | 0x50 | guild | GuildChangeMemberGrade (sub 0x08), GuildChargeGsp (sub 0x0C), GuildDepositMoney (sub 0x0D), GuildExperienceInvestPacket (sub 0x04), GuildInviteIncoming (sub 0x00), GuildInviteResponse (sub 0x0B), GuildMemberMakeLeaderPacket (sub 0x0A), GuildNewsAddPacket (sub 0x05), GuildNewsDelete (sub 0x06), GuildRankChangePacket (sub 0x03), GuildRefreshComments (sub 0x07), GuildRemoveMemberRequest (sub 0x01), GuildRenameRank (sub 0x02), GuildUseSkill (sub 0x09), GuildWithdrawMoney (sub 0x0E) | Handled | sub header 0x01 expels a member and 0x08 changes a rank; 0x0D, 0x0E read, nothing; 0x09 casts a guild skill and 0x0C refills the spirit |
| 81 | 0x51 | answer make guild | GuildCreateAnswer | Handled | the name typed in the window the guild manager opened (GC 82); [guilds.md](guilds.md) |
| 82 | 0x52 | fishing | FishingAction | Handled | `FishingHandler`: a cast, the pull, or the end of a line; answered with GC 89 (`FishingNotice`); [fishing.md](fishing.md) |
| 83 | 0x53 | give item | ItemGive | Handled |  |
| 90 | 0x5A | empire | Empire | Handled |  |
| 96 | 0x60 | refine | RefineRequest | Handled |  |
| 100 | 0x64 | mark login | MarkLogin | Handled | Guild mark connection (not the game phase). |
| 101 | 0x65 | mark crclist | MarkSheetRequest | Handled | Guild mark connection: the blocks of a sheet that changed. |
| 102 | 0x66 | mark upload | MarkUpload | Handled | Guild mark connection. |
| 103 | 0x67 | crc report | - | Closes the connection | The function that builds it is never called. |
| 104 | 0x68 | mark idxlist | MarkIndexRequest | Handled | Guild mark connection: which guild has which mark. |
| 105 | 0x69 | hack | HackCheck | Read, nothing |  |
| 106 | 0x6A | change name | ChangeNameRequest | Read, nothing | feature not built yet |
| 107 | 0x6B | sms | - | Closes the connection | Mobile message of the original; the messenger window sends the chat command /mobile instead. |
| 108 | 0x6C | china matrix card | - | Closes the connection | Matrix card of a foreign login, only after a server request we never make. |
| 109 | 0x6D | login2 | TokenLogin | Handled |  |
| 110 | 0x6E | dungeon | - | Closes the connection | Nothing in the client sends it (the dungeon packets flow server to client). |
| 111 | 0x6F | login3 | LoginRequest | Skipped by size | Auth server login. |
| 112 | 0x70 | guild symbol upload | GuildSymbolUpload | Handled | Guild mark connection; read and ignored on the connection of the game. |
| 113 | 0x71 | guild symbol crc | GuildSymbolRequest | Handled | Guild mark connection: the symbol, when the one the client has is another. |
| 114 | 0x72 | script select item | ScriptSelectItem | Handled | The bag place picked in a quest dialogue (`[SELECT_ITEM]`). |
| 115 | 0x73 | login4 | - | Closes the connection | Foreign login variant; no sender in the client. |
| 116 | 0x74 | login5 openid | - | Skipped by size | OpenID login, 51 bytes. |
| 201 | 0xC9 | runup matrix answer | - | Skipped by size | Matrix card of a foreign login, 7 bytes. See "Packets the client says about itself". |
| 202 | 0xCA | newcibn passpod answer | - | Skipped by size | Pass-pod answer of a foreign login, 11 bytes. |
| 203 | 0xCB | hs ack | - | Skipped by size | Answer to a HackShield request, 403 bytes, no sequence byte. |
| 204 | 0xCC | xtrap ack | - | Skipped by size | Answer to an XTrap request, 129 bytes, no sequence byte. |
| 205 | 0xCD | dragon soul refine | DragonSoulRefineRequest | Read, nothing | feature not built yet |
| 206 | 0xCE | state checker | StateCheckPacket | Handled |  |
| 211 | 0xD3 | sash | SashRequest | Handled | the window of the sashes: opens, places and ends |
| 216 | 0xD8 | private shop search | PrivateShopSearch | Read, one text | "not available yet" (PT/EN) |
| 217 | 0xD9 | private shop search close | PrivateShopSearchClose | Read, nothing | nothing to close |
| 218 | 0xDA | private shop search buy item | PrivateShopSearchBuy | Read, one text | "not available yet" (PT/EN) |
| 241 | 0xF1 | client version2 | Version | Handled |  |
| 251 | 0xFB | key agreement | - | Skipped by size | Key agreement of the original handshake (the cipher negotiation of ADR-005 replaces it). |
| 252 | 0xFC | time sync | - | Skipped by size | Time sync of the original handshake. |
| 253 | 0xFD | client version | - | Skipped by size | Client version of the original handshake (0xF1 is the one read). |
| 254 | 0xFE | pong | Pong | Handled |  |
| 255 | 0xFF | handshake | - | Closes the connection |  |

The header 0x40 (text) was in an earlier note of `OriginalClientPackets`; the client has no packet with it, so it
closes the connection like any unknown header.

## Packets the client says about itself (S2-21)

Headers 116 (0x74) and 201 to 204 (0xC9 to 0xCC) are the answers of the client's anti-cheat (203, 204) and of foreign logins (116, 201, 202). There is no
packet 200 in the client: 0xC8 stays an unknown header.

| Header | What it claims | Size read |
|---|---|---|
| 116 / 0x74 | An OpenID login key and the cipher key | 51 |
| 201 / 0xC9 | The answer of a matrix card (4 characters) | 7 |
| 202 / 0xCA | The answer of a pass-pod (8 characters) | 11 |
| 203 / 0xCB | The answer of a HackShield check (400 bytes and a length) | 403 |
| 204 / 0xCC | The answer of an XTrap check (128 bytes) | 129 |

Decision for every one of them: **read, count, drop** (our choice). The client only answers a question the server asks first, and this
server never asks. Anything such a packet says is written by the client, so a changed client can write it as well as
the real one: it proves nothing about the player. What holds is the server's own checks (movement, range, rate,
cooldowns, quantities), which do not depend on these packets. So:

- the reader skips each one by its size (`OriginalClientPackets`), so the next header is found and a normal client stays
  connected;
- each one counts in the limits of the connection and of its header like any other packet, so a flood of them is
  dropped and, kept up, closes the connection;
- the content is never read, never logged and never a reason to punish anybody. The only line the reader writes is a debug line
  with the header and the size (the limiter's lines may name the header, never the content).

The sizes follow the client's structs: login5 is 1 + 33 + 16 and a sequence byte; the matrix and pass-pod answers are
a header, the text with its end byte and a sequence byte. The sizes and the missing sequence byte of 0xCB and 0xCC (HackShield and XTrap) have no public source. A size that disagrees with a real client would show as a closed connection (an unknown header after the skip); the
checklist of a capture session (S0-02) is the place to confirm 0xCB and 0xCC, which a client sends only after a request.

## What each packet means (new in S2-18)

| Packet | Fields after the header (sequence byte after them unless noted) |
|---|---|
| `ItemDropMoney` 0x0C | window, cell, yang (u32), cheque (u32) |
| `QuestConfirmAnswer` 0x1F | answer (u8), request pid (u32) |
| `ShopSellOne` 0x32/2 | slot (u8): sells the whole stack. `ShopSell` (0x32/3) has a count |
| `WarpRequest` 0x41 | none |
| `MallCheckout` 0x45, `SafeboxCheckin` 0x46, `SafeboxCheckout` 0x47 | storage slot (u8), window, cell |
| `PartySetState` 0x4B | vid (u32), state (u8), flag (u8) |
| `PartyUseSkill` 0x4C | skill index (u8), target vid (u32) |
| `SafeboxItemMove` 0x4D | from (window, cell), to (window, cell), count (u8): the layout of `ItemMove` |
| `GuildCreateAnswer` 0x51 | name, 13 bytes |
| `FishingAction` 0x52 | rotation (u8, in steps of 5 degrees) |
| `ChangeNameRequest` 0x6A | character slot (u8), name, 25 bytes |
| `ScriptSelectItem` 0x72 | selection (u32) |
| `MessengerAddByVid` 0x43/0, `MessengerAddByName` 0x43/1, `MessengerRemove` 0x43/2 | vid (u32), or name (24 bytes) |
| `MyShopBuild` 0x37 | sign (33 bytes), count (u8), days (u8), then count x 17 bytes (`MyShopItem`) |
| `PrivateShopSearch` 0xD8, `PrivateShopSearchClose` 0xD9, `PrivateShopSearchBuy` 0xDA | see [private-shops.md](private-shops.md) |
| `DragonSoulRefineRequest` 0xCD (no sequence) | sub type (u8), 15 x (window, cell) |
| `GuildSymbolUpload` 0x70 (no sequence) | size (u16, whole packet), guild id (u32), image bytes |
| `GuildRemoveMemberRequest` 0x50/1, `GuildChangeMemberGrade` 0x50/8, `GuildUseSkill` 0x50/9, `GuildChargeGsp` 0x50/12, `GuildDepositMoney` 0x50/13, `GuildWithdrawMoney` 0x50/14 | pid (u32) [+ grade u8]; skill id and target vid (u32 each); points of spirit (0x0C) or money (u32) |

Each class names the matching original packet (TPacketCG... or TPacketGC..., with its number) and its layout in words in its XML comment, and `ClientPacketTests` checks its bytes one by one.

## What the client shows only when the server says it

Small answers of the server, each in a packet the original client knows. A test checks the bytes of each (`OriginalPacketSizeTests`), and `E2E/SmallAnswersTests` the
moment and who gets it.

| What | Packet | Fields | To |
|---|---|---|---|
| A level gained by experience | `CharacterPointChange` 0x11, two of them for each level | vid; type 25 (quarters), amount 0, value 0; then type 1 (level), amount 1, value the new level | him and those near |
| A quarter of a level | `CharacterPointChange` 0x11, one for each quarter | vid; type 25, amount 1, value 1, 2 or 3 | him and those near |
| A level given (staff) | `CharacterPointChange` 0x11 | vid; type 1, amount the levels given, value the new level | him |
| Yang picked up, or straight to the purse | `CharacterPointChange` 0x11 | vid; type 11 (yang), amount what was gained, value the new total | who gained it |
| A target let go | `SetTarget` 0x3F | vid 0, 0 % | who let it go |
| Life given back at once | `SpecialEffect` 0x72 | effect 1 (red), vid | him and those near |
| Spirit given back at once | `SpecialEffect` 0x72 | effect 2 (blue), vid | him and those near |
| What a player wears, asked by staff | `ViewEquip` 0x63 (`TPacketGCViewEquip`), 1221 bytes | vid (u32), then 32 places of 38 bytes in the order of `EquipmentSlot`: item (u32), count (u8), 3 sockets (i32), 7 bonuses (type u8, value i16); every byte of an empty place is zero | who typed `/view_equip <name or vid>`; the player is not told |
| The marks of the big map | `NpcPositionList` 0x73 (`TPacketGCNPCPosition`) | size (u16, the whole packet), number of entries (u16), then 34 bytes each: type (u8: 1 an NPC, 3 a portal to another map, 9 a portal inside the map), name (25 bytes, the last one zero), x, y (i32, centimetres from the corner of the map) | who enters a map, before the game phase |
| A horse fed while it is called | `SpecialEffect` 0x72 | effect 1 (red), the vid of the horse | those near the horse, its owner too |

A potion that heals over time has no glow. A speed potion has none either: its look is the lasting mark of its affect, in the affects of the character, which
those who come later get as well.

The marks are the single NPCs and the open portals of the map's spawn files that stand after its first tick, built once. A map without any sends nothing, and a copy
of a map has none. The group lines, the closed portals and an NPC without a name for the players are left out. Our choice: a portal carries the name of the place it
leads to, in the player's language (`Texts/Places.cs`; "Portal" for a place without a name there), and a name longer than 24 letters is cut on a whole letter.
28 Dec 2026, the coordinator's decision: the portals are named after the place they lead to, on by default; no rule or number changes, only a name is shown; no
public source, our choice.

## Packets only a newer client knows

The original client has no struct for the packets below, so one that does not know them must never meet them. They are listed here, in one place, and
`NewerClientPacketsDocTests` fails when a packet of the headers 0xE0 to 0xEF is missing from the table, a (header, direction) is used twice, a class or
size in the table is not the code's, or a header is used inside a reserved range.

**Rules of every feature that adds packets** (the party finder first, then the market's `docs/design/player-market.md`):
- Headers 0xE0 to 0xEF: the original client uses none of them, in either direction. 0xE0 to 0xE4 are the market's (0xE5 to 0xE7 reserved for it), 0xE8 to 0xEC are the party finder's, 0xED is the quest panel's (`QuestStepsAsk` and `QuestSteps`), 0xEE is the page of the quest window (`QuestPage`), 0xEF is the frame of the notices (`Notice`) (a test of `docs/qa/security-e2e-matrix.md` uses 0xF0 as a header the server does not know).
- **The server sends them only on a connection that already sent one of them.** That is how a client says it knows them: it sends a request first. The original client never does, so it never gets one. The only thing sent without a question is the end of an ask (party finder).
- The handlers are always registered. With the feature off they answer "closed" (a `Reply` with the code 100), because an unknown header would close the connection.
- A request that is not valid counts on the abuse counter of the connection, as a dropped packet does; a refusal by the rules does not.
- Sizes: a 16-bit `size` is the whole packet; client packets end with the sequence byte, which the size counts. None is above 4,096 bytes.

<!-- newer-packets:start -->
| Header | Direction | Packet | Size in bytes | Sent when | How a client says it knows it | Feature off |
|---|---|---|---|---|---|---|
| 0xE0 | client to server | MarketAct | 18 | The window acts: sell, withdraw, buy, collect the things, collect the yang | It is the request | Reply `MarketReply` "closed" (code 100) |
| 0xE1 | client to server | MarketQuote | 10 | The window asks what buying a listing would do, behind its own confirmation | It is the request | Reply `MarketReply` "closed" (code 100) |
| 0xE2 | client to server | MarketSearch | 46 | The window searches (a page of 25, at most 100 results) | It is the request | Reply `MarketReply` "closed" (code 100) |
| 0xE3 | client to server | MarketOwn | 7 | The window asks its own listings, its box or its sales | It is the request | Reply `MarketReply` "closed" (code 100) |
| 0xE4 | client to server | MarketOpen | 6 | The window opens: the counts and limits | It is the request | Reply `MarketReply` "closed" (code 100) |
| 0xE0 | server to client | MarketReply | 12 | The one answer of every request, with a code | Sent any of the five | Reply `MarketReply` "closed" (code 100) |
| 0xE1 | server to client | MarketQuoteResult | 24 | The answer to a quote | Sent a MarketQuote | Reply `MarketReply` "closed" (code 100) |
| 0xE2 | server to client | MarketPage | 12 + 84 each, 25 a page | The answer to a search or to the own lists | Sent a MarketSearch or a MarketOwn | Reply `MarketReply` "closed" (code 100) |
| 0xE3 | server to client | MarketStatus | 33 | The answer to "open", and after an act that worked | Sent a MarketOpen or a MarketAct | Reply `MarketReply` "closed" (code 100) |
| 0xE5 to 0xE7 | reserved | - | - | - | - | Reserved for the market: no packet yet. |
| 0xE8 | client to server | PartyFinderGet | 10 | The window asks: open, parties, drops, my party | It is the request | Answers `Reply` "closed" |
| 0xE9 | client to server | PartyFinderAct | 13 | The window acts: list, stop, ask, withdraw, accept, refuse, hide name, show name | It is the request | Answers `Reply` "closed" |
| 0xE8 | server to client | PartyFinderReply | 12 | The answer to an act, or to a request that was refused; request 0 when an ask of the player ended | Sent a Get or an Act | Code 100 |
| 0xE9 | server to client | PartyFinderTargets | 9 + 61 each, 60 a packet | The answer to "open" | Sent a Get | Reply "closed" |
| 0xEA | server to client | PartyFinderParties | 11 + 221 each, 10 a page | The answer to "parties" | Sent a Get | Reply "closed" |
| 0xEB | server to client | PartyFinderDrops | 16 + 18 each, 200 a packet | The answer to "drops" | Sent a Get | Reply "closed" |
| 0xEC | server to client | PartyFinderMine | 17 + 32 each | The answer to "open", "my party" and to an act that worked; and by itself, with request 0, to a leader and to who asked when an ask comes, goes or is answered | Sent a Get or an Act | Reply "closed" |
| 0xED | client to server | QuestStepsAsk | 2 | Our client asks once after entering the game for the things its quests ask for (QM-12); a second ask does nothing until a login or a warp | It is the request | Nothing: a client that never asks gets nothing |
| 0xED | server to client | QuestSteps | 6 + 38 each, 6 at most | The things a quest asks for, for the quest panel: when the client asks, when a step or a count changes, at login and after a warp | Sent a QuestStepsAsk | Nothing |
| 0xEE | server to client | QuestPage | 122 + body (at most 1200) + 71 for each step (at most 6) + 9 for each prize item (at most 6) | The page of the quest window: index 2, state 1 (0 offered, 1 running, 2 ready), page 1, pages 1, quest id 33, level asked 2, title 33, speaker 33, body (2 + UTF-8 with the tokens `0x01` kind id(4) words(len 1 + bytes) `0x02`, `0x03` strong on/off, `0x04` paragraph), steps (count 1; kind 1, done 2, total 2, text 33, sub 33), experience 4, yang 4, choose 1, items (count 1; vnum 4, count 2, fits 1, classes mask 1, paths mask 1; a mask of 0 is every class or path, and the server sends 0: `fits` says whether this player may take it). Texts are UTF-8, cut on a character, zero filled. Built from the same compiled reward that pays | Sent a QuestStepsAsk (the one ask opens it too) | Nothing: a client that never asks gets the same text as plain lines |
| 0xEF | server to client | Notice | 4 + payload, 512 at most | The one frame of our client's notices: after the size (2) a kind (1) and its payload. Kind 1 duel (35 bytes: event, vid, name 25, level 2, race, seconds, reason; the reasons are one list, see below), 2 skill path open (no payload; sent when the player talks to the Old Woman of the quest sino_03 and has no path yet, in place of the two answers in the dialog; the `/skillgroup` command is then accepted from him while she is near, once), 3 arena state (14 bytes: state 0 out, 1 queued, 2 called, 3 in the match, 4 result known; mode 1 or 2; seconds 2, the time waited or left to answer; two opponents, each race 1 and level 2, 0 when none; round, rounds won by us, rounds won by them, rounds in all; sent when it changes, looked at once a second, a change of the seconds alone is no change, and once after the ask), 4 dungeon state (35 bytes: in 1, the dungeon id 33 zero filled, the floor 1 from 1; sent on entering, on a new floor, on leaving and once after the ask); 5 party places (count 1, row size 1 (12; read it, a row may grow at its end), then the rows of id 4, x 4, y 4 in world units; sent every 2 seconds at most, only to a client that asked, only about members on the same map or copy beyond the view distance (10000), only when something moved, and an empty one once when nobody is out of sight any more; nothing while the player is in an arena match, a duel or a guild war; a warp makes the server tell again); 6 arena info (37 bytes: mode 1, range 1 (0 lower, 1 upper), season 2 (0: none told), days left 2 (65535: none told), rank 1 (0 unproven to 6), points 4, place 2 (0: not listed), points to the next rank 2, next rank 1 (0: none), matches 2, wins 2, losses 2, draws 2, streak 1, best streak 1, queue class of mode 1 and 2 (0 few, 1 some, 2 many), hours of a day start 2 end 2 and of the weekend start 2 end 2 (minutes of the day), last matches (count 1 and, when it is more than 0, the row size 1 (33) and up to 10 rows, the newest first: opponent name 25, level 1, result 1 (0 won, 1 lost, 2 drawn), points 2 signed, when 4 as seconds since 1970; a match of the other ranking is in them with 0 points; the opponent's name is empty when the character was deleted); streak and best streak are kept by the server (a win adds one to the streak, a loss or a draw ends it); the season number and the days left stay "none" until the owner chooses; **a closed season (a beta) is answered with the same notices** (no season, points at their start value of 1000, rank 0, no place, the record as it is; kind 7 with no row), a client that never asked keeps its chat lines; **the season state** is the last byte of the payload, always sent: 0 not told, 1 open, 2 closed. A client finds it at offset 37 when the count of last matches is 0, and at 38 + count x 33 when it is above 0 (after the row size and the rows). A client that does not know it stops at the fields it knows; asked by the window with the command `/arena info [1|2]`, answered from the memory of 30 seconds, one a second a player), 7 arena ranking (fixed 12 bytes: mode 1, range 1, page 1 from 0, pages 1, rows in all 1, row size 1, own place 2, own points 4; then rows of 45 bytes: place 2, name 25, level 1, points 4, class 1, guild name 12 (zero filled, no end mark, cut on a character; empty with no guild); 11 rows a frame (4 + 12 + 11 x 45 = 511 bytes), own place and points in every frame; asked with `/arena top [1|2] [1|2]` (mode, then range, default the player's own), the whole list of up to 100 rows is sent in its frames; a row may grow at its end and then its size says so); the wins and losses of a row are not sent yet; the class and the guild are read from the character and the guilds, not copied; 8 and up free. A client skips a kind it does not know by the size. No new header for a new notice: a new kind | Sent a QuestStepsAsk (one ask opens every kind) | Nothing: a client that never asks gets nothing |
| 0xDC | server to client | AttackBroadcast | 33 | On every attack, to every player nearby | **Option `Game:Battle:AttackBroadcast`** (`All` by default, `NewerClients`, `Off`). According to our reading an original client may close the connection on it; a capture decides (S0-02, docs/qa/reference-client-validation.md) | `Game:Battle:AttackBroadcast` |
| 0xF6 | client to server | CipherHello | 68 | The client asks for the cipher, first thing on a connection (ADR-005) | It is the request | A server with the cipher off closes the connection on it, as on an unknown header |
| 0xF7 | server to client | CipherAccept | 139 | The answer to CipherHello | Sent a CipherHello | - |
<!-- newer-packets:end -->

Features that add **no** header of their own: the channels (the original channel packet 0x79 and the status packets), friends (the original messenger packets 0x43 and 0x4A, with the layouts above) and
the guild, party and private shop packets, which are the original's.

## The notice frame (0xEF): rules and the duel reasons

1. **Growth.** The payload of a kind grows only at its end. A client reads what it knows and passes over the rest, up to the size in the frame.
2. **Ids and numbers, never sentences.** The texts belong to the client.
3. **Pages.** A list (the arena ranking, the places of a party) comes in pages: `page, pages` first, one frame each, none above 512 bytes. `Notice.Create` refuses a bigger one where it is built.
4. **One ask opens every kind.** The client sends `QuestStepsAsk` once per login or warp; no kind has an ask of its own, except a window's request for its own list (a request packet, not a notice).
5. A kind sent often (kind 5, the party's places) writes into a buffer that is used again.

Kind 1, the duel: `event` (1 asked you, 2 you asked, 3 ended, 4 denied, 5 block state) and one list of reasons, one meaning each whatever the event
(`DuelReason` in the code):

| Reason | Meaning | Comes with event |
|---|---|---|
| 0 | none | 1, 2 |
| 1 | refused by the other | 3 |
| 2 | refused by you | 3 |
| 3 | withdrawn by the other | 3 |
| 4 | withdrawn by you | 3 |
| 5 | expired | 3 |
| 6 | started | 3 |
| 7 | name not found | 4 |
| 8 | too far | 4 |
| 9 | same party | 4 |
| 10 | takes no duels (blocked) | 4 |
| 11 | too soon (the asker or the pair waits) | 4 |
| 12 | too many waiting challenges | 4 |
| 13 | already asked | 4 |
| 14 | takes duels | 5 |
| 15 | takes no duels | 5 |
| 16 | a safe zone: no duel can be asked or accepted while either stands in one | 4 |

The vid, race and level of the other player are filled only while he is in reach (and the level only in event 1). A denial (event 4) carries the
reason and the name as the player typed it, and nothing else of the player it names.

## The features behind them

| Feature | Backlog item | Document |
|---|---|---|
| Safebox and item shop storage | S2-60 | [storage.md](storage.md) |
| Friends (messenger) | S2-61 | [friends.md](friends.md) |
| Private shops and their search | S2-62 | [private-shops.md](private-shops.md) |

## What only a capture of the real client can confirm

The layouts follow the client's structs and its send and receive code, and the sizes agree with the SEC-04 table.
The points below depend on running behaviour, so a capture of a real session should check them:

1. The sequence byte: that the dragon soul refine (0xCD) and the symbol upload (0x70) go without it, and that every
   other packet in the table carries it (we infer it from the send code and from the sizes).
2. The window byte of the item position in the safebox and mall item packets (server to client): the client reads only the
   cell, so any value works; the original value is not known.
3. That the client really never sends the headers marked "Closes the connection" in a normal session.
4. The private shop build: that the 17-byte items follow the 36-byte header in one stream with no gap, and the
   limits the client's window enforces (days, price).
5. The `size` of the friend list packet when a list is empty (we send the 4 bytes alone).
6. The safebox and mall password flow: the client sends it as chat commands (`/safebox_password`,
   `/safebox_change_password`, `/safebox_close`, `/mall_close`), not as packets.
