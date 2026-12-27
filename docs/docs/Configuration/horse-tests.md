---
sidebar_position: 40
---

# Horse tests (`horse_tests.json`)

The file sits in the server's data folder. Without it no normal step of the horse's levels is offered (the big tests of the levels 11 and 21 use their built-in numbers). A mistake in the file stops the start with the line that names it; the monsters must be in the monster table.

```json
{
  "rides": [
    { "levels": [2, 3], "map": "metin2_map_a1", "ordered": false, "radius": 600,
      "points": [ { "x": 470000, "y": 962500 } ] },
    { "levels": [7, 8], "map": "metin2_map_a1", "ordered": true, "radius": 600,
      "points": [ { "x": 470000, "y": 962500 }, { "x": 471200, "y": 963000 }, { "x": 472000, "y": 962000 } ] }
  ],
  "hunts": [
    { "level": 12, "monster": 101, "count": 5 }
  ],
  "tests": [
    { "level": 11, "monsters": [2105, 2107], "count": 100, "minutes": 30, "price": 500000, "riderLevel": 35 }
  ]
}
```

The example is invented: the places, the map and the monsters are for the operator to choose.

| Field | Meaning |
|---|---|
| `rides[].levels` | the levels the horse gets that this ride can be the test for (2 to 10); one of the rides that name the level and are on the map where the player stands is chosen by the server's draw (with none there, none starts) |
| `rides[].map`, `points`, `radius` | the map's name, up to 16 places in the world's coordinates, and how near counts as arrived (100 to 5000) |
| `rides[].ordered` | `true`: the places in the given order; `false`: in any order |
| `hunts[]` | for the level (12 to 20, not 11): how many (1 to 1000) of one monster, his own kills |
| `tests[]` | optional: replaces the built-in big test of the level 11 or 21: any of the monsters counts, the party's kills too; minutes 1 to 600; the price in yang; the rider's level |

The medal (50050) and the riding manual (50060) are `Game:Horse:MedalItem` and `Game:Horse:ManualItem`.
