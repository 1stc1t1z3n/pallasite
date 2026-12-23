# Quests from files

Owner: `persistence-engineer` (proposal, for the tech-lead's review before anything is built). Status: **draft**.

Today every quest is a C# class. This page proposes the file that replaces the class for the quests that need nothing special, so that a quest is
added, changed or switched off by editing data, by hand or from the back office's editor, with no build. What a file cannot say stays code (last section).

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
- **Off without deleting**: `"enabled": false` (default true) switches the quest off and keeps the saved states of its players; it is also the way to withdraw a
  shipped quest (a realm file with the same id and `enabled: false`).
- **Step id**: same alphabet, up to 24. It is the name of the state saved for the player, so it is part of the format and never changes
  (section 5).
- Unknown fields: a field that starts with `x-` is ignored (the editor keeps its own data there). Any other unknown field is an `error` of the check.
- The JSON schema is `content/quests/quest.schema.json` (draft 2020-12, beside the files); the editor and the check use it.

## 2. The definition

```json
{
  "$schema": "./quest.schema.json",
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
| `empires` | list of 1 to 3; empty: any |
| `classes` | `warrior`, `ninja`, `sura`, `shaman`; empty: any |
| `after` | quest ids that must be `done` |
| `repeat` | `once` (default), `daily` (open again at the daily reset, `Game:Quests:DailyResetTime`, 06:00 Lisbon). For a `daily` quest `done` means "done on the day saved"; a quest finished before it was `daily` and with no saved day counts as done today |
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
| `deliver` | `npc`, `item`, `count` | that many of the item were dragged onto the NPC (taken by the server's own count, a partial handover is kept) |
| `duel` | `opponentLevel`, `otherAccount` | a duel ended against such a player (won or lost) |
| `arrive` | `place`, `radius` | he stands at the place (a name, see below) |
| `level` | `min` | he reached it |
| `use`, `equip`, `buy`, `skill` | `item` or `npc` where it applies | the event happened (M2, M3) |
| `wait` | `seconds` | the time passed (saved as a time, not a timer) |
| `all` | `steps` | every inner step is done |

- **A drop only for the quest** is `"drops": [{ "monsters": [103, 104], "item": 30028, "percent": 20, "max": 5 }]` on **any** step (M4: a `deliver` step whose claws drop only while it runs). The drop is for the player who has the step.
- **A place is a name**, `"place": "field_edge_1"`, and the realm gives it its map, x, y in `Game:Quests:Places`. The public files never carry a coordinate of a realm.
- **A time limit** is a field of any step: `"limit": { "seconds": 600, "text": "late" }`; when it runs out the quest goes back to the start of that step.
- **A step by level** (D1: the monster depends on the level when it is accepted): `"monstersByLevel": [{ "max": 12, "monsters": [105, 109] }, ...]`, chosen once when the step begins.
- **What a step shows**: `shows` is `{ "text": key, "kind": "monster|item|person|duel|place", "total": n, "arrow": name }`. `text` ends in `.step`; `total` defaults to the count (1:
  no number); `arrow` is an NPC name or a place name. This is what the quest page (`QuestSteps`) and the arrow take, so no quest writes it in code.
- **Dialog pages**: a text key is **one line** (as today: one key per line, layered per key). `pages` is a list of pages, and a page is one key or a list of keys (`["smith.1", "smith.2"]`: the lines of one window, at most 6); the editor shows a page as one block and writes the keys. The check counts the letters of each line (50) and the lines of each page. In the schema a field says if it holds a line or a page. A page with choices is a page with `choices` is `{ "text": key, "choices": [{ "text": key, "set": { "path": 1 } }] }`. A page that is
  too long for one window is split by the server at `[ENTER]` as today.
- `turnIn` on a step: the NPC and the pages where it is handed in, and `left` (a text with `{0}` = what is left) when it is not done yet.

### 2.3 Rewards (`reward`, and on any step the same object)

| Field | Meaning |
|---|---|
| `xp` | `{ "amount": n }` or `{ "percentOfMissing": p }` (D1: part of what the next level still needs) |
| `yang` | number |
| `items` | `{ "item", "count", "classes": [], "paths": [] }`; a list with `classes` is the item of that class (M4's weapons); `choose: true` on the object: one of them, by the player's choice |
| `serverFlag` | `{ "name": "sino_tocado_{empire}", "add": 1 }` (the name must begin with one of `FlagPrefixes`); `{empire}` is his kingdom |
| `notice` | `{ "text": key, "scope": "map", "perMinute": 1 }`: a line to the players of the map, merged to one per minute |
| `pages`, `full`, `busy` | the lines said when it is paid, when the bag has no room, and when the reward cannot be written now |

A quest can pay in the middle (the first quest does), so a reward may be on any step.

A reward is one write unit with the step and the server flag: all or nothing, as `CompleteAsync` is today. A full bag leaves the step where it was.

## 3. Rules of a file

0. **A check of one file runs against the whole folder**: `after` that names a quest that does not exist or is off, two quests that begin on the same NPC with overlapping conditions, a circle of `after`, a text key that is not in the texts file. `--previous <folder>` adds a warning for a step id that the version in use has and the file drops without a `stateAliases` entry.
1. **Checked at the start** and by `Pallasite.Game --check-quests <folder|file> [--data <folder>]` without starting the server. It prints a JSON array,
   each fault `{ "file" (the definition or the texts file), "pointer" (JSON pointer into that file), "code" (stable, such as `unknown_text_key`), "severity" (`error`|`warning`), "args" (the values, such as `{ "limit": 50, "found": 57 }`, so a tool writes its own sentence), "message" (English) }`, and exits 1 on an
   `error`. With `--data` it also checks that the items, monsters, NPCs and places exist.
1b. `--describe` prints as JSON what a file may use: the limits (`Game:Quests:Limits`), the place names with their map, `ItemsNeverGiven` and the items not for quests, the allowed flag name prefixes. The back office reads the same through the management API.
2. **A fault switches off only its quest**: one line at Error in the log with the file and the first fault; the rest of the server and the other quests run. When the faulty file is the realm's, the shipped quest of that id runs in its place (with the line). The log also has the SHA-256 of each definition loaded.
3. A realm's file wins over the shipped one with the same id; both are checked, and the log says which one is in use.
4. **Loaded at the start only.** A change needs a restart (no hot reload: players in the middle of a quest would see steps change under them).
5. No scripting, no expressions beyond section 2.2, and a file may have at most 12 steps, 6 inner steps and 64 KB.

## 4. What a file may give, and what it may touch (security)

An editor writes these files, so everything that gives is limited by options of the realm, and **a missing option means the safe default** (the zero or the smallest). A value over a limit is the check's `error`
`over_limit`; the quest stays off, with a line that names the quest, the field and the limit. To give more the realm raises the option on purpose. Every number is clamped again when it is paid.

| Option `Game:Quests:Limits:` | Guards | Default |
|---|---|---|
| `MaxYang`, `MaxYangDaily` | yang of one reward (once, daily) | 100,000 / 20,000 |
| `MaxExperiencePercent` | experience of one reward, as a percent of what the player's level needs (once / daily) | 50 / 10 |
| `MaxItemCount` | count of one item in one reward: at most one stack, no sockets, no bonuses, no refining | 20 |
| `MaxItemsPerReward`, `MaxDropPercent`, `MaxFlagAdd` | items of a reward, `drops` percent, one addition to a flag of the server | 6 / 25 / 10 |
| `MaxYangPerPlayerDay`, `MaxExperiencePercentPerPlayerDay` | what **all** quests from files together may give one player in a day | 200,000 / 100 |
| `ItemsNeverGiven`, `NpcsNeverUsed` | lists: items (and the ones flagged not for quests) a file cannot give; NPCs with a duty of the system (portals, guild, bank) that a file cannot use; shops may talk | empty / the realm's |
| `FlagPrefixes` | the names of server flags a quest may change | `quest_`, `sino_tocado_` |

A `daily` quest that gives an item that does not stack is a `warning`. The pace of a notice is the server's (`Game:Quests:NoticePerMinute`), not the file's.

- **Paid once, always.** Each quest and step has a saved mark "paid", checked in the same write unit that pays: no loop, order, change of file or time limit can pay twice.
- **`choices` set only flags that the file declares as choices** (`"choices": ["path"]` at the top), never a counter or a step name. `onlyIf` that is false: the step is skipped and counts as done. An unknown field is an `error`
  of the check (only `x-` is free).
- **`deliver`** takes the item from the bag only, near the NPC, while the step runs; an item that the quest itself gave cannot be delivered back. `choose` is an offer the server keeps, answered by its index.
- **A file** is read only from inside the quests' folder, with size and depth limited before it is parsed, UTF-8, no control characters, no duplicate names; `$ref` and `$schema` are never fetched; at most 200 files and 100 faults;
  a fault message never holds a long piece of the file. The check needs no database or keys, writes nothing and has a time limit.

## 5. Players in the middle of a quest when the file changes

The saved state is the name of a step (and the flags of the inner steps, named by their step ids). So:

- A step id that still exists: the player goes on where he was. Counters are flags and stay.
- A step that no longer exists: the definition may say `"stateAliases": { "old_step": "new_step" }`, and only to a step that exists, never to an earlier step that pays and never to `done`. Without it the state is **kept untouched** and the quest is
  inactive for that player, with one Warn in the log per login; nothing is lost and nothing is paid. Putting the alias back brings him on.
- A flag that no step names is ignored (and kept).
- A quest that goes away: its states stay in the database (the same as today).

The editor must forbid renaming a step id and warn when a step is removed (it should offer the alias).

## 5b. What is saved, and the format's number

The state of a quest from a file is the same `QuestState` as today: the name is the id of the **top-level step** the player is in (or `""`, `done`, and for a `daily` quest `rest` after the day it was done), and the flags are
named by the **step's `flag`** (default: the step's id) for counts, and by fixed names for the marks: the choices, `paid`, the chosen monster (`kind`) and the saved day (`day`). The states a class saves today are the ones the file
version must load: each quest that moves has a test that loads every state its class can save (name and flags) and plays on from it. The names `""`, `done`, `rest` and `paid` are reserved; no step has them.

**One rule: the state and the flags of a step change together, in one write unit.** Moving to a step sets the flags the step starts with (its counter at 0, the chosen monster, a mark) in the same call that moves the name (`QuestState.TryTransition(from, to, flags)`): one change is raised, so a reader, a save or a kill that comes in between sees the old step or the new one with its flags, never the new name without its flags. The engine does it for every `start`, step change and reward (`alongside` is the same unit); a limit that would be passed changes nothing. Found by a test that read the state between the two writes of a class that did them one after the other.

The file has `"format": 1`. A server reads its own format and older ones; a file of a newer format is an `error`. `--upgrade <folder>` rewrites the files of an older format to the current one (and says what changed). The decision is
recorded in [ADR-010](../../plan/ADR-010-quests-from-files.md).

## 5c. Rich texts

A text says what is important by **meaning, never by colour**: `{item:70038}`, `{monster:106}`, `{npc:captain}`, `{place:field_edge_1}`, `{key:skills}`, and `*twenty*` for a strong word or number. The server puts in the name in the player's
language (nobody types the name of an item into a text, which ends the "???+0" fault), and the check knows whether the thing exists. To a client that knows our newer packets the mark goes with its meaning, so that it draws colour,
icon and hint itself; to the original client the plain name, or the colour marks its quest script understands where that is safe. The limits of letters count the text as shown, with the longest name of the kind. The list of marks the
window needs comes from the art director; the mechanism does not depend on it.

Two blocks are not written as text: **what is asked** (from the steps) and **the prizes** (from `reward`), sent as data for the window before he accepts and when he hands in, in a packet of ours beside `QuestSteps` that the original client never gets.

## 6. What stays code

A quest that needs more registers its own step kind through the plugin API (`IQuestStepKind`, public; the engine's own kinds sit behind an internal one: a name, the fields it reads from its JSON object, the events it listens to) and is then written in
a file like the others. What does not become a file: the dungeons' own logic (waves, bosses, keys), mini-games, the horse's first quest until the engine can carry it, and any step
whose rule is a calculation. The reason is the same for all: a file has no loops and no state of its own, so a thing that needs them is a program, and a program has to be reviewed and
tested as one.

## 7. What moves first

First PR: `talk` (with choices), `kill`, `duel` and `all`, for M1, M4, M6, M7 and D1. Second PR, at once and not only when one of ours needs them (the owner will find them in the editor): `deliver`, `arrive`, `level`, `use`, `equip`, `buy`, `skill`, `wait`, the time limit and `choose`; M2, M3 and M5 move with it. They move
one by one, with their E2E tests unchanged (that is the proof), after a saved state of today is loaded by the file version. The C# class of each is deleted when its test passes.

## 8. For the editor (short answers)

1. One file pair per quest (`<id>.quest.json` and `<id>.json`) in `data/quests/`; the id is a word; it never changes (`replaces` if it must).
2. Kinds in 2.2; steps in order, `all` for side by side; choices set flags, no other branch.
3. Conditions in 2.1.
4. Texts in `<id>.json`, `pt` and `en`; limits: title 28, line 50, button 30, step text 32, counter 16.
5. Reward at the end and on any step; the limits are in section 4; a choice of one item is `choose`.
6. Section 5.
7. The check takes a folder or a file; each fault has file, JSON pointer, a stable code and a severity.
8. At the start only.
9. Unknown fields: `x-` ignored silently, others a warning and ignored.
