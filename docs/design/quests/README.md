# Quests: state of the system

Owner: `quest-designer`. Last review: 20 Dec 2026, against `main` at `origin/main`.

Files in this folder:

- `README.md` (this one): what the quest engine does today, what the client expects and what is missing.
- `writing-guide.md`: tone, PT-PT vocabulary, length of lines and the format of a spec.
- `chain-01-the-village-bell.md`: first original quest chain, levels 1 to 20.
- `items-for-the-producer.md`: the items proposed for the BACKLOG (engine and quests).
- `persistent-state.md`: the quest state (QM-03): API, limits, saving and all-or-nothing reward.
- `quests-from-files.md`: the quests from JSON files (ADR-010), which the scripts replaced. Its limits on what a file may give still hold.
- `quest-language.md`: the written language for quests (ADR-011), with three examples.
- [`writing-quests.md`](../../guide/guides/writing-quests.md), in the guides: how to write or change a quest script, for people who do not program, with four examples that run.

## 1. The engine we have

Quests are **C# classes** compiled into `Game.Server`. There is no Lua and no quest data files.

| Piece | Where | What it does |
|---|---|---|
| `IQuest`, `IQuestManager` | `Libraries/CorePluginAPI/Game/Quest/IQuest.cs`, `IQuestManager.cs` | Contract: `Init()`, `Answer(byte)`, `InitializePlayer`, `RegisterQuest` |
| `QuestManager` | `Game.Server/Quest/QuestManager.cs` | On startup it looks for the classes with `[Quest]`. When a player loads, it creates one instance of each (`player.Quests[className]`) and calls `Init()` |
| `Quest` (base) | `Game.Server/Quest/Quest.cs` | Dialog API: `Text`, `Next`, `ChoiceAsync`, `Done`, `SetSkin`; registers NPC events per player (`RegisterNpcClickEvent`, `RegisterNpcGiveEvent`) |
| `GameEventManager` | `Game.Server/Events/GameEventManager.cs` | Joins the shared events (shops, registered on startup in `World.cs`) with the player's quest ones. With more than one event on the same NPC it shows a choice (`InternalQuest.SelectQuestAsync`) |
| `InternalQuest` | `Game.Server/Quest/InternalQuest.cs` | The only quest with `[Quest]`: it serves the "which of these conversations?" menu |
| `QuestState` | `Libraries/CorePluginAPI/Core/Models/QuestState.cs` | The step and the flags of one quest of one player |
| Packets | `Libraries/Pallasite.Protocol/Packets/Game/Quest/` | `QuestScript` (GC 0x2D) and `QuestAnswer` (CG 0x1D) |
| Tests | `Tests/Game.Tests/Quest/QuestEventTests.cs` | Concurrent loads do not write the shared events and the player is not stuck after logout (S1-23) |

**A give event on a blacksmith always needs a condition.** The blacksmiths open the upgrade window for every item dragged onto them. An item goes to a quest only when a give event of the player for that NPC has a condition that accepts that very item at that moment; without a condition the upgrade window would be off for every item. The condition should also name the step (`State.Name == "gather"`), so outside it the item is not taken. Items a quest takes stay tradable: the claws can be given to a friend.

How a dialog runs today: the client clicks an NPC (`ClickNpc`, CG 0x1A) → `ClickNpcHandler` →
`GameEventManager.OnNpcClickAsync(vnum)` → quest callback → `Text(...)` keeps joining lines with
`[ENTER]`, and `Next()` or `ChoiceAsync(...)` sends the `QuestScript` and waits (with a
`TaskCompletionSource`) for the `QuestAnswer`, which the `QuestAnswerHandler` passes to `player.CurrentQuest`.
Handing over an item is the same, through `ItemGive` (CG 0x53) → `OnNpcGiveAsync`.

Rewards have no API of their own, but what is needed already exists: `player.AddPoint(EPoint.EXPERIENCE, n)`,
`player.AddPoint(EPoint.GOLD, n)`, `IItemManager.CreateItem(proto, count)` and `player.Inventory.PlaceItemAsync(item)`.
To choose the skill path there is `PlayerSkills.SetSkillGroup` (the player also does it with `/skillgroup`).

