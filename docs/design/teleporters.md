# Teleporters

An NPC who takes a player to another map. Everything the realm decides (which NPC, which places, from which level, for how much) is in
`teleporters/<id>.json` in the data folder; the code knows none of it. With no file there is no teleporter. The numbers below are invented.

## What a player sees

A click on the NPC opens a menu, in the quest dialogue that exists (no new packet), in PT or EN by the player's language:

- the destinations of his kingdom, offered on the map he stands on, up to the highest level they allow;
- the price on each line, or "(grátis)" / "(free)" for a way that costs nothing;
- a destination whose lowest level he has not reached shows `Name (level N)`: he sees it and what is missing, and cannot take it.

More than 8 destinations are shown in pages of 8, with "Mais..." / "More..." to go to the next one (and back to the first after the last).

A choice is a request. The server asks everything again when it arrives (the dialogue took time and the answer is the client's): near the NPC,
the kingdom of the NPC and of the destination, the level, the yang, and every refusal of a journey (dead, leaving or already warping, a trade,
a shop, an own shop, the storage or another window, a duel, another dialogue, and a hit given or taken in the last `Game:Portals:FightSeconds`,
a monster's included). The last one is for the NPCs only: a free way home would be an escape from a fight, while running through a portal is part
of the old game and is not refused for it.

## Paying

The yang and the warp are one step of the tick with no await. The yang is taken and the player is queued; the warp begins; if it does not begin
the yang is put back. The warp waits for the queue before the client is told, so a write the database refuses ends the session without the warp
and without the yang, as in the other places that take yang. Two answers in a row take the yang once: the dialogue answers once, and a player who
is warping refuses the second.

The one case this does not cover: the client is lost in the moments between the write and the warp; the yang is gone and the character is where
it was.

## The file

```json
{
  "id": "example_guide",
  "npc": 9001,
  "empire": "shinsoo",
  "destinations": [
    {
      "id": "example_home",
      "name": { "pt": "Voltar à aldeia", "en": "Back to the village" },
      "map": "map_a1", "x": 470, "y": 880,
      "byKingdom": {
        "chunjo": { "map": "map_b1", "x": 410, "y": 790 },
        "jinno":  { "map": "map_c1", "x": 400, "y": 810 }
      },
      "from": ["map_a2", "map_a3"],
      "price": 0
    },
    {
      "id": "example_field",
      "name": { "pt": "Campo de treino", "en": "Training field" },
      "map": "map_a2", "x": 300, "y": 300,
      "minLevel": 20, "maxLevel": 60,
      "priceByLevel": [ { "fromLevel": 20, "price": 100 }, { "fromLevel": 40, "price": 250 } ]
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `id` | lower case letters, digits, `_` and `.`, up to 28; unique |
| `npc` | the vnum of the NPC; one file per NPC |
| `empire` | `shinsoo`, `chunjo` or `jinno`: the NPC serves only that kingdom. Left out: everybody |
| `destinations` | 1 to 16 |
| `name` | `pt` and `en`, up to 40 characters, no `;` or `\|` |
| `map`, `x`, `y` | the arrival; `x` and `y` as `/goto`, units of 100 from the corner of the map |
| `byKingdom` | another arrival (`map`, `x`, `y`) for the players of a kingdom; the others use `map`, `x`, `y` |
| `from` | the maps where the NPC offers it (the same NPC can have one list at home and another outside). Left out: wherever he stands |
| `notFrom` | the maps where he does not offer it: "everywhere except these", so a way home needs one destination and not one for each map |
| `minLevel` | the lowest level; none is allowed, and so a guide that only needs a level and no price is one destination with `minLevel` |
| `maxLevel` | the highest level, if any; above it the destination is not offered |
| `empire` (destination) | only that kingdom is offered it |
| `price` | yang, fixed; 0 is a free way (the way home). Left out: 0 |
| `priceByLevel` | bands of the traveller's level: the price of the last band that starts at or below his level. The first band starts at or below `minLevel` (or 1); the bands go up. Not together with a `price` |

An unknown field, a number out of range, a repeated id or NPC, two destinations with the same id: the server does not start, and the message names
the file and the line.

Checked once the world is loaded: every map of an arrival exists, the arrival is inside it and, on a map of this process, on ground that can be
walked. A map of another process says nothing of its ground here. The start does not know where the NPCs stand, so it cannot warn of a guide that
leads to a map from which nothing leads out: the realm's author checks the pairs.

## Where it lives in the code

`Teleporters/TeleporterFile.cs` (the file and its checks), `Teleporters/TeleporterManager.cs` (reading and the check against the world),
`Quest/TeleporterQuest.cs` (the dialogue and the answer), `Texts/Teleporter.cs`. The refusals and the warp are `PlayerEntity.TryTravel`, shared with
the portals.
