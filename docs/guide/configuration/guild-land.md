# Guild land

Rules: [docs/design/guilds/guild-land.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/guilds/guild-land.md). Guild land is on when the data folder has `lands.json`. Without the file nothing changes: no agent, no packet. There are no options. The file is read once at the start and a mistake stops the start with the reason.

So far a Guild's owner can buy a plot from the Land Agent and, when the data folder also has `buildings.json`, put buildings on it. The loss of an unused plot comes later.

## lands.json

```json
{
  "agent": 20040,
  "lands": [
    { "id": 1, "map": "metin2_map_a1", "x": 100, "y": 200, "width": 20, "height": 20, "price": 40000000, "guildLevel": 10 }
  ]
}
```

The numbers above are only an example of the shape.

|Field|Notes|
|---|---|
|`agent`|Number of the Land Agent in mob_proto; it must be an NPC|
|`id`|Number of the plot, above 0. The database keeps the owner by this number: do not give it to another plot later|
|`map`|Name of the map|
|`x`, `y`|Corner of the plot, in metres from the corner of the map|
|`width`, `height`|Size in metres|
|`price`|Yang, taken from the owner's own bag. Required, from 1 to 2147483647|
|`guildLevel`|Least Guild level, 1 to 20|
|`agentX`, `agentY`|Where the agent stands, in metres from the corner of the map, inside the plot. Left out: the middle|

The start is refused when two plots share a number or ground, a plot is outside its map or over the spawn line of an NPC, a portal or a teleporter (monsters, stones and bosses may stand on a plot), or the agent stands on blocked ground.

## buildings.json

```json
{
  "buildings": [
    { "number": 14043, "kind": "house", "group": "house", "players": true, "yang": 20000000,
      "ground": { "left": 500, "back": 500, "right": 500, "front": 500 },
      "materials": [{ "item": 90010, "count": 20 }, { "item": 90011, "count": 30 }, { "item": 90012, "count": 25 }] }
  ]
}
```

The number and the ground above are only an example of the shape; the cost is the classic cost of the Guild house (materials: Foundation Stone 90010, Trunk 90011, Plywood 90012).

Stones and trees are decorations: give them no `group`. Their classic cost is 300,000 yang and 5 to 9 Foundation Stones for each of the 10 stones, and 2,000,000 yang and 5 to 9 Trunks for each of the 9 trees. A wall is at least 100 cm wide and deep, so a thinner trunk or stone is left without `walls` and can be walked through.

|Field|Notes|
|---|---|
|`number`|Number of the building, 1 to 65535, sent to the client as its race. The database keeps the building by it|
|`kind`|A name for the file's own use. `smith-weapon`, `smith-armor` (body armour, shields, helmets) and `smith-jewel` (everything else worn) are the three smiths of a Guild and need `npc`; so does `alchemist`, see below|
|`npc`|Only for a smith or an alchemist: the NPC of `mob_proto` that stands at the front of the building while it stands. The start is refused when it is no NPC|
|`ground`|`left`, `back`, `right` and `front` from the building's middle, in centimetres, before it is turned|
|`yang`, `materials`|Taken from the owner's own bag; every material has to be an item of the server|
|`group`|A plot holds one building of each group. Left out: a decoration; a plot takes 60 of them (`Game:GuildLand:MaxDecorations`, 0 to 500)|
|`needsGroup`|A group that has to stand on the plot first|
|`altarLevel`|1 to 3 for an altar of power, else left out. The guild takes 6, 12 or 18 members on top of the 30 + 2 for each level while it stands. A level is asked with the build mode like any building and takes the lower one's place, one level at a time, and only after a guild level gained since the last step (no wait from guild level 20). Pulling it down or losing the plot expels nobody; nobody joins above the limit|
|`walls`|The pieces of the building nobody walks through: a list of `left`, `back`, `right`, `front` as in `ground`, each inside it (a side may be negative) and at least 100 cm wide and deep, or it could be walked across. The ground is blocked in squares of 50 cm, every square a piece touches. It has to be the shape the client itself blocks. Left out: the building is no wall|
|`turnX`, `turnY`|The two turns the client does not let the player choose|
|`players`|Whether a player may ask for it; `false` when left out|

