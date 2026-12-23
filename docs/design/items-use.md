# Items that do something when used

What happens when a player uses an item that is not a weapon or armour, and what does nothing yet. The counts are of the item table the realm ships
with (5811 items); they are numbers of kinds of item, not of items in play. An item that does nothing yet says so to the player (`Items.NoEffectYet`)
and is **not used up**, so nothing is lost while a rule is missing.

## Built

| Use | Kinds | How it works |
|---|---|---|
| USE subtype 0 (potions of life and SP) | 22 | `PotionTests` |
| USE subtype 1, value 1: scroll of the city | 2 | the town of the kingdom on the map, through `WhyNotTravel` (`afterFight`) and the price lock; refused inside a copy |
| USE subtype 7 (food, drinks): strength, dexterity, attack grade, defence grade, resistance to magic | part of 30 | affect `300 + apply`; counts in the stats; saved with the time left |
| USE subtype 8, first value 510 (lasting shop potions): attack speed, critical, piercing, the shop bonuses of attack, defence, experience, items and yang, the share of max life and SP | part of 59 | one affect (510) per apply; saved with the time left |
| USE subtype 8, first value 511 (spares one loss of experience at a death) | 2 | `Game:Death` |
| USE subtype 8, first values 512 and 513 (skill book affects) | part of 59 | `PlayerSkills` |
| Skill books, polymorph, metin stones, and the other types in `ItemUseHandler` | see the handler | each has its own tests |

## Does nothing yet (the item stays in the bag)

| Use | Kinds | Why |
|---|---|---|
| USE subtype 1, values 2 to 4: scrolls of return and of teleport | 6 | a return scroll needs a saved mark (where it was read): a column in the player table and a migration. Backlog |
| USE subtype 7, cast speed | few | no cast speed point in the combat yet |
| USE subtype 8 for the shop bonuses of PC cafes (values 75 and 76) | few | there is no PC cafe |
| USE subtype 10 | 116 | no rule has been written for it |
| USE subtypes 3, 9, 13, 15 and the other single ones | about 10 | no rule has been written |
| Gift boxes (type 23) without a group | part of 280 | the box needs a group in `special_item_group.txt` |
| Types with no use at all (quest items, materials, special, unique, fish, belt, treasure boxes and keys, blends, none) | the rest | their use comes with their system |

## Scrolls of return (rules, to be built: the mark needs a column and a migration)

USE subtype 1, values 2 to 4 are one scroll that saves a place and one that goes back to it. Which value is which is read from the item table when it is built;
a value that is neither stays "nothing yet". The rules:

1. **Save.** Reading the saving scroll writes where the player stands (map, x, y) in his row and uses up one of the stack. A second one replaces the first. It asks the
   questions of the town scroll (`WhyNotTravel`) only for a fight, and it is refused inside a dungeon copy, in an arena, and on a map that no one may warp to; told why, not used up.
2. **Return.** Reading the returning scroll with no saved place says so and is not used up. With one, it asks the same questions as the town scroll (`WhyNotTravel(afterFight: true)`
   and the price lock), is refused if the saved map no longer exists or is a copy (told, not used up), and otherwise uses up one of the stack and travels there through `TryTravel`.
   The saved place stays after the trip (the scroll goes back to it as many times as there are scrolls).
3. **Stored.** Three nullable columns of the player: `ReturnMap` (map index), `ReturnX`, `ReturnY`; no mark is all three empty. Written with the player (write-behind), loaded at login.
   A character that is deleted takes it away; a map taken off the realm clears it at the login that finds it.
4. **Not trusted.** Nothing of the mark comes from the client; the position is the server's.

Tests to write with the column: the saving scroll writes the three values and is used up; a second one replaces them; refused in a copy and in a fight (kept);
the return with no mark is told and kept; the return goes to the mark and uses one up, the mark stays; the mark survives a relog; a mark on a map that is gone is cleared at login;
a stack of three saves once and returns twice.

## Adding one

1. Give the item a rule in `ItemUseHandler` (or its own handler) and add its `apply` to `ItemEffects.AbilityUpIsBuilt` or `MallIsBuilt` when it is a lasting effect.
2. A lasting effect is an affect: it has to count in the stats (`GetPoint`, `AffectChanged`), and it is saved and put back at login with the time left (`AffectsToSave`).
3. A test for it, and one E2E that uses the item and logs in again (`ItemEffectsTests`).
