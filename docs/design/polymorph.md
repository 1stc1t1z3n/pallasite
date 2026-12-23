# Polymorph balls

Status: **design, nothing built.** Backlog item CG-08. Written from how the classic game plays; every number below is a proposal that lives in data
(a `Game:Polymorph` section and the skill's own table) so it can be changed without code. Lines marked *confirm* need the client's skill
description or a packet capture before they are final.

## What it is

A ball is an item of type POLYMORPH. Its first socket holds the vnum of the monster it turns the user into (a drop of that monster is made with
the socket set: the two `todo`s in `DropProvider` are this). The monster table links a monster to its ball (`PolymorphItemId`), and the target
window of a monster already hides a ball that is not its own. Using a ball turns the player into that monster for a time, and uses the ball up.

## Who may use it

| Rule | Proposal |
|---|---|
| The skill | The player has learned the Polymorph skill (skill 129), at level 1 or more. Without it: refused with a word, ball kept. |
| The monster's level | At most a cap that grows with the skill level: `cap = Base + PerSkillLevel x skill level`. Proposal: 5 + 5 per level, so level 1 gives 10 and a perfect skill gives 55 or more by the table. *Confirm* with the formulas in the client's skill text; they are data in the client. |
| The ball | In the bag, with a monster vnum in its socket that exists in the monster table, and a monster that is a kind a player may be (no stone, no NPC, no boss rank). A bad ball is refused, kept, and logged once. |
| Not already in a form | A second ball while in a form is refused with a word. The form is not stacked or replaced. |

## How long

`duration = Base + PerSkillLevel x skill level` seconds, a proposal of 30 s plus 15 s a level, and a ball may carry its own multiplier in its
values (a long-lasting ball). The form is the existing affect 220 (`PlayerEntity.PolymorphAffect`), with the monster vnum as its value and the end as
its clock, so it is saved with the other affects and the remaining time survives a relog. If on login the monster is gone from the table the affect is dropped (right or not at all).

## While it lasts

| What | Rule |
|---|---|
| Look | The monster's: others see the player as the monster, with the player's name over it. Others get the character packet with the type POLYMORPH_PLAYER (the enum already has it) and the monster vnum as race; the player sees himself the same way. A byte test for the packet. *Confirm* with a capture (the client-engineer). |
| Speed | The movement and attack speed of the monster's table, not the player's (bonuses of gear do not stack on top). The movement check of the server uses the form's speed. |
| Attack | The player hits with the monster's damage range, as a monster's hit goes through `AttackBeforeVictim` with the player's level and the form's multiplier (`Game:Polymorph:AttackPercent`, by skill level). No weapon: the weapon's damage and its bonuses do not count, the player's own percentages (attack bonus, critical, piercing) do. |
| Life | The player's own. The monster's life is not taken: the form changes how he looks and hits, not how much he can take. |
| Defence | The player's own gear. A proposal is a flat bonus by skill level; left at 0 until balance says otherwise. |
| Experience, drops, alignment | As normal: the player is the killer. |

## What he cannot do

Refused with a word each, and tested: the skills (already `CannotUseSkills`), mounting or calling the horse (the horse page lists it), changing
equipment, the sash and the refining, shops (his own private shop, others', the NPCs'), trade, storage, fishing and mining, a second ball,
`/stat` and its likes (done), entering a match or an arena. Potions, scrolls of the city and return, chat, the party and the guild are allowed.

## How it ends

| Cause | Result |
|---|---|
| The clock | The affect ends; the player's look is sent to everybody again. |
| Death | The affect is not one of those that stay at death (`KeptOnDeath`): the form ends with the death, as the other buffs. |
| A map change or a warp | Kept: the form crosses it (the packet is sent again on the new map as every entity). A warp into a match, an arena or a place that forbids it ends it first. |
| Logout and login | Kept with the time that was left; the clock does not run offline. |
| A new ball | Refused while the form lasts. |
| A GM command | `/polymorph 0` ends it (for tests and support). |

## PvP, arenas, dungeons

- In the open world he can be attacked and attack as any player: duels, war and murder rules are the same. The look changes nothing there.
- **Not in arenas and not in matches (ranked fights).** The ball is refused there and a form is ended when the player is placed in a match, so nobody
  fights with a monster's speed in a ranked fight. The arena page and the match registry give the one check (`InMatch`, the arena zone).
- Dungeons are PvE: allowed. A copy that wants it off can say so in its place data (`NoPolymorph`), as the horse is refused in a copy.

## Data it reads

`mob_proto` (race, level, rank, move speed, attack speed, damage range, `PolymorphItemId`), `item_proto` (type POLYMORPH and its socket), the
skill table for the Polymorph skill, and a new options section `Game:Polymorph` for `Base`, `PerSkillLevel`, the duration numbers, `AttackPercent`
and the switch for the whole system (off: the ball does nothing yet, as today, and is not used up).

## Tests the build owes

1. The ball is used up; a refused use keeps it (no skill, level over the cap, a bad socket, already in a form, in a match, on a horse).
2. The form ends by the clock, on death, and survives a relog with its time; a monster gone from the table ends it at login.
3. Speed and attack follow the form (fixed dice); equipment bonuses of the weapon do not count.
4. Every refusal of the list above, one test each.
5. Byte test of the character packet for others, and an E2E in which a second bot sees the monster and then the player again at the end.
6. A drop of the monster carries its vnum in the ball's socket.

## Open questions for the owner

1. Is the form's life the player's (this page) or the monster's, as some servers do? The page keeps the player's.
2. Is a ball allowed in dungeons? The page says yes.
3. Should the form last across a relog? The page says yes, with the remaining time.