A building is asked for with the line of the client's build mode, by the Guild's owner, standing on the plot. The table `GuildBuildings` holds what stands where; its rows go with the plot's row. A row that names a plot or a building the files no longer have is logged at the start, not loaded and never deleted. No monster appears on a building. Such a row of an altar still counts for the member limit with the level it was built with, and cannot be pulled down in the game; an altar asked for again starts at level 1 and takes its place, row and all.

The owner pulls a building down with the client's build mode, standing on the plot; nothing comes back and the other buildings stay. Whoever stands inside the walls of a building when it appears, or left the world there, is put at the nearest free ground on his side of any closed ground and under the same PvP rules, or else where the map puts who enters it; his trade or his private shop closes first. Who enters the world on a plot of another guild's with walls on it is put just outside the plot, so nobody is left shut in by buildings that are not his. Walls stop walking and pushes: blows, skills and arrows pass them, and a thing on the ground is picked up from 3 m as anywhere. A spot shut in between buildings and the ground of the map is not looked for: pulling a building down opens it.

## Alchemists

A building of the kind `alchemist` is the Guild's smelter. There is one building number for each ore: its `npc` is the `smelter` of that ore in `mining.json` ([mining](mining.md)), and the start is refused when it smelts nothing. All of them have the same `group`, `needsGroup`, `ground` and `walls`, and each its own `npc`, so the owner can change the ore of the one that stands: he clicks him, picks an ore and confirms, and pays `Game:GuildLand:AlchemistChangeYang`.

```json
{ "number": 14301, "kind": "alchemist", "group": "furnace", "npc": 20301, "players": true, "yang": 20000000,
  "ground": { "left": 300, "back": 300, "right": 300, "front": 300 } }
```

(Numbers invented, to show the shape.) The alchemist stands as a smith does. Raw ore dragged onto him opens a dialogue with the chance and the price, then asks for the Spirit Stone. A member pays 90 % of the ore's `price`, a stranger 100 %, one of another kingdom 300 %, and a tenth of a stranger's fee goes to the Guild's money.

## Smiths

A piece given to a Guild's smith opens the town's refine window with the same recipes and ten points more of chance. A member of the Guild pays 90 % of the town fee, a stranger of the map's kingdom (`Game:Pvp:HomeMaps`; a map of none has no strangers from abroad) 100 %, one of another kingdom 300 %. A tenth of a stranger's fee goes to the Guild's money in the same write as the upgrade; what the Guild cannot keep (`Game:Guild:MaxMoney`) leaves the game and the log says so. The fee and the chance are told in the chat with the window. A Guild map that is not listed in `Game:Pvp:HomeMaps` has no foreign fee. A window left open on a smith whose place changes (his building goes, the plot changes hands, or he moves off closed ground) ends with "the smith is gone" at the confirm, and nothing is taken.

The smith stands at the middle of the building's front edge. When a wall or closed ground is there, or nobody could walk to it from outside the plot, he stands on the nearest ground of the plot that can be reached. Visitors of other Guilds use him too, so the front needs to be open: leave it free of walls in `walls`, and leave a way in from the edge of the plot.

## Owners

- The table `GuildLands` holds who owns which plot: one owner for a plot, one plot for a Guild.
- A row that names a plot the file no longer has is logged at the start and kept. That Guild cannot buy another plot while the row is there.
- A disbanded Guild's plot is free at once: its row is deleted with the Guild, the agent comes back and nothing is paid back.
- A server that only runs some of the maps places agents on those maps; the others learn of a sale through the shared cache.

## The emblem

The building that shows the guild's emblem is built and paid like any other. Its picture is the one the guild's owner uploads (see
[guild marks](guild-marks.md)). A client with no picture for the guild shows the building's own.
