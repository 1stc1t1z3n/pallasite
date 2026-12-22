# Founding and disbanding a guild

A player founds a guild at the guild manager NPC of a village, as in the original: by dialogue, then the client's own
window that asks for the name. The staff command `/makeguild` stays and skips all of this.

## The flow

1. The player clicks the guild manager (`Game:Guild:ManagerNpcs`, one NPC per village). The dialogue offers: found a
   guild, disband my guild, close (`GuildManagerQuest`).
2. "Found" checks, in this order: not in a guild, no waiting time after disbanding, no waiting time after leaving,
   level, yang. A refusal says why in the chat (`Texts`, Portuguese and English) and nothing else happens. If all
   holds, the dialogue states the fee and asks to continue.
3. The server opens the client's name window with **GC 82** (an empty packet: the header only) and keeps it valid for
   `Game:Guild:NameWindowSeconds` (120). The answer is **CG 81** (the name, 13 bytes). An answer nobody asked for, a
   second answer, or one after the time is ignored.
4. The answer is checked again (the player had time to change things): name rules, then the same conditions.
5. The name is decided first: the guild (name and ranks, no member) is written. A name in use, in any letter case,
   is refused here and nothing is charged. This is the unique index of the database, so it holds across game
   processes, and two players asking for the same name at once get one guild.
6. The fee and the founder go in **one write unit**: the player's row with the yang taken and the leader's member row
   with the guild id. They reach the database in one transaction or not at all. If the database refuses the unit,
   nothing is charged and the guild with no member is deleted; if the process dies between 5 and 6, the guild with no
   member stays hidden (nobody is in it) and the next reservation deletes it after ten minutes.
7. The founder gets the first rank (leader); the player and everybody near see the name above the head
   (`GuildName` to the near players, the character update with the guild id).

## Name rules

The same as a character name: ASCII letters and digits only (no accents, no spaces), 2 to 12 characters, unique
without regard to case (`IX_Guilds_Name_IgnoreCase`).

## Disbanding

Only the leader, at the same NPC, after a confirmation that says the waiting time. The guild goes with its members;
every member gets the waiting time after leaving and the leader the one after disbanding (both block founding and
joining). Online members are told and their windows are refreshed.

## Settings (`Game:Guild`)

| Setting | Default | Meaning |
|---|---|---|
| `CreateMinLevel` | 40 | lowest level that can found |
| `CreateFee` | 200000 | yang paid to the manager |
| `WithdrawDelayDays` | 1 | days without founding or joining after leaving |
| `DisbandDelayDays` | 1 | days without founding or joining after disbanding |
| `ManagerNpcs` | `[11000, 11002, 11004]` | NPC ids that act as the guild manager: the guard on the square of each village |
| `NameWindowSeconds` | 120 | how long the answer to the name window is taken |

## What only the real client can confirm

- That GC 82 opens the name window and that its answer is CG 81 with a 13-byte name (the layout follows the client's
  own description of both packets).
- The text limits of the dialogue buttons and lines (30 characters per button, no automatic line breaks).

## Leaving and expelling (S2-07)

Both go through one piece of code (`GuildMembership`), so they follow the same rules:

- the database row decides who is in the guild (a window that is out of date is refreshed and refused);
- the owner can neither leave nor be expelled (disband, or hand over the leadership);
- to expel, the rank must have the right to remove members (`REMOVE_MEMBER`); nobody expels themself, and only the owner
  expels a leader;
- a guild at war, with a war that waits to start or runs, keeps its members: the check is made in the same transaction as
  the removal (`TryRemoveMemberAsync`), so no other process slips past it;
- whoever goes (leaves or is expelled) gets the waiting time (`WithdrawDelayDays`) before founding or joining a guild;
- on this process the guild windows of the others are updated at once and the expelled player is refreshed and told;
  the other processes are told through `IGuildSync`, which refreshes the guild's members they have online.

Texts (PT and EN): `guild.left`, `guild.leave.owner`, `guild.leave.at-war`, `guild.expel.*`, `guild.expelled`.

**Pace.** A player's leave, expel and rank commands go `Game:Guild:MembershipCommandSeconds` (2) apart; one that comes sooner gets
`guild.too-fast` and does nothing (each one reads and writes the database).

**Expel and rank.** Nobody expels a member of the own rank or above (the rule of the rank change); only the owner expels any rank,
and only the owner expels a leader. The text is `guild.expel.above`.

**A removal and a war.** A removal (leave, expel, disband) first takes the guild's row in the database, as the accept of a war does
for both guilds, and only then reads whether the guild is at war. Whoever takes the row first wins: if the accept goes first the removal
is refused ("at war"); if the removal goes first the member is gone when the war starts. A war accepted on another process in between
cannot let a member out. Test on MySQL, PostgreSQL and SQLite.

**The expelled on another process.** The expulsion is announced with the guild name (`IGuildSync.AnnounceExpelledAsync`), and the
process where the player is online sends the text `guild.expelled` and refreshes the window. A war message that came before the read of the wars at start
does not make the read add the war twice (wars are kept by id).

## What the guild window can send

| Packet from the client | Status |
|---|---|
| Create (CG 0x51 after the manager's dialogue) | handled (founding, above) |
| Invite 0x50/0, answer 0x50/11 | handled (refused while at war) |
| Expel a member 0x50/1 | done now |
| Leave (`/guild_leave`) | done now (was a command with no war check, no message to other processes) |
| Rename a rank 0x50/2, rank permissions 0x50/3 | handled |
| Experience invested 0x50/4 | handled |
| News add, delete, refresh 0x50/5, 6, 7 | handled |
| Make a member a leader 0x50/10 | handled |
| Change the rank of a member 0x50/8 | done now: the owner and the leaders; a leader who is not the owner cannot touch a member of their own rank or above, nor give a rank above their own; nobody changes the owner; the guild gets GC 75 sub 11 (member, rank), the member is refreshed, the other processes are told |
| Guild skills 0x50/9 and the points of the guild 0x50/12 | missing, large: skills, their levels and cooldowns, the guild's points |
| Money to and from the guild 0x50/13, 14 | missing, medium: a guild account with the same audit as a trade |
| Symbol 0x70 | missing, large: storing and serving an image, and the client downloads it separately |
| The guild's land and buildings | missing, large: a map with owners, buildings, and the war on it |
| Guild wars | handled, see `guild-wars.md` |
