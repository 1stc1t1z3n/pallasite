# The Alchemist: old equipment into Energy Fragments

Status: **built** (AL-1, the old pieces; AL-2, the Energy Crystal, section 7). Owner of the code: `gameplay-engineer`. Section 7 of [client-systems.md](../client/client-systems.md) has the energy bar; this page is the person, what he does with old pieces, and the crystal.

Every number says where it is from:

- a language code and a page name: that page of the official wikis (`https://<language>-wiki.metin2.gameforge.com`), read on 27 December 2026. The Alchemist's own page is `Alchemist (Energy System)` in English and `Alchemist (Energie System)` in German;
- **our choice**: no page has it, and we picked it;
- **no public source**: no page has it, and we did not need to pick, or we say what is missing.

He is not the guild's Alchemist, who smelts ore (en `Alchemist (Guilds)`; ours is in [mining.md](mining.md)).

## 1. What the original does

| Subject | Rule | Source |
|---|---|---|
| Where he stands | Joan 660, 734; Pyungmoo 292, 812; Yongan 622, 511; Cape Dragon Fire 618, 1133; later also Dong Gwang Plain 569, 714 and the Bazaar | en, de `Alchemist`. Greek and Italian say 641, 511 in Yongan |
| Since when | July 2012 | cz `Alchymista`: 25 July; it `Energia`: 24 July |
| What he takes | Weapons, armours, helmets, shields, shoes, bracelets, necklaces and earrings of level 35 or more | cz `Alchymista` has the whole list; de `Energiesplitter`: weapons, armour, jewellery; en `Energy Fragment`: "armours or weapons" only |
| How | The piece is dragged onto him | de `Alchemist`, de `Energiesplitter` |
| What it costs | No page names a price for this step | **no public source** for "free"; we read the silence as free |
| The player's level | 35 | de `Energiesplitter`, en `Energy System` |
| What he gives | 1, 2, 3, 4, 6, 8, 10 or 15 Energy Fragments | tr `Enerji Sistemi`; "up to 15" on every other page |
| It can fail | The piece is lost and nothing comes | hu `Energia rendszer`, it `Energia`, nl `Energie Systeem`, pl `System Energii` |
| The chance | Better for a better piece | en `Energy System`: "quality"; de `Energiesplitter`, pl `System Energii`: its level. **No public source** for any percentage, nor for the amounts by level |
| Does the +0 to +9 count? | | **no public source**; the pages that are exact say "level" |
| A limit a day | None is named | **no public source** |

**What else he does**

| | Rule | Source |
|---|---|---|
| Energy Crystal | 30 fragments and 1,000 yang. The first one of a character always works; later ones can fail, and the 30 and the 1,000 are lost | de `Energiekristall`, hu, nl, pl. French, Arabic and Romanian say the first is not guaranteed |
| Its strength | 1, 3, 5, 7 or 10 %, for two hours of play that only run online; from level 35 | en, de `Energiekristall`; de `Energie-System` |
| Chance of a crystal, and of each strength | | **no public source** ("a high chance to fail": it `Energia`) |
| A first talk | On the Turkish page the crystal needs a talk called "a new technique" first | tr `Enerji Sistemi` |
| Dragon Stones | Daily quest from level 30, 10 shards into a Cor Draconis, refining | en, de `Alchemist`. F2-07 and F2-08 |
| Shop | Dragon tongs, time tongs, Magic Hammer | fr `Alchimiste`, ro `Alchimist` |
| Quests of level 94, 97 and 100 | He is one of the people in them | en `Alchemist` |

**What the window looks like: no public source.** No page shows or quotes the talk. There is no window of his own in what the client has for the energy system (client-systems.md, section 7): it can only be the ordinary quest talk.

**What the fragments are for:** the steps of the weapons of level 87 to 105, the armours of 90 to 105 and the belts from level 100: 10, 15, 20, 30, 45, 65, 95, 140 and 200 for +1 to +9 (de `Energiesplitter`, pl `Odłamek Energii`).

## 2. What we build

The exchange of old pieces, in this section; the crystal and its effect in section 7.

