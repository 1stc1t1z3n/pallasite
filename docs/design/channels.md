# Channels

A realm of people, and the channel is only where one stands. The realm opens with one channel; the number is configuration (`Game:Channels`, `Hosting:ChannelId`,
`docs/docs/Configuration/game.md`). One process for each channel first (S2-55): the world is in the memory of the process, and a crash takes one channel.

| Step | What |
|---|---|
| C1a (done) | the list, the channel of a process, the real `ChannelNo`, the keys of the cache with the channel in them, one claim for each map |
| C1b | true numbers and states (full, busy), the places kept for who lost the connection |
| C2 | the manifest and the client's list written from the list; the operations guide |
| C3 | the state of each channel in the cache; `/channel N` with the refusals of a travel and a wait |
| C4 | what is realm-wide and what is not (below) |

Decided: whispers, guild chat and the shout reach the whole realm (guild chat and the shout do; whispers are a piece of their own to build, it also serves a channel of several cores); guild wars are per
realm; friends show the name of the channel; a change of channel leaves the party, with a text; `/event` reaches all channels through management, and from the
game only the channel where it is typed; 500 players and busy at 70 % by default.

Guild chat: who is a member is what the process has in memory, with no database read for each line. If a guild change is lost between processes, a
former member reads guild lines until the membership is next refreshed.

Shout: read by the players of the shouter's kingdom only, on every map and every channel; staff read the shouts of all kingdoms (our choice). It goes to
the other processes through the cache with the kingdom beside the line. A published message is not tied to a database of the cache, so every core of
every channel hears it. A process takes a limit of lines from the others each second (shouts and guild lines together); what is over is dropped.

## Before a second channel

The server warns at the start when the list has more than one channel, until this section is closed by C2 to C4.

| What | Today | Decision to close it |
|---|---|---|
| Connections for each address (`MaxConnectionsPerIp`) | memory of the process | accepted per channel; a shared count in the cache if farms use the second channel to double it |
| Live copies of a dungeon and `MaxLivePerAccount`, the wait between entries | memory of the process | a counter in the cache, shared by the channels (C4) |
| Management commands that reach one process only (rates, sash) | one process | the API refuses a channel that is not in the list; a command for the realm goes to every channel |
| The key of a warp | not bound to a channel | bound to the channel it was issued for, so a key of one channel does not open another |
| Parties, duels, copies | memory of the process | accepted per channel; a change of channel leaves the party and ends a duel |
| The cache | shared | one cache for one realm, with a password: whoever writes in it decides where the clients are sent |
| Two processes with one channel and one map | each overwrote the other | refused at the start by the claim `ch<id>:owner:<map>` (done) |
| An address that is the entry of another channel | read | ignored with a warning (done) |

The old keys of channel 1 (`maps:<map>`, the topic `maps`) go in the release after every process of the realm runs this version.
