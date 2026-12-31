# Items that do something when used

What happens when a player uses an item that is not a weapon or armour, and what does nothing yet. The counts are of the item table the realm ships
with (5811 items); they are numbers of kinds of item, not of items in play. An item that does nothing yet says so to the player (`Items.NoEffectYet`)
and is **not used up**, so nothing is lost while a rule is missing.

## Built

| Use | Kinds | How it works |
|---|---|---|
| USE subtype 0 (potions of life and SP) | 22 | `PotionTests` |
| USE subtype 1, value 1: scroll of the city | 2 | the town of the kingdom on the map, through `WhyNotTravel` (`afterFight`) and the price lock; refused inside a copy |
| USE subtype 1, value 2: scroll of return (and of teleport) | part of 6 | the first use marks the place in the item's sockets, the second brings him back and uses it up (see below) |
| USE subtype 7 (food, drinks): strength, dexterity, attack grade, defence grade, resistance to magic | part of 30 | affect `300 + apply`; counts in the stats; saved with the time left |
| USE subtype 8, first value 510 (lasting shop potions): attack speed, casting speed, critical, piercing, the shop bonuses of attack, defence, experience, items and yang, the share of max life and SP | part of 59 | one affect (510) per apply; saved with the time left |
| USE subtype 8, first value 511 (spares one loss of experience at a death) | 2 | `Game:Death` |
| USE subtype 8, first values 512 and 513 (skill book affects) | part of 59 | `PlayerSkills` |
| USE subtype 12 (Grilled Perch) | | ends a poison and nothing else; kept when there is none ([Fishing](https://en-wiki.metin2.gameforge.com/index.php/Fishing)) |
| USE subtype 17 (Stone Handbook): dragged onto a weapon or an armour | | takes one broken stone out and the socket is open again ([Spirit Stones](https://en-wiki.metin2.gameforge.com/index.php/Spirit_Stones)); one socket each: **our choice** |
| Grilled Smelt, Shiri and Mirror Carp, told by their numbers | 3 | 5 % against monsters and 3 % of melee and magic attack for 10 minutes; 1000 HP at once ([Fishing](https://en-wiki.metin2.gameforge.com/index.php/Fishing)). The two bonuses are kept as the other foods are |
| Sun and Moon elixirs | | [auto-elixirs.md](auto-elixirs.md) |
| Extraction scroll 25100: dragged onto a weapon or an armour | 1 | every whole stone comes back and a broken one stays in each of their places ([Geiststein-Schriftrolle](https://de-wiki.metin2.gameforge.com/index.php/Geiststein-Schriftrolle)). Bound stones from a bound piece, and nothing spent with no room for them: **our choice** |
| Scroll of Correction 39033 and 71109: the same drag | 2 | takes the last stone out and leaves no broken mark ([Scroll_of_Correction](https://en-wiki.metin2.gameforge.com/index.php/Scroll_of_Correction)). The stone comes back to the bag, no jewellery: **no public source** |
| Metin Stone Compass 27989 | 1 | points to the nearest Metin stone, 6 uses ([Compass_for_Metin_Stones](https://en-wiki.metin2.gameforge.com/index.php/Compass_for_Metin_Stones)). The arrow stays a minute or until he leaves the map, and a use with no stone counts: **our choice** |
| Fruit of Life 39032 and 71107 | 2 | 2,000 rank points, once every 8 hours, not above 20,000 ([Fruit_of_Life](https://en-wiki.metin2.gameforge.com/index.php/Fruit_of_Life)). The hours are of the clock, one wait for both numbers: **our choice** |
| Item 27999 | 1 | one of the +0 spirit stones 28030 to 28043 that the table has, each as likely, and only with a free cell: **no public source** |
| Firecracker 50107 | 1 | chance to stun +5 % for 10 minutes, ends at death ([Chinese_Fire_Cracker](https://en-wiki.metin2.gameforge.com/index.php/Chinese_Fire_Cracker)) |
| Firecracker 50108 | 1 | chance to stun +30 % for 5 minutes, ends at death: **no public source**. An arena match refuses it as it refuses any use |
| Sweets 50183 | 1 | movement +10 %, damage +5 %, experience +10 % for 30 minutes, ends at death ([Sweets](https://en-wiki.metin2.gameforge.com/index.php/Sweets)). A new one starts it again: **our choice** |
| Mulled Wine 50216 | 1 | the same for 30 minutes, ends at death ([Mulled_Wine](https://en-wiki.metin2.gameforge.com/index.php/Mulled_Wine)). Refused while it runs: **no public source** |
| Fish 27877 | 1 | unseen for 5 minutes; neither attacking nor dying ends it ([Loach](https://en-wiki.metin2.gameforge.com/index.php/Loach)). Here it means that no monster starts on him: **our choice** |
| Manual of the horse's call 50061 | 1 | raises Call Horse, up to 10, one manual every 24 hours ([Handbuch_Pferdez%C3%A4hmen](https://de-wiki.metin2.gameforge.com/index.php/Handbuch_Pferdez%C3%A4hmen)). The page says reading always fails without a teaching; here the manual keeps its own chance, 50 %, and 20,000 experience: **our choice** |
| Polymorph books 50314 to 50316 | 3 | the Polymorph skill, one level a book: from 1 to M1, M1 to G1, G1 to P ([Polymorph](https://en-wiki.metin2.gameforge.com/index.php/Polymorph)). Chances 80, 40 and 20 %, character levels 15, 25 and 35, and the experience and wait of the skill books: **no public source** |
| Item 70302 | 1 | takes him to his spouse as the Wedding Ring does ([Ehering](https://de-wiki.metin2.gameforge.com/index.php/Ehering)); never used up, and the ring's cost in SP: **no public source** |
| Item 71013 | 1 | one rocket in one of the six colours ([fireworks.md](fireworks.md)): **no public source** |
| Skill books, polymorph, metin stones, and the other types in `ItemUseHandler` | see the handler | each has its own tests |

## Does nothing yet (the item stays in the bag)

| Use | Kinds | Why |
|---|---|---|
| USE subtype 1, values 3 and 4: scrolls of life and of incarnation | few | no rule has been written |
| 22040, 22050, 27996, 50062, 50805 to 50812, 50902 to 50910, 70009, 70207, 70208, 70251 to 70254, 71086, 71087 | | they do nothing in the classic game (**no public source**) |
| 39015 and 71025 | 2 | for the Blacksmith, not for a use (**no public source**) |
| 39021, 71031, 71022 to 71024, 71047, 71075 to 71079, 71091, 71092 | | no public rule says what they do (**no public source**) |
| 50004, 50067, 50068, 60004, 60005, 100000 to 100002 | | later than the classic game, or an event of their own (**no public source**) |
| USE subtype 8 for the shop bonuses of PC cafes (values 75 and 76) | few | there is no PC cafe |
| USE subtype 10 | 116 | no rule has been written for it |
| USE subtypes 3, 9, 13, 15 and the other single ones | about 10 | no rule has been written |
| Gift boxes (type 23) without a group | part of 280 | the box needs a group in `special_item_group.txt` |
| Types with no use at all (quest items, materials, special, unique, fish, belt, treasure boxes and keys, blends, none) | the rest | their use comes with their system |

## What a player can get and cannot use yet

Counted over the drops, the shops with a merchant in the world, the boxes, fishing and the quests of the realm's data, the data still to be applied to it included.
Order: how many players meet it, against how big it is.

| Order | Item | Where from | What the public pages say | Size |
|---|---|---|---|---|
| done | Experience Ring 70005 and 72001 to 72003, Thief's Gloves 72004 to 72006, Leader's Book 70003, Goddess Tear 70012, Lucy's Ring 70049 | the boxes of the Demon Tower and of the Biologist, the gold chest, fishing | [special-slots.md](special-slots.md) | small: the rules were built, the items were not listed |
| done | Fireworks | a merchant sells them | [fireworks.md](fireworks.md) | |
| done | White Flag 70008 | the gold chest | [visibility.md](../world/visibility.md) | medium |
| done | Book of Forgetfulness 70037 | the boxes of the data may now list it | below | medium |
| done | Fugitive's Cape 70048 | the boxes may now list it | worn: the rank shows as neutral ([special-slots.md](special-slots.md)) | |
| done | Fruit Cake 50022 | a seasonal event item | fills the running stamina ([running-stamina.md](../characters/running-stamina.md)) | |
| done | Silk Bundle 72007 to 72009 | nothing here gives it | opens a private shop, as 71049 (`Game:PrivateShops:MoreKeptItems`) | |
| done | Horse Medal 50050 | a quest | handed to the Stable Boy | its double-click says who takes it |
| - | Duel manual 70031 (no type) | monster drops | no public page says what it does | none until one does |

The clam 27987 and the live fish open once the realm has their groups in `special_item_group.txt`: that is data, not code. Refine scrolls, the bonus items, baits,
potions, brews and boxes with a group work.

### The Book of Forgetfulness (built)

| Rule | From |
|---|---|
| one point off the class skill the book names (socket 0), and the point is free again | public wikis, English and German |
| not for a skill that is a Master or above | German wiki, "Buch des Vergessens" |
| a skill not learned, not his, or one that points do not raise: refused, the book is kept | ours |
| a book that is made with no skill gets one of the class skills, each as likely | ours |

## The scroll of return (built)

USE subtype 1, first value 2 is one scroll for both ways. Values 3 and 4 (life, incarnation) stay "nothing yet".

1. **First use: it marks.** The scroll stays in the bag and keeps the place in its own sockets: socket 0 is a sign (`PlayerEntity.ScrollMarkSign`, a number no table has),
   sockets 1 and 2 are the x and y of the place as the world has them. Sockets that are not the sign are no mark (a table or a bad item cannot make one), and the use marks the scroll over them.
   A stack splits one off to the first free place and marks that one; with no room it says so and does nothing. A marked scroll never joins a stack (it has sockets).
2. **Second use: it returns.** It asks the questions of the town scroll (`WhyNotTravel(afterFight: true)`, the price lock), uses up the scroll and travels to the mark; the scroll is gone with its mark.
   Refused (told, kept): inside a copy, in a match, on a map nobody may enter, or on an only-copied map. A mark on a place that is on no map says so and is cleared: the scroll is plain again.
3. **Where it lives.** In the item, so it goes with it into storage, a trade, the market and the database, with no column on the player and no migration. Nothing reads these sockets as stones (only
   weapons and armour take stones) and nothing but the use writes them; the client sends only the use.
4. **For the client:** a scroll is marked when socket 0 is `0x4D41524B`; sockets 1 and 2 are the x and y (world units) of the place, to show on the item.

Tests: `ReturnScrollTests` (mark, relog, return and used up; a stack of three; a mark of its own for each; sockets of nobody's making; a place that is gone), `TradeTests.AMarkedScroll_ArrivesWithItsMark`, `ReturnScrollMarkTests`.

## Adding one

1. Give the item a rule in `ItemUseHandler` (or its own handler) and add its `apply` to `ItemEffects.AbilityUpIsBuilt` or `MallIsBuilt` when it is a lasting effect.
2. A lasting effect is an affect: it has to count in the stats (`GetPoint`, `AffectChanged`), and it is saved and put back at login with the time left (`AffectsToSave`).
3. A test for it, and one E2E that uses the item and logs in again (`ItemEffectsTests`).