1. The player drags one piece onto the Alchemist (`ItemGive`, CG 83, exists).
2. **He asks** (our choice: the piece cannot be brought back). One page: the name of the piece with its +, that it is destroyed, that it may give nothing. "Desfazer" and "Agora não"; Esc is "Agora não".
3. The server checks everything again, rolls once, and in one write the piece goes and the fragments come.
4. He says the result: how many, or that nothing was left.

A click on him opens his talk about the crystal (section 7); his shop, if the realm gives him one, is then a line of the same menu. Without a crystal in the file, the click opens the shop as before.

### The amounts (our choice)

Three bands by the **level the piece asks for**; the + does not count, only the level that the table gives for that +. In percent:

| Level of the piece | nothing | 1 | 2 | 3 | 4 | 6 | 8 | 10 | 15 | average |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 35 to 49 | 50 | 20 | 12 | 8 | 5 | 3 | 1 | 1 | 0 | 1.24 |
| 50 to 69 | 35 | 12 | 13 | 12 | 10 | 8 | 5 | 3 | 2 | 2.62 |
| 70 and up | 20 | 5 | 8 | 12 | 15 | 15 | 12 | 8 | 5 | 4.58 |

They keep what is public: only the listed amounts, never more than 15, and a better piece fails less and gives more. If the real numbers turn up, only the file changes.

### Texts

| Key | PT-PT | EN |
|---|---|---|
| `ask` | Isto é {0}. Se o desfizer, perde-se para sempre. | This is {0}. If I take it apart, it is gone for good. |
| `ask_2` | Pode dar fragmentos, ou não sobrar nada. | It may give fragments, or leave nothing. |
| `stones` (only when the piece holds some) | As pedras dentro dela também se perdem. | The stones in it are lost too. |
| `yes` / `no` | Desfazer / Agora não | Take it apart / Not now |
| `got` | Aqui tens: {0} fragmentos de energia. | Here you are: {0} energy fragments. |
| `failed` | Desfez-se em pó. Não sobrou nada. | It fell to dust. Nothing is left. |
| `too_low` | Volta quando tiveres o nível {0}. | Come back when you are level {0}. |
| `not_this` | Só aceito armas, armaduras e joias de nível {0} ou mais. | I only take weapons, armour and jewellery of level {0} or more. |
| `not_yours_to_give` | Essa peça está presa a ti. Não lhe posso tocar. | That piece is bound to you. I cannot touch it. |
| `no_room` | Não tens espaço para os fragmentos. | You have no room for the fragments. |

## 3. What the server checks

Twice: when the piece is given and again after the answer, because time passes in between. The client sends only a cell; nothing it says is used but that.

| Check | Rule |
|---|---|
| The person | `ItemGiveHandler` has it: an NPC on his map, within reach, the player alive and not in a match. **After the answer the distance and the map are asked again** |
| Nothing else going on | `WhyNot`: trade, shop, storage, sash window, warp, a write in flight. No new list of our own |
| The player's level | 35 (de `Energiesplitter`) |
| The same piece | By its own id, not by its cell: after the answer it must still be his, in the bag and not moved into another's hands, and as it was at the question (number, so the +, stones and bonuses) |
| Not worn | Only the bag. A worn piece is refused, never taken off by the server |
| Not held | `IsHeld`: expired, or in the sash window |
| Not bound | `Bound`, or the flag `GIVE` in the item table, is refused (our choice). Fragments can be traded, so a piece that cannot would become one that can |
| What it is | Type weapon or armour, and one of the kinds of section 1. **Arrows are refused** (our choice): they are weapons in the table, go up to level 50 and cost a few yang, so they would be fragments for almost nothing. Rods, pickaxes, costumes, belts, quest items: other types, refused |
| Its level | From the item table, 35 or more. Never from the client |
| One | Count 1 |
| The amount | One roll of the server's secure random, after the last check and not before the question. A player who leaves at the question has seen nothing and lost nothing |

**One write unit.** The piece leaves and the fragments come in the same `GrantAsync` (`Spend` the piece, give the fragments), as smelting does. A failure is the same unit with nothing given. If the write is refused, the piece stays and he says so; never a piece
gone without its answer, never both. A new `MoveReason` with one line for each change, so that the economy reports can count the pieces destroyed and the fragments made.

