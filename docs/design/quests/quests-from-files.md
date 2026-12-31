# Quests from files

Owner: `persistence-engineer`. Status: **replaced**. The server reads no quest in JSON: a quest is a script ([ADR-011](../../decisions/ADR-011-quest-language.md), [quest-language.md](quest-language.md)), and
[writing-quests.md](../../guide/guides/writing-quests.md) says how to write an old file as one. What still holds for the scripts: section 4 (what a file may give, and what those limits do not look at), the kinds of faults that stop the start or leave a shipped quest
out (section 3, points 2 and 3), the rich texts and the packet of the window (section 5c). The rest is the record of what was built first.

Today every quest is a C# class. This page proposes the file that replaces the class for the quests that need nothing special, so that a quest is
added, changed or switched off by editing data, by hand or with the quest script (the tool that writes these files for the owner), with no build. What a file cannot say stays code (last section).

It carries what the seven quests of the first chain, the daily one (D1), QC-09 to QC-12 and the first horse need, and no more.

## 1. Where the files lie

One quest = two files with the same id, side by side:

| File | What | Today |
|---|---|---|
| `content/quests/<id>.quest.json` | the definition (this page) | new |
| `content/quests/<id>.json` | the texts, `key -> { "pt": ..., "en": ... }` | unchanged, layered per key |

`content/quests` ships with the server and is copied to `data/quests/shipped`. The realm's own files go to `data/quests/`.
A definition of the realm with the same id **replaces the whole shipped definition** (no merging of steps); texts stay layered per key, as now.

- **Id**: lower case letters, digits and `_`, up to 32 (`sino_06`). Never reused for another quest. There is no rename of a quest in the first format (the `replaces` of the texts stays, for the old ids of the saved states).
- **Fixed text keys.** `title`, `counter` and `letter.<step id>` are the names the quest page reads; a definition does not name them (there is no `title` field). `repeat` is written only when it is not `once`, and `enabled` only when it is `false`: the defaults are left out.
- **Off without deleting**: `"enabled": false` (default true) switches the quest off and keeps the saved states of its players; it is also the way to withdraw a
  shipped quest (a realm file with the same id and `enabled: false`).
- **Step id**: same alphabet, up to 24. It is the name of the state saved for the player, so it is part of the format and never changes
  (section 5).
- Unknown fields: any field the format does not name is an `error` of the check (no ignored extras; a typo must not pass).
- **`enabled` is a field like the others.** `"enabled": false` switches the quest off, and the file that says it must be right too: a faulty file stops the start whatever it says.

## 2. The definition

```json
{
  "format": 1,
  "id": "sino_06",
  "enabled": true,
  "title": "title",
  "npcs": { "captain": 20355 },
  "start": {
    "npc": "captain",
    "level": { "min": 12, "tooLow": "trial.green" },
    "after": ["sino_05"],
    "repeat": "once"
  },
  "steps": [
    { "id": "run", "kind": "all", "turnIn": { "npc": "captain", "pages": ["trial.1", "trial.2"], "left": "trial.left" },
      "steps": [
        { "id": "duel", "kind": "duel", "opponentLevel": 10, "otherAccount": true,
          "shows": { "text": "duel.step", "kind": "duel" } },
        { "id": "wolves", "kind": "kill", "monsters": [106], "count": 20, "called": false,
          "shows": { "text": "wolves.step", "kind": "monster" } }
      ] }
  ],
  "reward": { "xp": { "amount": 30000 }, "yang": 12000, "items": [{ "item": 70038, "count": 5 }],
              "pages": ["trial.rewarded.1"], "full": "trial.full", "busy": "trial.busy" }
}
```

`title` is the text key of the quest page's title (28 characters). Every text key named anywhere in the file must exist in the texts file in both languages
and keep the limits of the writing guide (line 50, button 30, `.step` 32, counter 16): the check says which.

### 2.1 Conditions to begin (`start`)

