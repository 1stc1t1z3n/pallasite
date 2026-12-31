# brewing.json

Potion brewing ([rules](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/potion-brewing.md)): the persons who brew, their recipes and the numbers. The file goes in the data
folder, is read at the start and checked there; a mistake stops the server with its reason. Without the file there is no brewing. The item
and NPC numbers below are invented.

```json
{
  "ceiling": 200,                       // most brews of one go
  "shares": [ 10, 20, 40, 20, 10 ],     // dews: how often each step is drawn, of 100
  "seconds": [ 60, 120, 180, 300, 600 ],// dews: the time of each step
  "persons": [
    { "npc": 90001, "level": 0, "quest": "", "recipes": [ "juice", "water", "dew" ] }
  ],
  "recipes": [
    { "id": "juice", "item": 91010, "ingredients": [ { "item": 91001 } ] },
    { "id": "water", "item": 91011, "ingredients": [ { "item": 91010 }, { "item": 91002 } ] },
    { "id": "dew", "item": 91012, "count": 10,
      "dew": { "apply": 16, "strengths": [ 8, 10, 12, 15, 20 ] },
      "ingredients": [ { "item": 91003, "count": 10 }, { "item": 91011, "count": 20 } ] }
  ]
}
```

A recipe may also give `level` (of the brewer), `chance` (percent, default 100) and `yang`. `quest` is the id of a quest that must be done.

The item table decides what a drink does: a juice or water is a `USE` item (ability up: apply, seconds, value; or an instant or normal
potion), its level limit is the level to drink it. The result of a `dew` recipe is a stackable item of the type `BLEND`.
