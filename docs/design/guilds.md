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