| Field | Meaning |
|---|---|
| `npc` | name from `npcs`: the NPC whose click begins it (one or more names) |
| `level` | `min`, `max` (both optional); `tooLow`: a text key shown under `min` (nothing starts) |
| `pages` | what is said when it begins: a list of pages, a page is one text key or a list of keys (at most 6 lines), the player pressing Next between pages. **The offer is not a step**: nothing is saved until he accepts, and the first step is the one he is in after it |
| `empires` | list of 1 to 3; empty: any |
| `classes` | `warrior`, `ninja`, `sura`, `shaman`; empty: any |
| `after` | quest ids that must be `done` |
| `repeat` | `once` (default), `daily` (open again at the daily reset, `Game:Quests:DailyResetTime`, 06:00 Lisbon). A `daily` quest never saves `done`: after the round it saves `rest` and the flag `day` (the number of the quest day). `rest` is open again when `day` is lower than today. A player saved as `done` by a version where the quest was not daily has no `day`: at his first load the engine reads `done` as `rest` with `day` = today (he is open again tomorrow) and saves it in one change |
| `serverFlag` | optional `{ "name": ..., "min": n }`: the realm's flag (QM-09) must be at least n |

The NPC is answered as soon as the conditions hold; the quest before it on the same NPC must be silent after its end (the same-NPC rule of the chain page).
That rule becomes a check: two definitions that begin on the same NPC with overlapping conditions are a `warning`.

### 2.2 Steps

A quest is a list of steps in order. A step of kind `all` holds steps that are done side by side, in any order (M6: a duel and twenty wolves).
There are no other branches: a choice in a dialog sets a flag, and a later step can say `"onlyIf": { "flag": "path", "equals": 1 }`
(or `"classes"`, `"empires"`). That is the whole of the expressions.

| `kind` | Fields | Done when |
|---|---|---|
| `talk` | `npc`, `pages`, optional `choices` | the pages were read (and the choice made) |
| `kill` | `monsters` (kinds that count together, on top of `Game:Quests:SameMonster`), `count`, `own` (only his own kills; default: party mates in range count), `called` (count the monsters a boss called; default false), `party` (`{ "min": 2 }`: at least so many take part) | `count` kills |
| `deliver` | `npc`, `item`, `count` | that many of the item were dragged onto the NPC. The client drags a stack with a count of 1, so the server takes **what the step still lacks from that stack**, `min(stack, lacking)`, whatever count the packet carried; the amount is reserved in the counter before the first await and given back if the take is refused (one write unit) |
| `partyKill` | `monsters`, `members` (2 to 8) | the monster fell with the player in a group of at least `members` that are online, alive, near it and took part (a kill alone counts nothing; a group that hit it counts, so groups do not queue for one stone) |
| `buy` | `item`, optional `tell` | the item was bought at any shop (the event comes after the shop took the yang). With `auto`, `tell` is a chat line said when the quest moves on |
| `equip` | `gives` (the item for each class), `missing`, `lost`, `pages`, `full`, `busy`, `flag` | the item of his class was put on. While it is not: `missing` if he holds it, once more the item (the `flag` marks it, in the unit of the gift) if he has none, then `lost` (buy one) |
| `duel` | `opponentLevel`, `otherAccount` | a duel ended against such a player (won or lost) |
| `arrive` | `place`, `radius` | he stands at the place (a name, see below) |
| `level` | `min` | he reached it |
| `use`, `equip`, `buy`, `skill` | `item` or `npc` where it applies | the event happened (M2, M3) |
| `wait` | `seconds` | the time passed (saved as a time, not a timer) |
| `all` | `steps` | every inner step is done |

- **A drop only for the quest** is `"drops": [{ "monsters": [103, 104], "item": 30028, "percent": 20, "max": 5 }]` on **any** step (M4: a `deliver` step whose claws drop only while it runs). The drop is for the player who has the step.
- **A place is a name**, `"place": "field_edge_1"`, and the realm gives it its map, x, y in `Game:Quests:Places`. The public files never carry a coordinate of a realm.
- **A time limit** is a field of any step: `"limit": { "seconds": 600, "text": "late" }`; when it runs out the quest goes back to the start of that step.
- **A step by level** (D1: the monster depends on the level when it is accepted): `"monstersByLevel": [{ "max": 12, "monsters": [105, 109] }, ...]`, chosen once when the step begins and saved as the flag `kind` in the same change as the step.
- **What a step shows**: `shows` is `{ "text": key, "kind": "monster|item|person|duel|place", "total": n, "arrow": name, "sub": key }`. `text` ends in `.step`; `sub` is an optional second line of the step (what the monsters drop, for example), a text key like the others; `total` defaults to the count (1:
  no number); `arrow` is an NPC name or a place name. This is what the quest page (`QuestSteps`) and the arrow take, so no quest writes it in code.
