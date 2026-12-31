# Potion brewing (CG-22)

Herbs become juices, waters and dews at a person. The persons, recipes and numbers are the realm's: `brewing.json`
([configuration](../../guide/configuration/brewing.md)); without the file there is no brewing.

Public pages: `Baek-Go` on the German, English, Portuguese, Hungarian and Polish Metin2 wikis (`https://<language>-wiki.metin2.gameforge.com`),
the German `Kräuterkunde`, the English `Potions`, the Portuguese `Produção de Poções`, the Hungarian `Italok` and the pages of the juices.

## Making

| Rule | | Source |
|---|---|---|
| Who | A person of the file, each with his recipes. Classic: one brews the four juices, a second also the first waters, a third everything | the wiki pages |
| Opening | A click and the talk, or any item dragged onto the person; the item stays | the wiki pages; **our choice** for the talk |
| Quest and level to brew | None in the classic setup. The file may ask a level at a person or a recipe, and a finished quest at a person | **our choice** |
| Yang, chance | Drinks cost no yang and always work. A recipe may set both: a failure takes ingredients and yang and ends a go of many | German and Hungarian pages (no yang); **our choice** |
| How many | One, ten or all that ingredients, yang and room allow, at most `ceiling` | **our choice** (the pages show one and all) |
| Recipes | Juice: 1 flower, or 100 from 1 Kaki blossom or Gango root. Water: a juice and a herb. 10 dews: 10 empty bottles and 20 of one water | the wiki pages |
| Dew | The step of the strength and the step of the time are two draws with the shares 10, 20, 40, 20, 10, one pair for the ten of a brew. Times 1, 2, 3, 5, 10 minutes | steps: the Portuguese and Hungarian pages; shares: **our choice** |
| Bound | A bound ingredient gives a bound drink | **our choice** |

## Drinking

| Rule | | Source |
|---|---|---|
| Level | The item table's | the wiki pages |
| The instant ones (Kaki, Gango, Bo, Young) | As any instant potion of the item table: at once, and not used up when nothing is missing | **our choice** |
| The same drink while it works | Refused with a line and kept; no refresh. The shop's and the shops' ordinary potions are unchanged | **our choice** |
| Together | One per bonus, so a dew and its water exclude each other. Different bonuses work side by side, and beside the ordinary speed potions | Portuguese page; **our choice** |
| Death, logout | The effect goes on after a death; its time stands still while away | **our choice** |

The rule of the lasting drinks is one method, `BrewingService.DrinkLastingAsync`. A drink is what a recipe of the file makes. It uses the
client's affect 531 with the point of its bonus; a dew (item type `BLEND`, stacks with equal fields) carries bonus, strength and seconds in
its three item fields. What icon and text the client shows for them has to be looked at in the client.

## What the server checks and writes

On the last answer: the person (map and reach), nothing else going on, the levels, the quest, the ingredients (not held, not a dungeon key),
the yang, and room for the most that may come, all before the draws. A refusal costs nothing and draws nothing. Then one write unit: the
ingredients from their stacks, the yang and the new items. A refused write changes none of them. Nothing is dropped on the ground.

Drinking: an item whose use starts an affect (drinks, potions, the crystal) is written one at a time, and a second one used meanwhile is
kept. A dew runs only with the bonus of its recipe and a strength and time of its lists. A file whose dew or drink has a bonus that cannot be
drunk stops the start. If a realm changes the numbers of its dews, older
dews no longer work and are kept, not used up.

No new packet. Not built: the client's brewing window (a later item), elixirs beyond what a recipe of the file can say.

## Texts

The PT-PT and English texts are in `Texts/Brewing.cs` (keys `brewing.*`): the menu, what a recipe needs, one, ten, all, the outcome, not
enough, no room, the level to brew, the quest, and "Precisas do nível {0} para beber isto." / "You need level {0} to drink this."
