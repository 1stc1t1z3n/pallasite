# Operating a server

For whoever runs `Pallasite.Auth` and `Pallasite.Game` for other people. To try the server on one machine, `Pallasite.Single` (one process, SQLite,
nothing else to install) has its own steps: [START-HERE](https://github.com/1stc1t1z3n/pallasite/blob/main/.github/release/START-HERE.md).

## What runs

| Piece | How many | Listens on (default) |
|---|---|---|
| Database (MySQL or PostgreSQL), the same one for the login and the game servers | 1 | |
| Cache (Valkey or Redis), the same one for every process of the realm | 1 | 6379 |
| `Pallasite.Auth`, the login server | **1** | 11002 for clients; 5000 for the calls of the game servers |
| `Pallasite.Game` | one for each channel | 13001 |

Every process reads `appsettings.json` and `appsettings.Production.json` (the game server beside its program, the login server in the folder it
is started from: start each in its own folder), then environment variables (`Section__Key`) and the command line: see [Configuration](../configuration/index.md). What the processes must agree on:

| Setting | Login server | Game servers |
|---|---|---|
| `Database:Provider`, `Database:ConnectionString` | yes | the same database |
| `Cache:Host`, `Cache:Port`, `Cache:Password` | yes | the same cache |
| `Auth:Credential` (or `Auth:CredentialFile`) | yes | the same value |
| `Auth:BaseUrl`, where the login server answers the game | | `http://localhost:5000` when unset |

- The port of the calls from the game is for your internal network only. It listens on `localhost:5000`; `ASPNETCORE_URLS` changes it
  ([Auth settings](../configuration/auth.md)).
- Give the cache a password: whoever can write in it decides where the clients are sent.
- `Hosting:IpAddress` is the address a process listens on, `127.0.0.1` when unset. `Hosting:AdvertisedIpAddress` is the address the clients
  are told to come to; when unset it is `Hosting:IpAddress`. **Set both** when you listen on `0.0.0.0` (as in a container).
- A game server reads its game data from the `data` folder beside its program (`item_proto`, `mob_proto`, `atlasinfo.txt`, quests, the other files of
  [Configuration](../configuration/index.md)). Give every channel the same files.

## One login server

Run **one** `Pallasite.Auth`. The server does not refuse a second copy on another port or machine. Should two run on one database, each waiting
email is claimed by one of them before it is sent. A claim holds for 5 minutes, so the email of a copy that died while sending is sent by another
after that. An email that left just before its sender died, before it was marked as sent, goes again: each email is sent at least once.

A claim is written with the clock of the copy that claims and read with the clock of the copy that looks, so the clocks of two login servers may
differ by less than the claim: keep them within 3 minutes of each other (the claim of 5 less the 2 a send may take), as any time synchronisation
does. When you replace one version with another, stop the old copy before you start the new one.

The one-time codes waiting in the database are stored under the key of the login server (`Auth:CodeKey`, or one derived from `Auth:Credential`,
see [Auth](../configuration/auth.md)). Changing the key, and the first start with a version that has it, end the codes that are waiting: whoever
had one asks again.

## Channels

One process runs one channel. With one channel there is nothing to write: the process is channel 1. With several, every process reads the same list,
and `Hosting:ChannelId` says which one it is:

```json
"Game": {
  "Channels": [
    { "Id": 1, "Name": "CH1", "Host": "play.example.com", "Port": 13001 },
    { "Id": 2, "Name": "CH2", "Host": "play.example.com", "Port": 13002 }
  ]
}
```

```sh
# the second channel, on the same machine as the first
Hosting__ChannelId=2 Hosting__Port=13002 ./Pallasite.Game
```

The keys of the list are in [Channels](../configuration/game.md#channels). On one machine each process needs its own `Hosting:Port` (and its own
`Management:Address`, if you use the management API). The list does not set the port a process listens on: `Hosting:Port` does.

**To open a second channel:**

1. Every process of the realm, the login server too, uses the same database and the same cache, and the cache has a password.
2. Every process runs a version with channels: then set `Hosting:LegacyMapKeys` to `false` on all of them (the server warns while it is not).
3. Put the list in the settings of every game server and start one process for each channel, each with its own `Hosting:ChannelId`.
4. Write the list where the clients read it: `pallasite-manifest channels realms.json --realm <id> --settings appsettings.json`, and publish a new
   [manifest](release-manifest.md#the-channels-of-a-realm). A client that has its own list needs the same names, hosts and ports.
5. A guild war on a map is fought on the **first channel of the list** only: keep that one running, and do not change the order while a war waits.
   Open a kingdom war or a quiz on one channel.

A player picks the channel at the login. What counts once for the realm and what each channel has for itself is in
[With more than one channel](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/world/channels.md#with-more-than-one-channel).

**To close one:** stop its process and wait for its end, take it out of the list everywhere, write the manifest again. The characters are in the
database: they enter on another channel where they left. A dungeon that was running there is lost, as with a restart.

## A second copy of a game server

The server does not let two processes be the same one. A process that finds its core or one of its maps taken waits for it, at most as long as the
claim lasts (15 s for the core, 30 s for a map) and a little more, and says so in the log. The claim of a process that crashed runs out in that time
and the start goes on. A living process renews its claim, and as soon as that is seen the second stops, with exit code 78 and one of these lines:

```text
The server did not start: another process runs the core <address>:<port> on this cache. Stop it, or give this one its own Hosting:AdvertisedIpAddress and Port; a process that crashed frees it within 15 s
```

```text
The server did not start: another process of channel <id> holds the map <map> on this cache. A map is held by one process of a channel; if that process crashed, it is free again within 30 s
```

- After a crash, start it again at once: it waits by itself. A stop ends the wait.
- The first check needs the server to know its own address: with `Hosting:IpAddress` `0.0.0.0` and no `Hosting:AdvertisedIpAddress` it is left
  out (the log warns), and only the check of the maps remains.
- A process that was stuck for longer than those times may find that another took one of its maps. It logs an error each time it sees it, and
  lets nobody new into that map. Stop one of the two.

Every server, `Pallasite.Single` and the login server too, asks for its port for clients before it touches the database. When another program has
it, the server ends with exit code 78 and nothing is changed:

```text
The server did not start: the port <port> on <address> cannot be used (<what the system says>). Is a server already running? Stop it, or give this one another port
```

## Start and stop

**Start:** the database and the cache, then the login server, then the game servers. A server is ready when its log says
`Start listening for connections on <address>:<port>`. While the login server does not answer, the game servers let nobody in.

**Stop:** the game servers first, then the login server, then the cache and the database. Stop a process with Ctrl+C or `SIGTERM` and wait: a game
server ends with `Write-behind stopped: <n> changes written while stopping, 0 not written`. Your supervisor must allow it the time to do so, more
than the 10 s that Docker gives by default: see [Write-behind and shutdown](../configuration/write-behind.md).

## A server that dies

Nothing in Pallasite starts a dead server again: the program that runs it must. A game server started after a crash
waits by itself for what the dead process still held, so it can be started again at once.

**Docker Compose.** Give every service, the database and the cache too, a restart policy. This is only the part about
restarts, to add to your own services:

```yaml
services:
  auth:
    restart: unless-stopped
  game:
    restart: unless-stopped
    stop_grace_period: 70s # the stop writes what is waiting
```

A container that you stop by hand stays stopped. Docker does not tell exit code 78 apart: a server with wrong data or
a taken port, and a second copy refused because another process holds its lease, are started again and again. The pause
doubles, up to a minute, only between runs shorter than 10 s. Read the log.

**systemd.** One unit for each process; this one is for `Pallasite.Single` unpacked in `/opt/pallasite`:

```ini
[Unit]
Description=Pallasite
# add here the services of your database and cache, if they are on this machine
After=network-online.target
Wants=network-online.target

[Service]
User=pallasite
UMask=0077
WorkingDirectory=/opt/pallasite
Environment=DOTNET_ENVIRONMENT=Production
ExecStart=/opt/pallasite/Pallasite.Single
Restart=always
RestartSec=10
# wrong configuration or data: starting again changes nothing
RestartPreventExitStatus=78
TimeoutStopSec=70

[Install]
WantedBy=multi-user.target
```

With 10 s between starts, systemd keeps trying for as long as it takes, for example while the database is still coming
up after a reboot.

The time to stop, here and in Compose, is `StopSeconds + 40`: 70 s with the default of 30. See [Write-behind and shutdown](../configuration/write-behind.md).

**Windows.** `start-server.cmd` does not start the server again. This script does, and ends on a clean stop or on wrong
configuration or data. Save it beside the server, for example as `keep-running.cmd`:

```bat
@echo off
cd /d "%~dp0"
set DOTNET_ENVIRONMENT=Production
:run
"%~dp0Pallasite.Single.exe"
if %errorlevel%==0 goto :eof
if %errorlevel%==78 goto :eof
rem a wait of 10 s that also works with the input redirected, where timeout fails
ping -n 11 127.0.0.1 >nul
goto run
```

A restart policy does not see a server that hangs without ending. Watch its log and its metrics.

## A character that is not loaded

A character whose stored look does not exist (column `PlayerClass` of the table `Players`) is left out of the account's list, with the log line
`Character N is not loaded`. The player cannot use it or delete it, and its slot stays taken. Only staff can put it right, in the database.

## Backup and restore

The server makes no backups. Keep:

- the database (the accounts, the characters, the items, the logs), with the tools of your database;
- your own files in the `data` folder of each game server (everything but `quests/shipped`, which each version writes again);
- your `appsettings.Production.json` files or environment settings, and the key and credential files they name.

The cache is not part of the backup: it holds sessions, the claims above, the addresses of the maps and short counters.

To restore, stop every server, put the database and the files back, and start as above. Try it once before you need it.

With `Pallasite.Single`, the database is `data/database.db`: stop the server and copy every file whose name starts with `database.db`.

## Updating

1. Stop the game servers, then the login server.
2. Back up (above).
3. Put the new version in place, with your settings and data files.
4. Start the login server, then **one** game server, wait until it listens, then the others.

Each server brings the database up to date by itself when it starts; there is no command to run. An older version may not read an updated database,
so to go back, restore the backup. What changed for the management API is in [its page](management-api-changes.md).

## Decide before opening

| What | Default | Where |
|---|---|---|
| How long the log of items and yang is kept (`Movements:RetentionDays`). It deletes for good, and the log grows all the time without it | 0: everything | [Movements](../configuration/game.md#movements), with [how to keep a copy](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/item-history.md#size) |
| How long the log of game master commands is kept (`GmCommandLog:RetentionDays`) | 0: everything | [Auth settings](../configuration/auth.md#gm-command-log) |
| How long the log files are kept (`LogFiles:KeepDays`); they can hold addresses of players, so your privacy text should say this | 30 days | [LogFiles](../configuration/common.md#logfiles) |
| Connections from one address (`Hosting:MaxConnectionsPerIp`) | 5 | [Hosting](../configuration/common.md#hosting) |
| Wrong logins before a lock, and packet limits | on | [Hosting](../configuration/common.md#hosting) |
| Encryption of the connections. The original client does not speak it, and sends passwords in clear | off | [Cipher](../configuration/common.md#cipher-adr-005) |

The migrations create an account `admin` with a public password. Outside the `Development` environment the login server locks it at the start: run
your servers in `Production` (the default of .NET), and make your own accounts ([Account creation](account-creation.md)).