- **Dialog pages**: a text key is **one line** (as today: one key per line, layered per key). `pages` is a list of pages, and a page is one key or a list of keys (`["smith.1", "smith.2"]`: the lines of one window, at most 6). The check counts the letters of each line (50) and the lines of each page. A page with choices is `{ "text": key, "choices": [{ "text": key, "set": { "path": 1 } }] }`. A page that is
  too long for one window is split by the server at `[ENTER]` as today.
- `turnIn` on a top-level step is only `{ "npc": name }`: who takes the step in. What is said while a part is not done is **on the part**, which knows what it counts: `left` on a `kill` or `deliver` (a text with `{0}` = what is left) and `missing` on a part with no count (a duel). They are said in the order of the parts.

### 2.3 Rewards (`reward`, and on any step the same object)

| Field | Meaning |
|---|---|
| `xp` | `{ "amount": n }` or `{ "percentOfMissing": p }` (D1: part of what the next level still needs) |
| `yang` | number |
| `items` | `{ "item", "count", "classes": [], "paths": [] }`; an item with `classes` (and, for a class that has two ways, `paths`) is paid only to a player of that class and path: M4's weapon is paid by class and path, and the player does not pick. `choose: true` on the list: the player picks one of the items that fit him (the window shows the rest as not for him) |
| `serverFlag` | `"sino_tocado_{empire}"`: a number of the server that goes up by 1 (lower case letters, digits and `_`, 32 at most); `{empire}` is his kingdom |
| `notice` | `{ "text": key, "scope": "map", "perMinute": 1 }`: a line to the players of the map, merged to one per minute |
| `pages`, `full`, `busy` | what is said when it is paid (`pages` is a list of pages exactly as `start.pages`), when the bag has no room, and when the reward cannot be written now |

A quest can pay in the middle (the first quest does), so a reward may be on any step.

A reward is one write unit with the step and the server flag: all or nothing, as `CompleteAsync` is today. A full bag leaves the step where it was.

## 3. Rules of a file

0. **A check of one file runs against the whole folder**: `after` that names a quest that does not exist or is off, two quests that begin on the same NPC with overlapping conditions, a circle of `after`, a text key that is not in the texts file. A step id that the version in use saved and the file drops without a `stateAliases` entry is a `warning` when the check is given the server's data folder (`--data`).
1. **Checked at the start** and by `Pallasite.Game --check-quests <folder|file> [--data <folder>]` without starting the server. It reports **every fault at once**, as a JSON array of the shared shape of the content checks (`Pallasite.Game.Content`: `file`, `pointer` (JSON pointer), a stable `code`, `severity` `error`|`warning`, and a `message` in English that names the field, the value found and the limit, so a person or the quest script can act on it), and exits 1 on an
   `error`. With `--data` it also checks that the items, monsters, NPCs and places exist, and applies the start's rules that read the realm's files (what the shops sell, the guards and prizes of the dungeons, the people of the teleporters, the shipped quests in `quests/shipped`); what only a running server can check is one `not_checked` warning. The checks read files with the shared safe reader (strict UTF-8, no control character, depth, a name twice in one object, size, path inside the folder). The server logs the hash of each file it runs. `--config <file>` takes the limits, the places and the periods from a realm's settings; `--help` lists the options.
