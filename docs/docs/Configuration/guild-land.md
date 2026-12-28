# Guild land

Rules: [docs/design/guild-land.md](../../design/guild-land.md). Guild land is on when the data folder has `lands.json`. Without the file nothing changes: no agent, no packet. There are no options. The file is read once at the start and a mistake stops the start with the reason.

So far a Guild leader can buy a plot from the Land Agent. Buildings and the loss of an unused plot come later.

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
|`price`|Yang, taken from the leader's own bag. Required, from 1 to 2147483647|
|`guildLevel`|Least Guild level, 1 to 20|
|`agentX`, `agentY`|Where the agent stands, in metres from the corner of the map, inside the plot. Left out: the middle|

The start is refused when two plots share a number or ground, a plot is outside its map or over the spawn line of an NPC, a portal or a teleporter (monsters, stones and bosses may stand on a plot), or the agent stands on blocked ground.

## Owners

- The table `GuildLands` holds who owns which plot: one owner for a plot, one plot for a Guild.
- A row that names a plot the file no longer has is logged at the start and kept. That Guild cannot buy another plot while the row is there.
- A disbanded Guild's plot is free at once: its row is deleted with the Guild, the agent comes back and nothing is paid back.
- A server that only runs some of the maps places agents on those maps; the others learn of a sale through the shared cache.