### What it supports and what is missing, by type of quest

| What a typical Metin2 quest needs | Today | Notes |
|---|---|---|
| Dialog with pages and choices | **yes** | `Text`/`Next`/`ChoiceAsync`. The answer is not validated: an answer out of range blows up in `events[selected]` and a `QuestAnswer` with a value > 250 (the original's "continue") is only handled if it is 254 |
| Click an NPC, hand it an item | **yes** | By NPC vnum. The `ItemGiveHandler` does not check range or count and does not take the item: each quest has to do it by hand |
| Conditions of level, class and kingdom | **yes**, in C# | The event's `condition` receives the `IPlayerEntity` (level, job, kingdom) |
| Save the state (step reached, counters) | **yes** (QM-03) | `[Quest("id")]` and `State` (name and flags), saved by the write queue (write-behind); see `persistent-state.md` |
| Flags per player | **yes** (QM-03) | `State.GetFlag`, `SetFlag`, `AddFlag`: up to 64 per quest and 256 per player |
| Server flags (event flags) and per kingdom | **no** | No table, no GM command |
| Kill X of Y | **yes** (QM-04) | `RegisterEvent(QuestEventKind.Kill, callback, condition)`: the killer and the party members alive, on the map, within 5,000 units of the monster, whether they took part or not. The count and the step are the quest's (flags) |
| Quest-only drop | **yes** (QM-05) | `RegisterDrop(monster, item, percent, max, when)`; see "Quest drops" below |
| Go to a place | **no** | There is no area event or arrow on the map (`TargetCreate`) |
| Quest letter and quest window (title, counter, clock) | yes | `QuestInfo` (GC 81) is sent: see "The quest page" below. `ScriptButton` (CG 66) is handled: see "The quest page" |
| Login, logout and level-up events | **yes** (QM-04) | `QuestEventKind.Login` and `Logout` also fire for a warp to another map (the entity is made again); `LevelUp` carries the new level. A `Logout` callback runs before the save and must not wait |
| Use item, equip, buy in the shop, raise a skill, end of a duel, join a group | **yes** (QM-04) | `Use` (item and count, after the commit), `Equip`, `ShopBuy` (after the Yang was taken and the item stored), `SkillUp` (skill and new level), `DuelEnd` (won or lost and the other fighter), `PartyJoin`. A condition is a plain function of `QuestEventArgs`; with no quest listening an event costs one bit test |
| Timers (per player and server) | **no** | Nothing runs on the tick for quests |
| Daily and weekly quests | **no** | They need saved state and a reset time |
| Server events (happy hour, OX, event drops) | **no** | They need the server flags and the timers |
| Text with accents | **no** | The serializer writes strings in ASCII (`Libraries/Pallasite.Protocol/SerializerExtensions.cs`): "Missão" reaches the client as "Miss?o". The European client uses code page 1252 |
| Text box, confirmation, choose an inventory item | **no** | `QuestInputString` (CG 30), `QuestConfirm` (CG 31 / GC 46), `ScriptSelectItem` (CG 114). Chain 01 does not need them |

Risks to keep in mind:

- The dialog callback continues on the thread that completes the `TaskCompletionSource`. With S1-60 the
  handlers run on the tick, and so do the quests: the code of a quest cannot do
  blocking I/O. Rewards go through the inventory and the points, which already use the write queue (S1-03).
- `CurrentQuest` is not cleared when the player closes the window, leaves or opens another dialog. The waiting
  task stays hanging until the next `ChoiceAsync` cancels it.
- The quest name is the class's `FullName`. If we save the state under that name, changing the namespace
  loses the progress: the state should be saved with a stable id (for example `[Quest("sino_01")]`).

### Events of a quest and what a reward may hang on

**Which kind of event.** A quest of new content uses `RegisterEvent(QuestEventKind, callback, condition)`: per player, per quest, with the
party fan-out of a kill. A feature (a module that is not a quest: a score, an event of the server) uses the global `IOn<>` facts of
`GameEvents` (`MonsterKilled`, `LevelUp`, `PlayerEntered`...), which have the failure cut-off and the watchdog. Nobody builds a third.

**What a callback may do.** The condition, and the part of the callback before its first await, run inside the kill, the purchase or the
use: there it may set flags and send packets, it does not hit, kill or move anyone. What needs more goes after an await, which resumes on
the tick. A `Logout` callback does not wait at all: it runs before the save, and one that has not finished is logged as an error.

**Rules for a quest that pays on an event** (each is a rule for its author; a review reads the quest against them):

- A reward is a step of the state (`CompleteAsync` from one named state to the next), never paid from the event itself. The event may come
  again.
- Counters live in the state of the quest and are raised before the first await. The event is a hint, not a count. If the reward answers
  "busy", the next event or a talk with the NPC tries it again.
- **Two kinds of one monster.** The monsters of the first quests come in a second kind that looks the same (101 and 171, 102 and 172, and so on). A quest names the first kind only. The pairs are in the configuration (`Game:Quests:SameMonster:171 = 101`, the key is the second kind; the eight pairs of today ship in the appsettings of `Game` and `Single`); nothing configured means that no id changes, and the start refuses a pair of a monster with itself or a chain. The `Kill` event arrives with the first kind's id whichever was killed, and a quest drop (`RegisterDrop`) falls from both.
- `Kill` also reaches party members who did nothing, and monsters that others called. `QuestEventArgs.Called` says the monster was called
  by a stone, a boss or a wave, or gives no loot: a condition refuses those. A quest counts kinds that nobody can call at will, and a
  repeatable one has a limit per character and day.
- `Login` and `Logout` come at every warp: nothing is paid on them without a mark for the day; a `Logout` callback neither waits nor writes.
- `LevelUp`: the reward hangs on the level it carries, one mark per level.
- `Use`, `Equip`, `ShopBuy` and `SkillUp` can be repeated at little cost: once, by a mark, or with a limit per day.
- `DuelEnd`: with a limit per pair of accounts and day and a least time of real fight; nothing for the loser.

### Quest drops (QM-05)

`RegisterDrop(monster, item, percent, max, when)` in `Init`: the monster (a proto id) drops the item with that probability for the player whose
quest has the step active (`when`, for example `() => State.Name == "gathering"`). One roll per drop, for the owner of the kill only (not for
his party), and the item is his on the ground like his other drops. It stops dropping when he holds `max` of the item. **The count is what
the bag holds**: items of his still on the ground do not count, so two kills before the first pickup can pass `max` by one; a handover that
takes only what is missing (M4) is not affected. Nothing drops from a monster that was called (a stone, a boss, a wave) or that gives no loot.

Rules for a quest that uses drops, so that the item stays the quest's:
- **The item is quest property.** Its flags must forbid trade (`GIVE`), sale to a shop (`SELL`), the safebox (`SAFEBOX`) and a private shop (`MYSHOP`).
  The first player of a quest checks it: a missing flag is a warning that names quest, item and flag; with `Game:Quests:RefuseBadTexts` on (development)
  it is an error and the quest is left off.
- **`max` bounds the roll, not what one holds.** A player can hold more (a pile from before, a bag from a shop). The hand-over takes only what the
  step still needs and pays nothing for the extra.
- **What pays is a count in the quest's state** (`State.AddFlag`), not the number of items in the bag: raise the flag by what the hand-over took,
  never read the bag to decide the reward.
- **A quest that ends takes the items that remain** (`TakeItemAsync`) so none are left to carry on, sell or hand to another.

### How the original does it (for reference only)

The original (its quest manager and Lua bindings, and the `.quest` files) compiles each quest to Lua, as
a state machine: `quest X begin`, `state Y begin`, `when <event> with <condition> begin`.
The events most used in the client's quests (our count of the `default`, `dungeon` and `guild` folders):
`kill`, `letter`, `button`/`info`, `target.arrive`, `login`, `use`, `chat` (choice in the NPC menu),
`take` (hand over item), `click`, `enter`, `levelup`, `logout`. Each player's state is kept in
flags (`pc.setqf`, `pc.getqf`) and the server's in event flags (`game.set_event_flag`).

We are not going to copy the format or the Lua engine. The proposal is to keep quests in C#, with the same set
of events and a state with a name and flags, and to put the **texts** outside the code (see item QM-10).

### Texts of the quests (QM-10)

What an NPC says is not in the code. Each quest has one file in the data folder, `quests/<quest id>.json`, where the id is the one of
`[Quest("<id>")]`. A file is a JSON object of key to a pair of texts, both languages in the entry (the same shape as the lines of the
dungeon files; comments and trailing commas allowed, the same strict start):

```json
{
  "greet":       { "pt": "Bom dia, {0}.", "en": "Good morning, {0}." },
  "intro.title": { "pt": "Recém-Chegado", "en": "Newcomer" },
  "hunt.counter":{ "pt": "Cães Selvagens", "en": "Wild Dogs" },
  "ask.option1": { "pt": "Sim",           "en": "Yes" }
}
```

The texts of the quests that ship with the server are in `content/quests/` (the realm copies them to the `quests/` folder of its data). In the quest: `Line("greet", Player.Name)` adds a line to the page, `Say("ask.option1")` gives the text (for a choice). A text takes
`{0}`, `{1}`... as every text of the game does. The files are read once, at the start: another text needs a restart, not a build. A key
the files do not have shows as `<quest.key>` in the game and is logged; it never throws.

The limits of `writing-guide.md` are checked at the start. The last part of the key says what the text is: `title` 28 characters,
`counter` 16, `target` 32, a key that starts with `option` 30, anything else is a line of a page: 50. A `{n}` counts as 3. Only code
page 1252 and no control characters (the check every pair of languages has, dungeons included), none of `[ ] ; |`, and the same
arguments in both languages. With `Game:Quests:RefuseBadTexts` on (the development executable has it on) one broken text stops the start
with the file, the key and the reason; with it off (production) each is logged as a warning and the text is used as it is, except one
that lacks a language, which is left out. A file that is not valid JSON, or has another name, stops the start in both modes.

A quest that cannot run in the realm is **off, with one line in the log**, and its NPCs do nothing from it, instead of showing
`<quest.key>` to the players. `[Quest("id", Texts = true, Npcs = [...])]` says that its texts are in `quests/<id>.json` and which NPCs it
talks through. At the first player (the texts and the monsters are read by then) a quest is turned off when its file is missing, when an NPC is
not in the monsters' table or is not an NPC, or when the realm lists its id in `Game:Quests:Off` (for a realm where those numbers mean
something else: `Game:Quests:Off:0 = sino_01`). The saved state of its players is not touched, and comes back when the quest does.