2. **A fault stops the start**, as for the dungeons: a faulty, unreadable or doubled file, a limit passed, a text key that is not in the texts, or an `after` that names neither a file nor a quest of the server, stop the server with **every fault at once** (the first twenty in the message, all in the log). Nothing runs in the place of a quest that is wrong: no fallback to the shipped file. Only `"enabled": false` switches a quest off, and that file must be right too. The checks that need the realm's data run once, at the end of loading, when the items, monsters, texts, teleporters and dungeons are read.
   **One exception, for the shipped files only:** a shipped file whose people, monsters or items the realm's tables do not have, or whose prizes the realm's shops pay too much for, is not for this realm: that quest is left out, one line in the log names the quests left out and why, and the start goes on. A quest that comes `after` one left out is left out too, in the same line. What a quest left out would drop is not bound. A realm's own file gets no such leave: it was written for these tables, so any fault stops the start.
   **What a quest drops is bound by the server**, not by the table: after the checks, the server sets the flags against giving, selling, storing, a private shop, the market and dropping on the ground on the item in its own table in memory (one line in the log lists the items). Destroying such an item stays allowed. A quest that is switched off binds its drops too: taking its file away frees them. The prizes of a quest are not bound. The danger is a typo that binds an ordinary item for everybody, so a drop that a shop sells, that the prize of any dungeon (one that is off too) or another quest's prize or delivery names (one exception: the delivery of a quest that drops the item itself with the same mark and that is never open at the same time, because one comes `after` the other and neither is done again), or that a drop table, a chest or a craft names (refining with its scrolls and what the smiths raise, brewing, the jewellery ores, the Alchemist's fragment and crystal), is an ordinary item of the realm: a fault of the realm's tables for a shipped file (the quest is left out, with those after it, and nothing is bound), a fault of the file for a realm's own (the start stops). What is NOT compared: events and rewards of plugins, which this server does not list: whoever adds such a source adds it to the comparison. A table that lacks the flags is only a note of the check. A listed piece that the market or a private shop holds when the flags arrive is not sold, and the market's end job returns the listings of such items to the box of their sellers once after the start. Every way out asks its flags from one place (`WayOut`), and a test holds each against what the server binds.
3. A realm's file wins over the shipped one with the same id; both are checked, and the log says which one is in use.
4. **Loaded at the start only.** A change needs a restart (no hot reload: players in the middle of a quest would see steps change under them).
5. No scripting, no expressions beyond section 2.2, and a file may have at most 12 steps, 6 inner steps and 64 KB.

## 4. What a file may give, and what it may touch (security)

A tool or a person writes these files, so everything that gives is limited by options of the realm, and **a missing option means the safe default** (the zero or the smallest). A value over a limit is the check's `error`
`over_limit`; the quest stays off, with a line that names the quest, the field and the limit. To give more the realm raises the option on purpose. Every number is clamped again when it is paid.

| Option `Game:Quests:Limits:` | Guards | Default |
|---|---|---|
| `MaxYang`, `MaxYangDaily` | yang of one reward (in a quest that begins with an item and `repeats`, with what a shop pays for its items); of one round of a daily quest or of one that is once `each time`, all its payments together, with what a shop pays for their items. In a period shorter than a day, an `each time` round has the part of it that the period is of a day | 100,000 / 20,000 |
| `MaxExperience` | experience of one reward: an amount above it is an error, a part of what the player misses, or of what a level needs, is paid up to it. At the last level such a part is 0 | 1,000,000 |
| `MaxYangRepeating`, `MaxExperienceRepeating` | in place of `MaxYang` and `MaxExperience` in a quest that comes again (`daily`, `repeats`, `each time`); without them, the same as those (our choice: a realm can pay a once-only quest more without raising what comes back) | as `MaxYang` / `MaxExperience` |
| `MaxExperiencePercent`, `MaxExperiencePercentDaily` | the part of the missing experience, or of a level's, in one reward; in one round of a daily quest or of one that is once `each time`, as above | 50 / 10 |
| `MaxItemCount` | count of one item in one reward: at most one stack, no sockets, no bonuses, no refining. 200 because a stack of ammunition (arrows) holds 200, and a reward of one full stack must be possible; it also stops a file from giving many stacks of anything | 200 |
| `MaxItemsPerReward`, `MaxDropPercent`, `MaxDropPercentWithoutBring` | items of a reward, `drops` percent, the same when no hand-over of the step asks for the item | 6 / 100 / 25 |
| `MaxDropsPerStep` | `drops` entries on one step (one entry lists 20 monsters at most) | 4 |
| `ItemsNeverGiven`, `NpcsNeverUsed` | lists the realm may **add to, never shrink**: the engine has a built-in minimum (money and bank items, items flagged not for quests; NPCs with a duty of the system such as portals, guild, bank), and the option adds to it. Shops may talk | built-in / built-in |

