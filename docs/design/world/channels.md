# Channels

A realm of people, and the channel is only where one stands. The realm opens with one channel; the number is configuration (`Game:Channels`, `Hosting:ChannelId`,
`docs/guide/configuration/game.md`). One process for each channel first (S2-55): the world is in the memory of the process, and a crash takes one channel.

| Step | What |
|---|---|
| C1a (done) | the list, the channel of a process, the real `ChannelNo`, the keys of the cache with the channel in them, one claim for each map |
| C1b | true numbers and states (full, busy), the places kept for who lost the connection |
| C2 (done) | the realm list and the manifest written from the list (`pallasite-manifest channels`); the operations guide |
| C3 (done) | the state of each channel in the cache; `/channel N`, an option that is off (below) |
| C4 (done) | what is realm-wide and what is not (below) |

Decided: whispers, guild chat and the shout reach the whole realm (all three do; the whispers in [whispers.md](../social/whispers.md), also between the cores of one channel); guild wars are per
realm; a change of channel leaves the party, with a text; `/event` reaches all channels through management, and from the
game only the channel where it is typed; 500 players and busy at 70 % by default.

Guild chat: who is a member is what the process has in memory, with no database read for each line. If a guild change is lost between processes, a
former member reads guild lines until the membership is next refreshed.

Shout: read by the players of the shouter's kingdom only, on every map and every channel; staff read the shouts of all kingdoms (our choice). It goes to
the other processes through the cache with the kingdom beside the line. A published message is not tied to a database of the cache, so every core of
every channel hears it. A process takes a limit of lines from the others each second (shouts and guild lines together); what is over is dropped.

## Changing channel inside the game

`Game:ChangeChannelInGame`, **off by default**. In the classic game one logs out and picks another channel at the login; a change without a logout
was there only for a time: added on 28 March 2017 (version 17.1), taken out again on 13 December 2018 for the stability of the servers (patch logs of the German
wiki, [2017](https://de-wiki.metin2.gameforge.com/index.php/Patchlog/2017) and [2018](https://de-wiki.metin2.gameforge.com/index.php/Patchlog/2018)). Off, there is no such command and nothing changes.

| Rule | From |
|---|---|
| `/channel` lists the channels (normal, busy, full, closed); `/channel 2` asks for one; it costs nothing | the list is ours |
| the wait and the refusals of [leaving the game](logout-wait.md): 3 s, 10 s after a fight, not for 10 s after a trade, shop or storage window; asking again or a plain hit cancels | our choice |
| refused as a journey is ([portals.md](portals.md)): a window open, a duel, a guild war enemy in sight, 5 s after an arrival; and for the dead, in any copy of a map (dungeon, guild war, kingdom war, arena, quiz, wedding hall), in a match and on a map that is not open | our choice |
| a full channel is refused, staff excepted (the question of the login: a character of the account in a group), and a closed one too; looked at when he asks and again when the wait ends | our choice |
| he leaves his party, with the line of leaving it; he arrives where he stood, with what he had | our choice |

It is a warp to the same place on another process: he leaves the world, everything is saved, and only then the client gets the key and the address
(ADR-004). So one character is never live twice; when the save fails the session ends and nobody arrives. The key opens only the channel it was
issued for (every warp's key does): one refused elsewhere is not spent.

**The state in the cache.** While the list has more than one channel, each process writes `ch<id>:state:<address>` (how many players it has) every 2 s
with a life of 15 s, and takes it away when it begins to stop. A channel is open at a map when `ch<id>:maps:<map>` has an address and that address has a
state. The numbers are of the process that holds the map, as the limit at the door is. Nobody waits at the door after being let through, so a rush within
the 2 s of one count can pass `MaxPlayers` by as many.

## With more than one channel

**Once for the realm**

| What | How |
|---|---|
| Accounts, characters, items, storage, guilds, guild land and its buildings, friends, the market, marriages, ladders | the database; a change is told to the other processes. The market of another process is read again every 60 s |
| One session for an account | the login ends the one there was, on any channel |
| The live copies of an account (`MaxLivePerAccount`) and of an address (`MaxLivePerAddress`), the wait between entries (`EntryEverySeconds`) | each process tells the others what it counts, at once after an entry and every 2 s (topic `dungeons:limits`); what a stopped process said is forgotten after 15 s. The address goes as a hash with the key `Auth:Credential`; without that key the hash has no secret and the addresses can be found by trying. Two characters of one address who enter on two channels in the same moment can pass the limit of the address by one |
| The wait and the tries of a dungeon file | on the character, in the database |
| The flags of the server (`/eventflag`, the bells) | the database, and each change told to the others (topic `flags:changed`); one lost on the way is seen after a restart, and so is one told while the other process starts. An addition and a new value given on two channels in the same moment can leave the two memories different until a restart; the database has one value |
| Guild wars | the database and the topic `guild:war`. **A war on a map has one copy, on the first channel of `Game:Channels`**; the members on another channel read which one it is, and have to join it. That channel stopped: the war is cancelled, or ends as a draw ([guild-war-maps.md](../guilds/guild-war-maps.md), 9) |
| Whispers, guild chat, the shout | topics of the cache |
| Kicks and sanctions, a notice with no channel | every process. A command for a channel that is not in the list is refused |
| The key of a warp | opens only the channel it was issued for |
| The cache | one for one realm, with a password: whoever writes in it decides where the clients are sent |

**For each channel, by design**

| What | What it means |
|---|---|
| Monsters, bosses, stones, spawn times | each channel has its own |
| Parties, party finder, duels, arenas | with who is on the same channel; a change of channel leaves the party |
| The copy of a dungeon and the places in it | he goes back to it on the channel where it is; a prize or an end-of-run wait that is kept for his next login is given there too, and a restart of that channel forgets it |
| How long a dungeon is shut after an entry (`shutSeconds`), `MaxCopies`, `MaxMonstersOfCopies` | the place, and the load, are of the channel |
| The kingdom war, its bonus and the quiz | run where the staff open them: open them on one channel |
| Weddings, the powers of a couple | both on the same channel; the hall is on the one where it was opened. With one of them on another channel, each reads that the other is out of the game: the ring says he is away, the partner's items and the feather give nothing and no points come from fights. The points stay as they were |
| Players at the door (`MaxPlayers`), connections of an address (`MaxConnectionsPerIp`) | counted by each; a shared count if farms use the second channel to double it |
| `/event` and `/notice` in the game | the channel where it is typed |

**At the start:** two processes with one channel and one map are refused by the claim `ch<id>:owner:<map>`; an address that is the entry of another
channel is ignored with a warning.

Not built: the friends list tells that a friend is in the game, and not on which channel.

The old keys of channel 1 (`maps:<map>`, the topic `maps`) go in the release after every process of the realm runs this version.
