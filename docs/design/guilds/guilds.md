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

Only the leader who owns the guild (a general cannot), at the same NPC, after a confirmation that says the waiting time. The guild goes with its members;
every member gets the waiting time after leaving and the leader the one after disbanding (both block founding and
joining). Online members are told and their windows are refreshed. A guild with money is not disbanded: the owner takes it
out first (asked again under the guild row's lock, so a deposit at the same moment is not lost). A guild removed by the
erasure of its last member's account, or by the staff, loses its money with it.

## Settings (`Game:Guild`)

| Setting | Default | Meaning |
|---|---|---|
| `CreateMinLevel` | 40 | lowest level that can found |
| `CreateFee` | 200000 | yang paid to the manager |
| `MaxMoney` | 2000000000 | the most yang a guild keeps |
| `MoneyWarningYang` | 100000000 | withdrawals of this much in 24 hours warn the staff, once; 0: never |
| `WithdrawDelayDays` | 1 | days without founding or joining after leaving |
| `DisbandDelayDays` | 1 | days without founding or joining after disbanding |
| `ManagerNpcs` | `[11000, 11002, 11004]` | NPC ids that act as the guild manager: the guard on the square of each village |
| `NameWindowSeconds` | 120 | how long the answer to the name window is taken |

## What only the real client can confirm

- That GC 82 opens the name window and that its answer is CG 81 with a 13-byte name (the layout follows the client's
  own description of both packets).
- The text limits of the dialogue buttons and lines (30 characters per button, no automatic line breaks).

## Members

A guild takes 32 members at level 1 and 2 more for each level: 50 at level 10, 70 at level 20 (the table of the English wiki's
page Guilds, which agrees up to level 18). The number follows from the level and is kept in one place,
`GuildConstants.MaxMembers`: the guild window, the invitation and the accepting of it all use it, and whatever adds to it later
is added there. A guild with more members than its limit keeps them and takes nobody.

## Leaving and expelling (S2-07)

Both go through one piece of code (`GuildMembership`), so they follow the same rules:

- a member's new level reaches the windows of the members on other processes as his line alone, one message per level gained; his share reaches them
  with the guild read again after a donation;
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
`guild.too-fast` and does nothing (each one reads and writes the database). The donations of experience go
`Game:Guild:DonationCommandSeconds` (1) apart in the same way, and a player's next one is read only after the last is done.
A donation takes the experience and credits the guild in one write: both or neither. The guild takes what fits up to its last level,
worked out when the donation is asked; if the guild changed before the write (another donation filled it, or the donor is no longer a
member), nothing is taken and the donor is told. A donation is not taken while the donor is busy with something that holds back the founding of a
guild (dead, in a match, in a trade). The donation is announced to the other game servers as the other changes of a guild are.

**Who may do what.** The mark of a general gives no right by itself: what a member may do comes from the rank. The owner is the leader of
the first rank. Both public pages ([en](https://en-wiki.metin2.gameforge.com/index.php/Guilds),
[de](https://de-wiki.metin2.gameforge.com/index.php/Gilde)) say that only the leader edits the ranks and that the first rank is fixed, and that
inviting and expelling go by the right of the rank; the German one that the author or the leader deletes a news entry. Our choice, where they say
nothing: only the owner makes and unmakes a general, and only the owner changes the rank of another member (to 2 to 15).

**Expel and rank.** Nobody expels a member of the own rank or above; only the owner expels any rank,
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
| Rename a rank 0x50/2, rank permissions 0x50/3 | handled: the owner only, ranks 2 to 15 |
| Experience invested 0x50/4 | handled |
| News add, delete, refresh 0x50/5, 6, 7 | handled: a news entry is deleted by its author or the owner |
| Make a member a leader 0x50/10 | handled: the owner only |
| Change the rank of a member 0x50/8 | done now: the owner only, to 2 to 15; nobody changes the owner; the guild gets GC 75 sub 11 (member, rank), the member is refreshed, the other processes are told |
| Guild skills 0x50/9 (the cast), the refill of the spirit 0x50/12 (the packet carries points of spirit, not yang), and the chat command `gskillup` | handled, see "Guild skills, points and spirit" below |
| Money to and from the guild 0x50/13, 14 | done: any member deposits, only the owner withdraws, at most `MaxMoney`; each change is a `GuildMoneyMoves` row written with the player's row (guild-land.md) |
| Symbol 0x70 | missing, large: storing and serving an image, and the client downloads it separately |
| The guild's land and buildings | missing, large: a map with owners, buildings, and the war on it |
| Guild wars | handled, see `guild-wars.md` |

## Guild skills, points and spirit (CG-12)

**The points.** One for each guild level after the first (a level 20 guild has had 19), worked out and never stored: the points free are
`level - 1` minus the six levels given, never below 0. Only the leader (the first rank) gives them, one level at a time, any skill in any order, up
to level 7, at any time; there is no way to get them back and a new leader changes nothing. The client's window sends the chat command `gskillup`
with the skill's id.

**The six skills.** Ids 152 to 157 as the client sends them (151 is a passive one that does nothing here and is refused). Every percent is cut to a
whole number, and level 7 gives the numbers the page of the game shows (20 and 50).

| Id | Skill | Gives at level 7 | Level 1 to 7 | Wait | Lasts |
|---:|---|---|---|---:|---:|
| 152 | Blood of the Dragon God | maximum life 20 % | 2 5 8 11 14 17 20 | 600 s | 300 s |
| 153 | Benediction of the Dragon God | maximum spirit 20 % | 2 5 8 11 14 17 20 | 600 s | 300 s |
| 154 | Holy Armour | defence 10 % | 1 2 4 5 7 8 10 | 480 s | 180 s |
| 155 | Acceleration | movement and attack speed 15 % each | 2 4 6 8 10 12 15 | 480 s | 180 s |
| 156 | Wrath of the Dragon God | critical chance 50 % | 7 14 21 28 35 42 50 | 480 s | 180 s |
| 157 | Casting Aid | casting speed 50 % | 7 14 21 28 35 42 50 | 480 s | 180 s |

A cast costs `150 + 150 x level / 7` points of the guild's spirit, cut down: 171, 192, 214, 235, 257, 278, 300, the same for all six. The waits and the
lengths are settings (`Game:Guild:SkillWaitSeconds` and `SkillSeconds`, six numbers each, in the order of the table); the lengths have no public
source and are our choice of default. The party role that lengthens good effects adds its seconds, counted from the caster. Three skills of a later game and the
unfinished ones of the client (a teleport to a member, a gate, an eye) are not here.

**Who casts, and who gets it.** The leader and every member whose rank has the right to use skills (a new guild gives it only to the leader; the leader
can give it to other ranks in the rank window). Only while a war of the guild has begun (any kind) and until it ends. The effect falls on every member
of the guild who is online and alive, on any channel, wherever he is: the rule has no range. A new cast of the same skill replaces its old effect,
all six can be on together. The effects are affects 520 to 525 (Acceleration has two); they are saved with the character with the seconds left (back after a warp or a login only while the guild that gave them has a war running) and end at the next
check (once a second) when the war is over or the member is no longer in that guild. Dying does not take them.
Decided on 2026-12-28 (our choice, no public source): the guild's effects stay over a warp or a login with the seconds left, while the guild that gave
them has a war running.

**Who is not reached.** A member in a match of the arena, in a duel or in a copy of a map (a dungeon) gets nothing, and the effect he already carries ends
when he enters one: at once for a copy and a match (the place that puts him there), within a second for a duel. One property asks it
(`PlayerEntity.OutOfGuildSkills`). **The caster counts as a receiver (our choice):** a cast that nobody else would get is allowed, and costs the same.
After the awaits of a cast (the wait, the spirit) the caster's right is read again: a rank that was changed meanwhile refuses the cast, and the spirit
and the wait go back. The requests about the skills (raise, cast, refill) go a second apart (`Game:Guild:SkillCommandSeconds`), granted or refused,
before they reach the database.

**Several channels.** The process where the cast is made gives the effect to its own members and tells the others, in the message that already
told them of the new spirit (`IGuildSync.AnnounceCastAsync`): one message for a cast, as before. The message says who cast which skill and when, and
the seconds of his party role; it never says what the skill gives. Each process reads the row of the guild (the level, the caster's name and his
right to cast), takes the length from its own settings (the seconds of the role never above the most a role gives) and gives the effect to its own
members who are in the row, at war and in reach, with the same text. A cast counts from the moment it was made: one that comes late gives what is
left of it, and nothing when its time is over, so the clocks of the processes must agree to a few seconds. The same message twice, an older one, or
another cast of the skill within half the guild's wait gives nothing more. That half wait is counted from the moment this process received the last
one, by its own clock, so the clocks of the others do not count for it. A caster who was expelled, left, or lost the right to cast between the cast
and that read gives nothing on the other processes: the members of his own already have it, and the spirit stays spent. A lost message is not sent
again: the members of that process miss that cast. The shared cache is trusted as for the other guild messages and wants a password (the operations guide), and each process still reads the
rights and the numbers from the database. A cast needs somebody in reach on the caster's own process (he counts).

**Riders and transformed members.** The caster cannot cast stunned, dead, riding or transformed (a text says so, and nothing is spent: the classic game
spends the spirit and gives nothing). A member who rides gets every effect. A member who is transformed gets all of them but the two speeds of
Acceleration, because the form's speeds are the ones he has; the text of that cast says so. The cast ends the caster's invisibility, his stealth and the
protection of the restart.

**The spirit.** At most `400 + 100 x (level - 1)` (2,300 at level 20). A new guild starts full and a level gained fills it completely; it never comes
back by itself. Any member refills it from the guild window (packet 0x50/12, which carries the points of spirit asked, not yang; the window shows points x 100 yang first, and the server takes the smaller of the points asked and the points missing): 100 yang a point, from his own purse, no right asked, and only what is
missing (he pays for what is added). It is saved with the guild. A spirit never written is full, so every guild that existed before this change is
full and has no skill.

**One owner, also with several game processes.** The row of the guild in the database owns the levels and the spirit, exactly as it owns the level and
the experience: each change is one conditional `UPDATE` (a free point and a level below 7; spirit at least the cost; spirit plus the refill at most the
maximum), so two members or two processes cannot both take the last point or the same spirit. The wait is one key of the shared cache, set only if it
is absent with the time of the wait as its life: one wait for the whole guild on every channel, not saved, and a process that dies leaves it to run
out. The members of other processes learn of a change from the same announcement the other guild changes use (`IGuildSync`), and the guild window is
sent again.

**The order of a cast.** Every check first: the caster is in the guild and able to act, his rank may cast, the guild knows the skill, a war of the
guild runs, someone alive can receive it, the spirit is enough. Then the wait (taken from the cache), then the spirit (the conditional `UPDATE`). When
that update fails the wait is taken away again, so a cast that did not happen blocks nobody; when the answer comes back the war and the caster are
looked at again, and if one is gone the spirit and the wait go back. Nothing of it runs in the tick: the effects are put on in it.

**The refill.** One write unit holds the yang of the member and the update that adds the spirit; the update is the check and runs in the transaction
of the batch. If the spirit changed meanwhile and no longer has room, the unit is refused whole, nothing is charged and the member is told to try
again. The yang that leaves the game is logged as `MoveReason.GuildSpirit` (38).

**What the client gets.** The guild's skills, free points and spirit as `TPacketGCGuild` (header 75), sub header 12: the points free (1 byte), twelve
level places (the place is the skill id minus 151, so 152 to 157 are places 1 to 6, the others 0), the spirit now (2 bytes) and the most it can hold
(2 bytes): 21 bytes with the header and the size. It is sent when a member enters and to every online member when the points, the levels or the spirit
change; a spirit above 65,535 is sent as 65,535. Refusals are said in the chat; nothing else is.

**Settings.** `Game:Guild:SkillSeconds` (300, 300, 180, 180, 180, 180), `Game:Guild:SkillWaitSeconds` (600, 600, 480, 480, 480, 480) and `Game:Guild:SkillCommandSeconds` (1).
**Tests.** `GuildSkillsTests` (the tables of each skill, the points, the spirit and the conditional updates), `MigrateTests` (an old guild reads as
full with no skill, on the three providers), `ClientPacketTests` (the bytes of the list), `E2E/Guilds/GuildSkillsTests` (raise, the refusals, two casters at
once, the refill, the end of the war).