Every limit is an `error`. The limits of a daily quest count one round of that quest; two things are not looked at: a fixed amount of experience in a daily quest is held by `MaxExperience` only, and what several daily quests give together is not added up. A notice is said once a minute at most, for each quest and map.

- **Paid once, always.** Each step that pays has a saved flag `paid_<step id>` (and the quest `paid_quest`), checked and set in the same write unit that pays: no loop, order, change of file or time limit can pay twice. **A step already left counts as paid**: a player who is in a step after it (today's players of the first chain, for instance in `hunting`) is read as having its mark, so a file that adds a payment to an earlier step never pays him again.
- **`drops`** are limited as above, give only to the player who has the step, only from monsters in the step's list, and never an item of `ItemsNeverGiven`; the item of a drop must stack or the step's `max` is at most one stack.
- **One namespace for names.** Inside a file the step ids, flags, choices, NPC names and place names are one list of words (`[a-z0-9_]`, up to 24): no word is two things (`duplicate_id`), and none is reserved (`done`, `rest`, an id that begins with `paid_`).
- **`choices` set only flags that the file declares as choices** (`"choices": ["path"]` at the top), never a counter or a step name. `onlyIf` that is false: the step is skipped and counts as done. 
- **`deliver`** takes the item from the bag only, near the NPC, while the step runs; an item that the quest itself gave cannot be delivered back. `choose` is an offer the server keeps, answered by its index.
- **A file** is read only from inside the quests' folder, with size and depth limited before it is parsed, UTF-8, no duplicate names; at most 200 files. The check needs no database or keys and writes nothing.

## 5. Players in the middle of a quest when the file changes

The saved state is the name of a step (and the flags of the inner steps, named by their step ids). So:

- A step id that still exists: the player goes on where he was. Counters are flags and stay.
- A step that no longer exists: the definition may say `"stateAliases": { "old_step": "new_step" }`, and only to a step that exists, never to an earlier step that pays and never to `done`. Without it the state is **kept untouched** and the quest is
  inactive for that player, with one Warn in the log per login; nothing is lost and nothing is paid. Putting the alias back brings him on.
- A flag that no step names is ignored (and kept).
- A quest that goes away: its states stay in the database (the same as today).

A step id is never renamed; to drop one the file uses `stateAliases` (the check warns when a saved step id is gone).

## 5b. What is saved, and the format's number

The state of a quest from a file is the same `QuestState` as today: the name is the id of the **top-level step** the player is in (or `""`, `done`, and for a `daily` quest `rest` after the day it was done), and the flags are
named by the **step's `flag`** (default: the step's id) for counts, and by fixed names for the marks: the choices, `paid_<step>`, the chosen monster (`kind`) and the saved day (`day`). The states a class saves today are the ones the file
version must load: each quest that moves has a test that loads every state its class can save (name and flags) and plays on from it. The names `""`, `done`, `rest` and `quest` are reserved, and so is every id that begins with `paid_`; no step has them.

**One rule: the state and the flags of a step change together, in one write unit.** Moving to a step sets the flags the step starts with (its counter at 0, the chosen monster, a mark) in the same call that moves the name (`QuestState.TryTransition(from, to, flags)`): one change is raised, so a reader, a save or a kill that comes in between sees the old step or the new one with its flags, never the new name without its flags. The engine does it for every `start`, step change and reward (`alongside` is the same unit); a limit that would be passed changes nothing. Found by a test that read the state between the two writes of a class that did them one after the other.

The file has `"format": 1`. A server reads its own format and older ones; a file of a newer format is an `error`. The command that rewrites the files of an older format comes with the second format, not before. The decision is
recorded in [ADR-010](../../decisions/ADR-010-quests-from-files.md).

## 5c. Rich texts

A text says what is important by **meaning, never by colour**. The marks are a **closed table**; a mark that is not in it is an `error` of the check, and a person or a tool writes the text, not the colour.

| Mark | Shows | Needs to exist |
|---|---|---|
| `{item:70038}` | the item's name in the player's language | the item |
| `{monster:106}` | the monster's name | the monster |
| `{npc:captain}` | the name of the NPC (a name from `npcs`) | the NPC |
| `{place:field_edge_1}` | the place's name | the place, in the realm's options |
| `{count:wolves}` | the number the step `wolves` asks for, so that text and quest cannot disagree | the step |
| `{key:skills}` | a key of the game's settings | one of a closed list |
| `*word*` | a strong word or number | |