**A full bag** is refused before the roll. `GrantAsync` keeps the room for what comes before the piece leaves, so the piece's own cells do not count as free (`no_room`).

**A shop must not make fragments cheap.** At the start the server looks at what every keeper sells: for a piece that the Alchemist would take, it warns, with the yang that one fragment would cost. A warning, not a stop: the realm may want it.

## 4. The quest language, a table, or code?

**A table and one small class.** The quest language (ADR-011, still in review; `docs/design/quests/quest-language.md` in its branch) does not fit, and should not be stretched for this:

- `hand item to npc` names items by number. Here it is a rule about some 1,700 numbers: a type, a level, not bound.
- A payment is made once ever for each mark. This one is made again and again, with nothing saved about the player.
- An amount is a fixed number, so that the check can hold a quest to its limits. Here it is drawn from a table by the level of the piece.

It fits his **first talk** and the quests he takes part in, later.

The file `alchemist.json` in the data folder, as `mining.json`: none by default, and then nobody takes anything. Numbers below are invented:

```json
{ "npcs": [ 9001 ], "fragment": 27500, "playerLevel": 35,
  "amounts": [ 1, 2, 3, 4, 6, 8, 10, 15 ],
  "bands": [ { "fromLevel": 35, "percent": [ 20, 12, 8, 5, 3, 1, 1, 0 ] },
             { "fromLevel": 50, "percent": [ 12, 13, 12, 10, 8, 5, 3, 2 ] },
             { "fromLevel": 70, "percent": [ 5, 8, 12, 15, 15, 12, 8, 5 ] } ] }
```

What is missing to 100 is the failure. The start stops with the line at fault if: a band has another count of percentages than `amounts`, a sum is over 100, a percentage is negative, the levels do not rise, an amount is 0 or more than one stack, or the fragment or a
person is not in the tables.

## 5. Tests

**Unit** (`AlchemistRulesTests`)
- The roll: every edge of every band, from the first value to the last; the shares of the file come out over all 100 values.
- The band by level: 34 is refused, 35, 49, 50, 69, 70 and 250 go where the table says.
- The kinds: each of the eight accepted; arrow, rod, costume and an ordinary item refused.
- The file: a good one, and one bad one for each fault above. The warning for a keeper that sells an accepted piece.

