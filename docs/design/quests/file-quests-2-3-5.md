# Quests 2, 3 and 5 as files: what each step kind must read and count

Status: **replaced**, kept as the record of a plan. These quests are scripts and no quest is in JSON ([ADR-011](../../decisions/ADR-011-quest-language.md)). What follows is the plan as it was. Quests 2 (`sino_02`, Well Equipped), 3 (`sino_03`, The Two Paths) and 5 (`sino_05`, The Fallen Stone) are classes today
(`WellEquippedQuest`, `TwoPathsQuest`, `FallenStoneQuest`). Quests 4 and 6 are already files. These three need step kinds the reader does not have.
Each new kind is one object behind `IQuestStepKind` with its own test (the four existing kinds, `kill`, `deliver`, `duel` and `all`, become objects first).
The texts stay in `content/quests/sino_0N.json`; only the rules move to `sino_0N.quest.json`. The drafts below use kind names that do not exist yet.

## The kinds, what each reads and what each counts

| Kind | Reads (the event or the state) | Counts / keeps | Done when | Shown (kind of the window's step) |
|---|---|---|---|---|
| `buy` | `ShopBuy` event: the item bought (`item`), from any shop | a flag, 0 or 1 | the item was bought once while the step is the quest's | item (2) |
| `equip` | `Equip` event: the item worn; `give` names the item to hand out again once if he no longer has it (bag or worn) | a flag, plus a flag for "handed out again" | the item is worn | item (2) |
| `skillUp` | the `SkillUp` event (a point in any skill) | a flag, 0 or 1 | one point was put | none |
| `choose` | the dialog: a list of options (per class `options`), a confirmation, and the effect (`setSkillGroup`) | nothing, the effect is the state (`Player.SkillGroup != 0`) | the effect holds after the last answer (alive, no trade/shop/warp, still near the NPC, level, no group yet) | person (3) |
| `partyKill` | the `Kill` event of a monster (`monsters`) by a player in a party with at least `members` others online, alive, near the victim and taking part | a flag, 0 or 1 | the kill counted | monster (1) |
| `give` (reward part, not a step) | the payment | the items made for his class, once, with the step's own unit | the step moved on and the items were given | none |

What each one must also do:

- **`buy`**: the step's flag is raised before anything is awaited; the event is a hint, not a count. It tells the player what comes next with one chat line
  (`shop.bought`) because nothing else says where to go.
- **`equip`**: the item depends on the class (`byClass`: warrior, ninja, sura, shaman). The "give again" is once only (flag `reposto`); a second loss gets the
  text that says to buy one.
- **`choose`**: refuses and leaves the step where it was when anything changed during the answers; the player who already has a path never sees the choice
  and moves on (`skipIf`: path set). The confirmation names the chosen path. The choice opens a window through the notice of kind 2 (`SkillPath`), not
  a typed command.
- **`partyKill`**: the same rule as today (`NearPartyMembers` of the victim, at least 2 counting himself); a kill alone counts nothing.
- A class-and-path reward (`items` with `classes` and `paths`) is already read by the reward.

## Drafts

`sino_02.quest.json`:

```json
{
  "format": 1,
  "id": "sino_02",
  "npcs": { "store": 9003, "armor": 9002 },
  "start": {
    "npc": "store",
    "level": { "min": 2 },
    "after": ["sino_01"],
    "option": "shop.option",
    "pages": [["shop.1", "shop.2", "shop.3", "shop.4", "shop.5"]]
  },
  "steps": [
    { "id": "buy", "kind": "buy", "item": 27001, "bought": "shop.bought",
      "shows": { "text": "buy.step", "kind": "item" } },
    { "id": "helmet", "kind": "talk", "npc": "armor", "option": "armor.option",
      "gives": { "byClass": { "warrior": 12200, "ninja": 12340, "sura": 12480, "shaman": 12620 } },
      "pages": [["armor.1", "armor.2", "armor.3"]] },
    { "id": "equip", "kind": "equip", "byClass": { "warrior": 12200, "ninja": 12340, "sura": 12480, "shaman": 12620 },
      "giveAgainOnce": "armor.again", "wear": "armor.wear", "buy": "armor.buy",
      "shows": { "text": "equip.step", "kind": "item" } },
    { "id": "report", "kind": "talk", "npc": "armor", "turnIn": { "npc": "armor" } }
  ],
  "reward": { "xp": { "amount": 1800 }, "yang": 1500,
              "pages": [["armor.rewarded.1", "armor.rewarded.2", "armor.rewarded.3"]], "full": "armor.full", "busy": "armor.busy" }
}
```

`sino_03.quest.json`:

```json
{
  "format": 1,
  "id": "sino_03",
  "npcs": { "woman": 9006 },
  "start": {
    "npc": "woman",
    "level": { "min": 5 },
    "after": ["sino_02"],
    "pages": [["idosa.1", "idosa.2", "idosa.3", "idosa.4", "idosa.5"]]
  },
  "steps": [
    { "id": "path", "kind": "choose", "skipIf": "pathSet", "ask": "idosa.ask", "confirm": "idosa.confirm", "wait": "idosa.wait",
      "options": { "warrior": ["path.warrior.option1", "path.warrior.option2"], "ninja": ["path.ninja.option1", "path.ninja.option2"],
                   "sura": ["path.sura.option1", "path.sura.option2"], "shaman": ["path.shaman.option1", "path.shaman.option2"] },
      "unsure": "idosa.unsure.option", "sure": "idosa.sure.option", "think": "idosa.think.option",
      "effect": "setSkillGroup", "notice": "skillPath" },
    { "id": "skill", "kind": "skillUp", "shows": { "text": "skill.step", "kind": "item" } },
    { "id": "hunt", "kind": "kill", "monsters": [102], "count": 15, "left": "idosa.left",
      "turnIn": { "npc": "woman" }, "shows": { "text": "wolves.step", "kind": "monster" } }
  ],
  "reward": { "xp": { "amount": 3000 }, "yang": 3000, "items": [{ "item": 27004, "count": 5 }],
              "pages": [["idosa.rewarded.1", "idosa.rewarded.2", "idosa.rewarded.3", "idosa.rewarded.4"]], "full": "idosa.full", "busy": "idosa.busy" }
}
```

`sino_05.quest.json`:

```json
{
  "format": 1,
  "id": "sino_05",
  "npcs": { "captain": 20355 },
  "start": {
    "npc": "captain",
    "level": { "min": 10, "tooLow": "captain.green" },
    "after": ["sino_04"],
    "pages": [["captain.1", "captain.2", "captain.3", "captain.4", "captain.5", "captain.6"]]
  },
  "steps": [
    { "id": "stone", "kind": "partyKill", "monsters": [8002], "members": 2, "again": "captain.again" },
    { "id": "fell", "kind": "talk", "turnIn": { "npc": "captain" } }
  ],
  "reward": { "xp": { "amount": 15000 }, "yang": 8000,
              "items": [
                { "item": 11210, "classes": ["warrior"] }, { "item": 11410, "classes": ["ninja"] },
                { "item": 11610, "classes": ["sura"] }, { "item": 11810, "classes": ["shaman"] } ],
              "pages": [["captain.rewarded.1", "captain.rewarded.2", "captain.rewarded.3", "captain.rewarded.4"]], "full": "captain.full", "busy": "captain.busy" }
}
```

The step kinds `talk` (a step that is only a conversation with an NPC) and the `give`/`byClass` forms are part of the same work. Before the files replace the
classes, each class's E2E test (`WellEquippedQuestTests`, `TwoPathsQuestTests`, `FallenStoneQuestTests`) must pass against the file version without a change
to what it asserts: the same lines, the same rewards, the same state names (`buy`, `helmet`, `equip`, `report`, `done`; `skill`, `hunt`, `done`; `stone`, `fell`,
`done`) so that saved states of players keep working.