**Numbers are digits in every text** (amounts, levels, times, distances: "Abate 20", "Slay 20"); only the article "um"/"uma" and an idiom stay words. **No text names a command or a key to type**: a player does everything through the interface, and the check refuses a text with a word that begins with `/` and a letter. `{key:skills}` stays for the real keys of the client's settings and shows the player's own key.
| `{p}` | a new paragraph inside a page (the window wraps by itself and joins the lines of a page with a space; the original client still gets the lines as they are) | |

- **Words of one's own**: `{monster:106|Lobos Cinza}`, `{item:30028|Garras de Lobo}` (a count has none: `{count:wolves}` is always the number the step asks for, in digits). The name in the data is singular and a sentence may need a plural, and each language has its own text, so each writes its own words. Without them the name from the data is used. The check **warns** when the words and the name have no letters in common (a typo or the wrong thing).
- **An escape**: `{{`, `}}`, `{|}` and `{*}` show `{`, `}`, `|` and `*` as plain signs.
- **Arguments are read once.** The text is parsed at the start into pieces (text, mark, words); nothing the player or the data sends is ever parsed as a mark, and a name that holds a mark is shown as plain text.
- **What goes to which client.** To a client that knows our newer packets a mark goes as its **kind and id** (`item`, 70038), so that it draws the colour, the icon, the rarity and the hint itself; to the original client the plain name in the player's language (words of one's own when given), with `*strong*` as the plain text. The limits of letters count the text as shown, with the longest name of the kind; the check does the sum with each language.
- **Fallback**: when the thing cannot be found when it is shown (a mark that passed the check and then lost its item), the player sees the words of one's own, or the id as a plain number; the server logs it once and never fails the page.

Two blocks are not written as text: **what is asked** (from the steps) and **the prizes** (from `reward`), sent as data to the window in a packet of ours beside `QuestSteps` (with the same rules: asked once per login or warp, answered once, an ask before there is a player ignored, an empty list when there is nothing) that the original client never gets:

- **Head**: the title, the speaker, the level asked for, the page `x` of `y`, and the state (offered, running, ready to hand in).
- **Each step**: kind, text, done, total, and its optional second line (`sub`).
- **Prizes**: experience, yang and the items with count. For `choose` the list of items with the classes (and paths) of each one and whether **this player** may take it; the rest are shown as not for him.
- **Which answer accepts and which refuses.**
- **It shows what will be paid.** The packet is built from the same compiled reward that the paying code uses, never from the text, so the window cannot promise something else than what is paid: a test compares the two for each quest.