**Save** (beside the smelting's, `ItemDropPersistenceTests`)
- A refused write: the piece is still there, no fragments, and a relog shows the same.
- A failure that is saved: the piece is gone after a relog.

**E2E** (`AlchemistTests`, headless; fixed seed)
1. Gives a level 50 sword, answers yes: the sword is gone, the fragments are in the bag, both still so after a relog.
2. A roll that fails: the sword is gone, the line is said.
3. "Agora não", Esc, and leaving the game at the question: nothing changed.
4. At the question he drops the piece, wears it, puts it in a trade, or walks away; then yes: refused each time, nothing lost.
5. Two answers, or the same piece given twice quickly: one roll, one piece gone.
6. A bound piece, a level 34 piece, a stack of arrows, a level 34 player: the line, nothing changed.
7. A full bag.
8. No file: the piece stays, nothing is said. A click still opens the shop.

No packet changes, so no byte test.

## 6. Brief for the engineer

**AL-1. The Alchemist takes old pieces.** Owner `gameplay-engineer`, size **S**. Depends on nothing.

- Copy the shape of `Mining/`: a file read and checked at the start (`MiningFile`), pure rules (`MiningRules`), and the unit of `SmeltAsync` without the stone and the yang.
- The question is a `[Quest]` class like `GuildManagerQuest`, with `RegisterNpcGiveEvent` and `ChoiceAsync`. `ItemGiveHandler` already sends there what nobody else takes, so it should need no change.
- Accepted when: the tests of section 5 pass, the operator's page exists in `docs/guide/configuration/` with an invented example, and `security-engineer` has read it (it touches items).

**AL-2. The Energy Crystal.** With F2-13, size **S** on top of it: 30 fragments and 1,000 yang for a crystal, the first one always, in one write unit with the mark of the first. He then needs a talk on click with a line for his shop. The chance after the first (F2-13's notes say
30 %) and the shares of the five strengths have no public page.

**Open**, for whoever may read the original's behaviour: the true tables by level, and whether he asks before he destroys. Neither stops AL-1.

## 7. The Energy Crystal (AL-2)

### Rules

| Subject | Rule | Source |
|---|---|---|
| Price | 30 fragments, from any piles of the bag, and 1,000 yang | de `Energiekristall`, en `Energy System` |
| The first try of a character | Always works. It is remembered with him | de `Energiekristall`, en `Energy System` |
| Later tries | 30 %. A failure takes the fragments and the yang | the loss: hu, nl, pl (section 1). The 30 %: **our choice** |
| Strength | 1, 3, 5, 7 or 10 % | de `Energiekristall` |
| How often each | 5, 10, 45, 25 and 15 of 100 | **our choice** |
| Time | 2 hours, in the game only | en `Energy System`, de `Energiekristall` |
| Level | 35, to make and to use | en `Energy System` |
| Piles | Crystals of one strength and time stack, to 200; other strengths never | de `Energiekristall` |
| A second one while one runs | Refused with a text, and not used up | **our choice** (no page says) |
| The pieces that count | Body, head, shoes, bracelet, weapon, necklace, earrings, shield | **our choice** |
| What counts of them | The bonuses 1 to 5. Not the 6th and 7th, the item's own values, stones or costumes | **our choice** |
| The sum | The share is of the sum of each kind over the pieces, the fraction cut towards zero: 5 and 5 at 10 % give +1, one 5 alone gives 0 | **our choice** |
| Worn changes | Count at once. At the end all of it is taken away. The limits of the game's bonuses (the speeds, the soft cap of the critical and piercing hits) apply after the share; a bonus with no limit (the strong-against ones) has none with the crystal either | **our choice** |
| What the item carries | Three fields, set when it is made: the kind of bonus (energy, 82), the strength in percent, the time in seconds | **our choice** |

The client gets the ordinary `AffectAdd` (affect 531, point 128) and `AffectRemove`; no new packet. The time left is saved with the other affects and goes on after a logout or a death.

### What the server checks and writes

- **Making:** on the answer, the person (map and reach), nothing else going on, the level, the fragments, the yang, and room for a crystal of any strength, all before the roll. Then one write unit: the fragments, the yang, the mark of the first try and the crystal. A refused write changes none of them.
- **Using:** the level, the three fields (a strength the file does not list does nothing and the item stays; the time is at most the file's), no crystal running. One write: one crystal of the pile and the affect.
- **The effect:** worked out when it starts, ends, or what is worn changes. Never on a hit.
- **Piles:** an item of the type `BLEND` stacks with one that has the same three fields. Every other item with fields stays alone.

### Texts

| Key | PT-PT | EN |
|---|---|---|
| `label` | Cristal de energia | Energy crystal |
| `offer` | Por {0} fragmentos de energia e {1} yang faço-te um cristal. | For {0} energy fragments and {1} yang I will make you a crystal. |
| `first_sure` | O primeiro sai sempre bem. | The first one always comes out right. |
| `may_fail` | Pode falhar, e então perdes os fragmentos e o yang. | It may fail, and then the fragments and the yang are lost. |
| `yes` | Fazer o cristal | Make the crystal |
| `made` | Aqui tens: um cristal de {0}%. | Here you are: a crystal of {0}%. |
| `failed` | O cristal desfez-se. Perderam-se os fragmentos e o yang. | The crystal broke apart. The fragments and the yang are lost. |
| `not_enough` | Precisas de {0} fragmentos de energia e {1} yang. | You need {0} energy fragments and {1} yang. |
| `no_room` | Não tens espaço para o cristal. | You have no room for the crystal. |

### Tests

`AlchemistRulesTests` (the share, cut towards zero and of a negative sum; the strengths; the file's faults), `ItemDropPersistenceTests` (a refused making), `EnergyCrystalTests` (headless: the first try and a failure across a relog; refusals; the effect, a piece taken off, a relog and the end; forged fields; piles on pickup, drag, split, sort, storage and trade).

