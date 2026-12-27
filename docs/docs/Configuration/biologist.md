# biologist.json

Rules: [docs/design/biologist.md](../../design/biologist.md). In the data folder. No file means no Biologist. Read once at the start; a mistake stops the start with the reason. No table of the game ships with the server: the numbers below are invented.

|Field|Default|Notes|
|---|---|---|
|`npc`|-|The Biologist's NPC (an NPC of the monster table), required|
|`elixir`|0|Item that raises the chance of the next piece (0 for none)|
|`acceptedPercent`|60|Chance a piece is accepted, 0 to 100|
|`acceptedWithElixirPercent`|90|The same after the elixir, not below the plain one|
|`waitHours`|22|Wait after a hand-in; a step may set its own|
|`steps`|-|1 to 30, by rising `level`|

A step: `level` (1 to 255), `piece`, `count` (1 to 200), `from` (monsters that drop the piece), `dropPercent` (5), `stone`, `stoneFrom`, `stonePercent` (1), `box` (one item), `waitHours`, and either `bonus` (a list) or `choices` (2 to 8, each `label` and `bonuses`). A bonus is `apply` (a game apply name such as `MAX_HP`), `value` (not 0).

```json
{
  "npc": 20084, "elixir": 50910,
  "steps": [
    { "level": 30, "piece": 30001, "count": 3, "from": [ 101 ], "stone": 30002, "box": 30003,
      "bonus": [ { "apply": "MAX_HP", "value": 100 } ] },
    { "level": 40, "piece": 30011, "count": 5, "stone": 30012,
      "choices": [ { "label": "Life", "bonuses": [ { "apply": "MAX_HP", "value": 500 } ] },
                   { "label": "Defence", "bonuses": [ { "apply": "DEF_GRADE_BONUS", "value": 50 } ] } ] }
  ]
}
```