The marks were worked out with the art director (the window's needs, not its look).

**The packet of the window (server to client, header `0xEE`; the same `0xED` ask opens both).** One per page shown or changed: quest index(2), state(1: 0 offered, 1 running, 2 ready), page(1), pages(1), quest id (text 33), level asked(2, 0 none), title(text 33), speaker(text 33), body (length 2 + UTF-8 bytes with the marks as tokens: `0x01` kind(1) id(4) words(len 1 + bytes) `0x02`, `0x03` strong on/off, `0x04` paragraph; kinds item 1, monster 2, npc 3, place 4, count 5, key 7), steps (count 0..6; per step kind(1), done(2), total(2), text(33), sub(33)), prizes: experience(4), yang(4), choose(1), count(1, 0..6), per item vnum(4), count(2), fits(1), classes mask(1), paths mask(1). The client has the names of items and monsters by vnum, so `words` is empty for them; for the other kinds the server fills `words` in the player's language. There is no new answer packet: Accept is answer 0 of the page, Not now answer 1, Take the reward answer 0 of the turn-in page, and a chosen prize is its index in the `choose` list; an index not offered is ignored.

## 6. What stays code

A quest that needs more gets its own step kind: the engine's kinds sit behind an **internal** `IQuestStepKind` (a name, the fields it reads from its JSON object, the events it listens to), and it becomes public only when a plugin needs it. Such a quest is then written in
a file like the others. What does not become a file: the dungeons' own logic (waves, bosses, keys), mini-games, the horse's first quest until the engine can carry it, and any step
whose rule is a calculation. The reason is the same for all: a file has no loops and no state of its own, so a thing that needs them is a program, and a program has to be reviewed and
tested as one.

## 7. What moves first

First PR: `talk` (with choices), `kill`, `deliver` (with `drops`), `duel` and `all`, the `daily` repeat, `monstersByLevel` and `percentOfMissing`, for M1, M4, M6, M7 and D1. Second PR: `arrive`, `level`, `use`, `equip`, `buy`, `skill`, `wait`, the time limit and `choose`; M2, M3 and M5 move with it. They move
one by one, with their E2E tests unchanged (that is the proof), after a saved state of today is loaded by the file version. The C# class of each is deleted when its test passes.

## Rule: a running quest always has a step to show and a person to go to

- Every step that is not `all` has `shows` (the line of the quest panel while it runs); a missing one is a `missing_field` fault at start and in `--check-quests`.
- Every top-level step (except `deliver`, whose hand-over is the turn-in) has `turnIn.text`: the last line of the panel once all of the step is done ("go back to ..."). The engine adds it on its own.
- The arrow needs no word in the file: the giver while the quest is offered, the `turnIn` person while it runs.
- A `deliver` step counts handed over plus carried (at most its total); it is done only when handed over.
- Other fields: `start.flags` (flags set at the start), `reward.serverFlag` (`{empire}` allowed), `reward.notice` (`text`, `with`; once a minute per map).

## M1 as a file: the `talk` step, items given in the middle, a text for each map

- `talk` (top-level): done by the click that takes it in, on the `turnIn` person. It needs `shows` (kind `person`). It has no `turnIn.text`.
- A top-level step that is not the last may have `gives` (items, with class and path as in a reward), `pages` (said after the hand-in) and `full`/`busy` (said when the bag has no room or the player is busy; needed with `gives`). The last step has none of these: the reward gives and says them.
- `where` (any top-level step): a text key said after the `left` line. A key ending in `.{map}` (`guard.where.{map}`) is read as `guard.where.<map name>`, and as `guard.where` where the map has no text of its own; only the plain key must exist in the texts. The same key can sit in a page.
- Not in a file: the "not now" answer of the class quest's first page (the Captain's pages begin the quest), and the lines of a finished quest (a done quest is silent).

## The offer asks, the window shows the page, the arrow waits for the step

- `start.ask` (default true): the first pages end with "Accept" / "Not now" and the quest begins only on Accept. `"ask": false` begins it at once. `accept`, `notNow` and `declined` name the texts of the two answers and of the refusal; without them the server's own (`Texts.Quests`) are used.
- A client that asked for the quest window gets a page before the lines of each page: Offered (with the prizes) for the start pages, Running for a step's pages, Ready (with what was paid) for the reward pages.
- The arrow: over the giver while the quest is offered and the level allows; nothing while a step still counts; over the `turnIn` person when the step is done. A person on another map than the player's has no arrow until the player is there (our choice).

## Review round on the start and the market

- Accept asks again what the offer asked (the level, the quests before, and for a daily quest that the day is still open) before the quest begins.
- The market's look at the bound pieces waits until the quests bound their items (`QuestBinding`), and is marked done only after it succeeded.
- Two files that set the same `reward.serverFlag` (a name with `{empire}` counts for each kingdom) are a warning at the start and in `--check-quests`. No class quest uses a server flag today, so there is nothing to compare with.

## Steps that move on alone, and what an NPC repeats

- `auto: true` on a top-level step (not the last) moves the quest to the next step as soon as the step's own events are done, with no NPC to turn it in to (a purchase, a kill by a group, an item put on). The state names are the step ids, so a player saved by a class that wrote the same names plays on.
- `where` on a step is one text key or a list of them (up to 6): said by the NPC after `left`/`missing` while the step is not done. A key ending `.{map}` has a line for each map.
- `reward.late` is `{ "below": 5, "text": key }`: one more line after the paid pages for a player under that level.
- M2 (`buy`, `talk`, `equip`, `talk`) and M5 (`partyKill`, `talk`) are files; their classes are gone. Once a file quest is done its NPC is silent for it (the classes said one more line).
