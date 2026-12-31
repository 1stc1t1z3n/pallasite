# Polymorph balls

> **History.** Written before the build: its state line is the one it had then. What the server does now is in the code and in the
> [parity list](../../project/classic-parity.md).

Status: **design, nothing built.** Backlog item CG-08. Written from how the classic game plays, in our own words. Every number is the default of an
option (`Game:Polymorph`) or a column of data, so it changes without code. Lines marked *to confirm* need the client's skill description or a
packet capture before they are final.

## What it is

A ball is an item of type POLYMORPH. Its first socket holds the vnum of the monster it turns the user into (a drop of that monster is made with the
socket set: the two `todo`s in `DropProvider`). The monster table links a monster to its ball (`PolymorphItemId`). Using a ball turns the player into
that monster for a time and uses the ball up.

## Who may use it

**Anybody.** The Polymorph skill (129) is not needed: it only makes the form longer and stronger. Refused, with the ball kept, only when:

| Case | Why |
|---|---|
| The monster is more than the allowed number of levels above the player | see the limit below |
| The ball has no monster in its socket, or the vnum is not in the monster table, or the kind is no body for a player (stone, NPC) | a bad ball: logged once |
| He is already in a form | no second ball |
| He is in a match or in an arena | no form in a ranked fight |
| He is on a horse, dead, or in a place that switches polymorph off (`NoPolymorph` in the place's data; dungeons allow it by default) | the form makes it impossible, or the place says so |

## The limit: the monster's level against the player's

`allowed = player level + margin(player level)`, where the margin falls with his level: about 20 at level 1, 0 at level 70 and more
(a straight line by default: `margin = max(0, 20 x (70 - level) / 69)`, options `MarginAtLevel1` and `NoMarginFromLevel`). The skill does not enter it. *To confirm*
against the classic's table if the client's skill text shows it.

## How long, and how strong

| | Without the skill | With the skill at level L |
|---|---|---|
| Time | a short form, a few minutes at most (default 3 min) | grows by level (default +1 min a level up to the skill's top) |
| Attack bonus on top of his own | a small percent (default 10 %) | grows with L (default +5 % a level) |

The ball may also carry a multiplier of time in its values (a long ball). The form is the existing affect 220 (`PolymorphAffect`): the monster vnum
is its value, the end its clock, so it is saved with the other affects and kept across a relog **with the time that was left** (the clock does not run offline). On login a vnum no
longer in the table drops the affect (right or not at all).

## What comes from the monster and what from him

| From the monster | From the player |
|---|---|
| The look and the name of the model (the character is shown as that monster, his own name over it) | His level, life, SP, defence and resistances, experience and drops |
| The motions (walk, run, attack animations) | His own attack value (grade, level, the percentages of attack, critical and piercing from his gear and skills) |
| The movement and attack **speed** of the monster's row *(to confirm: whether his own speed bonuses also count; the page proposes that they do not)* | His id: quests, the target window, the party, the guild, the friends and the market know him by his id, **not** by the race, and nothing changes there |

**The attack:** he keeps his own attack value and the form adds its bonus in percent on top (above: 10 % without the skill). The weapon does not
count as such: its damage roll is not used and its own bonuses do not apply; the damage roll is the monster's `DamageRange` run through the same
`AttackBeforeVictim` as any hit (*to confirm* that the classic does not use a fixed fist). No experience difference: he gains, loses and shares experience as normal.

## What it makes impossible, and what it could abuse

Fishing and mining do not exist in the server yet: a form will be refused there when they do.
Refused with a word each (tests one each): the skills (already `CannotUseSkills`), mounting and calling the horse, changing equipment and the sash,
refining, opening a private shop of his own, the status points (`/stat`, done), a second ball, entering a match or an arena.
Not refused, because the form changes nothing about them: trade, other people's shops, the NPC shops, the storage, the market, potions and scrolls, chat, the party
and the guild.

## How it ends

| Cause | Result |
|---|---|
| The clock | the affect ends and his own look is sent to everybody again |
| Death | it is not an affect kept at death (`KeptOnDeath`): it ends |
| A map change or a warp | kept; the look is sent again on the new map. A warp into a match or an arena ends it first |
| Logout and login | kept with the time left |
| A GM command | `/polymorph 0` ends it |

## PvP, arenas, dungeons

In the open world the same rules as any player, **duels and guild wars included** (decided: a form is allowed there, as in the classic). **Not in arenas and not in matches:** refused there, and a form is ended when he is placed into one. Dungeons: allowed, no switch until a dungeon asks for one.
**No bosses:** a monster of boss or king rank cannot be a form, whatever its level. A monster with speed 0 in the table takes the normal speed, so nobody is frozen.

## The packets

Others (and he himself) get the character as a player (type 6) with the monster vnum as race, followed by the additional info, so his own name stands over the head; the
speed fields carry the monster's. At the end, the character again as himself. Quests, the target window and every packet that names the player use his
**id**: the form only changes how he is drawn. *To confirm* with a capture (client-engineer) how the client wants its own character redrawn.
A byte test for the packet.

## Data it reads

`mob_proto` (race, level, rank, speeds, damage range, `PolymorphItemId`), `item_proto` (type POLYMORPH and its socket), the Polymorph skill's level, and `Game:Polymorph`:
`MarginAtLevel1`, `NoMarginFromLevel`, `BaseSeconds`, `SecondsPerSkillLevel`, `BaseAttackPercent`, `AttackPercentPerSkillLevel`, and the switch for the whole system
(off: the ball does nothing yet, as today, and is not used up). Built defaults: 180 s + 15 s per skill level, 10 % + 1 % per skill level, margin 20 at level 1 falling to 0 at 70.
Staff: `/polymorph <vnum>` turns into a monster for the base time with no ball and no limit, `/polymorph 0` ends it. A place can forbid the balls with `Place.NoPolymorph` (nothing sets it yet).

## Tests the build owes

1. The ball is used up; each refusal keeps it (bad socket, level over the limit, in a form, in a match or arena, on a horse, in a place that forbids it).
2. Anybody without the skill can use it; the time and the bonus grow with the skill's level.
3. The limit falls with the player's level (level 1, 35, 70, 80).
4. The form ends by the clock, on death, survives a relog with its time, and a monster gone from the table ends it at login.
5. Speed follows the monster; his attack value plus the form's percent; the weapon's roll does not count (fixed dice).
6. Each refusal of the list, one test each; trade, a shop and the storage still work in a form.
7. A quest kill and the target window still use his id in a form.
8. Byte test of the packet; an E2E in which a second bot sees the monster, then the player again.
9. A drop of the monster carries its vnum in the ball's socket.