The quests that ship are in `content/quests/`. The build and the publish of `Single` and of `Game` (and so the container image) write them anew to `quests/shipped/` of the server's data folder, the `data` folder beside the executable in a release and in the image (`data/quests/shipped/`), or the project's own `data` folder when it runs from its build output. CI checks the published folders and the image. The
realm's own folder, `quests/`, holds **only what the realm changes**: a file `quests/<id>.json` with just the keys it replaces or adds, laid
over the shipped one key by key (the realm's key wins). So a release with new lines and corrections always reaches a realm, and the realm's
changes stay. The log says at the start, for each quest, how many shipped texts the realm replaces and how many it adds. A realm that runs its own
host copies `content/quests/` to `data/quests/shipped/` at each release. A quest whose shipped texts are missing is off with an error in the log. A test
loads every file of `content/quests/` in strict mode, so a broken line fails in CI.

What goes into a line while it is made: the arguments of `Say`, `Line` and the choices lose `[ ] ; |` and the control characters (a name,
and one day something a player typed, cannot end a line, open a tag or add an option); the text itself is not touched. A choice whose
option has `;` or `|` throws. The check of the length counts each `{n}` as 3 characters, but a player's name can have up to 23: a line
with a name in it is written for 23 characters in that place (`{0}` leaves 23 of the 50), and when the line that is made is longer than
its limit the server logs a warning (a few times) and sends it as it is.

## 2. What the client expects

Packet layouts the client expects. The fields are described in words; no code is copied.
Headers in decimal (hexadecimal in parentheses).

| Header | Direction | C++ struct | Fields | Do we have it? |
|---|---|---|---|---|
| 45 (0x2D) | GC | `TPacketGCScript` (`packet_script`) | header; total packet size (2 bytes, includes the 6 of the header); skin (1 byte: 0 no window, 1 normal, 4 scroll, 5 cinematic); text size (2 bytes); then the script text with the tags. The client reads the text by the total size and ignores the text size | yes (`QuestScript`); `SourceSize` is never filled, but the client does not use it |
| 29 (0x1D) | CG | `TPacketCGScriptAnswer` | header; answer (1 byte): option index starting at 0; above 250 means "continue" (the `[NEXT]` button) | yes (`QuestAnswer`) |
| 66 (0x42) | CG | `TPacketCGScriptButton` | header; index (4 bytes): with bit 31 on it is a request for the letter's info, without it it is the click on the letter; during a confirmation it is the timeout | yes (`ScriptButton`) |
| 81 (0x51) | GC | `TPacketGCQuestInfo` (`packet_quest_info`) | header; size (2 bytes); quest index (2 bytes); flags (1 byte) saying which blocks follow, in this order: begin/end (1 byte: 1 creates the letter, 0 deletes it), title (31 bytes, the client treats 28 as the useful maximum), clock name (17 bytes), clock value (4 bytes, seconds), counter name (17 bytes), counter value (4 bytes). The icon file has no bit in what we send. Without the begin/end block it is an update | yes (`QuestInfo`) |
| 125 (0x7D) | GC | `TPacketGCTargetCreate` (in the client `TPacketGCTargetCreateNew`) | header; target id (4 bytes); name (33 bytes); entity VID (4 bytes); type (1 byte: 1 place, 2 character). Sets the arrow and the marker on the minimap | yes (QM-07) |
| 123 (0x7B) | GC | `TPacketGCTargetUpdate` | header; id; x; y (4 bytes each). a last byte is reserved, 0 for a quest's arrow; the packet is 14 bytes. | yes (QM-07) |
| 124 (0x7C) | GC | `TPacketGCTargetDelete` | header; target id (4 bytes) | yes (QM-07) |
| 115 (0x73) | GC | `TPacketGCNPCPosition` | header; size; number of entries; and per entry: type (1 byte), name (25 bytes), x, y. The NPCs on the big minimap; it is not only for quests, but it helps find them | yes (`NpcPositionList`) |
| 30 (0x1E) | CG | `TPacketCGQuestInputString` | header; text (65 bytes) | no (not needed yet) |
| 31 (0x1F) / 46 (0x2E) | CG / GC | `TPacketCGQuestConfirm` / `TPacketGCQuestConfirm` | CG: header, answer (1 byte), PID of whoever asked (4 bytes). GC: header, message (65 bytes), timeout (4 bytes), PID (4 bytes) | no (not needed yet) |
| 114 (0x72) | CG | `TPacketCGScriptSelectItem` | header; selection (4 bytes), the bag place | yes (`ScriptSelectItem`; the Guild's alchemist asks with it) |
| 26 (0x1A) | CG | `TPacketCGOnClick` | header; clicked VID | yes (`ClickNpc`) |
| 83 (0x53) | CG | `TPacketCGGiveItem` | header; NPC VID; item position (window and cell); count (1 byte) | yes (`ItemGive`) |

Tags of the script text that the client understands (the client's event manager): `[ENTER]`, `[NEXT]`, `[DONE]`,
`[QUESTION 1;text|2;text]`, `[DELAY]`, `[COLOR]`, `[WAIT]`, `[CLEAR]`, `[IMAGE]`, `[LETTER]`,
`[INPUT]`, `[SELECT_ITEM]`, `[WINDOW_SIZE]`, `[TEXT_HORIZONTAL_ALIGN_CENTER]`, among others.
**The client does not break lines by itself**: each line ends where the server puts `[ENTER]`. Hence the
limits in `writing-guide.md`.

## 3. What is missing

In order of dependency. The estimates follow the BACKLOG (S ≤ 1 day, M 2–3 days, L 1 week). The
detail and the acceptance criteria are in `items-for-the-producer.md`.

| Proposed ID | Piece | Owner | Est. | Needs |
|---|---|---|---|---|
| QM-01 | Text with accents: packet strings in CP1252 | protocol-engineer | M | — |
| QM-02 | Robust dialog: validate answers, close and clear the dialog, range and item handover validated | gameplay-engineer (with security-engineer) | M | — |
| QM-03 | Persistent state: state with a name and flags per player and per quest, saved in the DB | gameplay-engineer (with persistence-engineer) | M | S1-03 |
| QM-04 | Engine events: kill (with group), login, logout, levelup, use and equip item, buy in the shop, raise skill, end of duel, join a group | gameplay-engineer | M | — |
| QM-05 | Quest drops | gameplay-engineer | S | QM-03, QM-04 |
| QM-06 | Quest letters and window: `QuestInfo` (GC 81) and `ScriptButton` (CG 66) | protocol-engineer (packets) and gameplay-engineer (API) | M | QM-03 |
| QM-07 | Arrows and places: `TargetCreate/Update/Delete` and the "arrived at the place" event | protocol-engineer and gameplay-engineer | M | client confirmation |
| QM-08 | Timers per player and for the server on the tick; daily quests with a reset at 06:00 Lisbon time | gameplay-engineer | M | S1-60, QM-03 |
| QM-09 | Server and per-kingdom flags, with a GM command | gameplay-engineer | S | QM-03 |
| QM-10 | Texts outside the code (one file per quest and per language) and a stable id per quest | gameplay-engineer (tech-lead's decision) | S | — |
| QM-11 | Headless client and E2E: read `QuestScript`/`QuestInfo`, answer and click letters | protocol-engineer (with qa-automation) | S | QM-06 |

Added up: about 3 weeks of work for the `gameplay-engineer` and 1 to 1.5 for the `protocol-engineer`,
some of it in parallel. With QM-01 to QM-05 and QM-10, chain 01 can already be done without letters or arrows (the
player talks to the NPCs in the order the dialog indicates); QM-06 and QM-07 give the full experience;
QM-08 and QM-09 are for the dailies and the events.

## The quest page

A quest has a line in the client's quest page (GC 81) while it runs: from its first step until `done`. The line is made from two texts of the
quest's file, in the player's language: `title` (28 characters at most) and, for a quest that counts something, `counter` (16 at most; the
name of what is counted). A quest with no `title` text has no line. A script that comes `by itself` has its line before that too, from the moment the player may begin it: a click opens the offer. The packet is sent when the quest begins (it creates the line with the title and the
counter), when its counter changes (an update with the counter only), when it ends (it deletes the line) and at login (the lines of the
quests that are running).

The value of the counter is **what is left**, as the classic's hunts do: "Lobos Cinza : 20" when it begins, "Lobos Cinza : 0" when the wolves are done.
A quest gives what it asks for by overriding `Quest.Steps`, a list of at most 6 `QuestStep(kind, key, done, total)` for the step it is in (kind: monster,
item, person, duel, place; `total` 1 means no numbers). `Left`, the number of the line above, comes from the first step with a total above 1 (it is
`total - done`); a quest overrides `Left` only when it has no such step. `Quest.HasLetter` is true from the first step to the end and can be overridden.

**The quest panel of our client (QM-12).** `QuestInfo` stays as it is for the original client. Our client sends `QuestStepsAsk` (0xED, once after
entering the game) and from then on gets `QuestSteps` (0xED, server to client): the index of the quest (as in `QuestInfo`), the count (0 to 6) and for each
step kind (1), done (2), total (2) and its text (33 bytes, 32 letters). It is sent for every running quest when the client asks, again at login and
after a warp, and when a step or a count changes (the changes of one tick make one packet). What is done stays in the list until the step ends; the
end of the quest is the end of its `QuestInfo`. The text of a step is the key `<name>.step` of the quest's file, in both languages, 32 characters at most
(checked at the start like the others). A client that never asked gets nothing. Example, `sino_06`: `duel 0/1 "Acabar um duelo"`, `monster 13/20 "Lobos Cinza"`.

A click on a line in the quest page (CG 66) opens a page with what to do now: the text `letter.<state>` of the quest's file (a quest
with no such text for the state does nothing). The client asks for the info of a line with bit 31 of the index on and gets the title and the counter again.
The index is the place of the quest among the player's quests, 1 for the first. A click is ignored in a trade, in another dialog, when dead, and for an
index that is not a quest of his with a line.
