# Channels

A realm of people, and the channel is only where one stands. The realm opens with one channel; the number is configuration (`Game:Channels`, `Hosting:ChannelId`,
`docs/docs/Configuration/game.md`). One process for each channel first (S2-55): the world is in the memory of the process, and a crash takes one channel.

| Step | What |
|---|---|
| C1a (done) | the list, the channel of a process, the real `ChannelNo`, the keys of the cache with the channel in them, one claim for each map |
| C1b | true numbers and states (full, busy), the places kept for who lost the connection |
| C2 | the manifest and the client's list written from the list; the operations guide |
| C3 (done) | the state of each channel in the cache; `/channel N`, an option that is off (below) |
| C4 | what is realm-wide and what is not (below) |

Decided: whispers, guild chat and the shout reach the whole realm (all three do; the whispers in [whispers.md](whispers.md), also between the cores of one channel); guild wars are per
realm; friends show the name of the channel; a change of channel leaves the party, with a text; `/event` reaches all channels through management, and from the
game only the channel where it is typed; 500 players and busy at 70 % by default.

Guild chat: who is a member is what the process has in memory, with no database read for each line. If a guild change is lost between processes, a
former member reads guild lines until the membership is next refreshed.

Shout: read by the players of the shouter's kingdom only, on every map and every channel; staff read the shouts of all kingdoms (our choice). It goes to
the other processes through the cache with the kingdom beside the line. A published message is not tied to a database of the cache, so every core of
every channel hears it. A process takes a limit of lines from the others each second (shouts and guild lines together); what is over is dropped.

## Changing channel inside the game

`Game:ChangeChannelInGame`, **off by default**. In the classic game one logs out and picks another channel at the login; a change without a logout
was there only for a time and was taken out again. Off, there is no such command and nothing changes.

| Rule | From |
|---|---|
| `/channel` lists the channels (normal, busy, full, closed); `/channel 2` asks for one; it costs nothing | the list is ours |
| the wait and the refusals of [leaving the game](logout-wait.md): 3 s, 10 s after a fight, not for 10 s after a trade, shop or storage window; asking again or a plain hit cancels | our choice |
| refused as a journey is ([portals.md](portals.md)): a window open, a duel, a guild war enemy in sight, 5 s after an arrival; and for the dead, in any copy of a map (dungeon, guild war, kingdom war, arena, quiz, wedding hall), in a match and on a map that is not open | our choice |
| a full channel is refused, staff excepted, and a closed one too; looked at when he asks and again when the wait ends | our choice |
| he leaves his party, with the line of leaving it; he arrives where he stood, with what he had | our choice |

It is a warp to the same place on another process: he leaves the world, everything is saved, and only then the client gets the key and the address
(ADR-004). So one character is never live twice; when the save fails the session ends and nobody arrives. The key opens only the channel it was
issued for (every warp's key does): one refused elsewhere is not spent.

**The state in the cache.** While the list has more than one channel, each process writes `ch<id>:state:<address>` (how many players it has) every 2 s
with a life of 15 s, and takes it away when it begins to stop. A channel is open at a map when `ch<id>:maps:<map>` has an address and that address has a
state. The numbers are of the process that holds the map, as the limit at the door is. Nobody waits at the door after being let through, so a rush within
the 2 s of one count can pass `MaxPlayers` by as many.

## Before a second channel

The server warns at the start when the list has more than one channel, until this section is closed by C2 to C4.

| What | Today | Decision to close it |
|---|---|---|
| Connections for each address (`MaxConnectionsPerIp`) | memory of the process | accepted per channel; a shared count in the cache if farms use the second channel to double it |
| Live copies of a dungeon and `MaxLivePerAccount`, the wait between entries | memory of the process | a counter in the cache, shared by the channels (C4) |
| Management commands that reach one process only (rates, sash) | one process | the API refuses a channel that is not in the list; a command for the realm goes to every channel |
| The key of a warp | bound to the channel it was issued for (done) | a key of one channel does not open another |
| Parties, duels, copies | memory of the process | accepted per channel; a change of channel leaves the party and ends a duel |
| The cache | shared | one cache for one realm, with a password: whoever writes in it decides where the clients are sent |
| Two processes with one channel and one map | each overwrote the other | refused at the start by the claim `ch<id>:owner:<map>` (done) |
| An address that is the entry of another channel | read | ignored with a warning (done) |

The old keys of channel 1 (`maps:<map>`, the topic `maps`) go in the release after every process of the realm runs this version.
