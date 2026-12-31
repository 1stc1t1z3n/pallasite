# Docker

One container with the login server and the game server (`Pallasite.Single`): SQLite and an in-memory cache, nothing else to
install. You need Docker with Compose, and the game data of your own client.

## Start

1. Take a copy of the repository and go to the folder of the [`compose.yaml`](https://github.com/1stc1t1z3n/pallasite/blob/main/src/Executables/Single/compose.yaml):

    ```sh
    git clone https://github.com/1stc1t1z3n/pallasite.git
    cd pallasite/src/Executables/Single
    ```

2. Make a `data` folder there (`src/Executables/Single/data`) and put your game data in it: `item_proto`, `mob_proto`,
   `atlasinfo.txt` and the rest, as in the [user guide](user.md#quickstart).
3. Build the image and start it. The first build takes several minutes:

    ```sh
    docker compose up -d --build
    docker compose logs -f
    ```

It is ready when the log says `Start listening for connections` for port 11002 and for port 13001, and
`docker compose ps` says `healthy`. It accepts players of this machine only.

Run the commands on this page in that folder. From the root of the repository, add
`-f src/Executables/Single/compose.yaml` after `docker compose`.

### A published version

From the first version tag on, the image is also in the registry, and nothing has to be built. Put `compose.yaml` alone in
a folder, the `data` folder beside it, and name the version (the tag `v1.2.3` is the image `1.2.3`) in a `.env` file there:

```sh
PALLASITE_VERSION=1.2.3
```

Then `docker compose pull` and `docker compose up -d`.

## Accounts

There is no registration in the server. Stop it, make the account, start it again:

```sh
docker compose stop
docker compose run --rm pallasite create-account
docker compose start
```

It asks for the name and the password; the password is not shown, and it goes nowhere else. It also prints the delete code
of the account. To make a character a GM, see [First account](user.md#first-account-outside-development).

## Players from other machines

Set `PALLASITE_ADDRESS` to the IP address your players use (a name does not work), in a `.env` file beside `compose.yaml`:

```sh
PALLASITE_ADDRESS=203.0.113.10
```

If that address belongs to your router or to a cloud NAT and not to this machine, add `PALLASITE_BIND=0.0.0.0`.
Then `docker compose up -d`. The connections are not encrypted by default ([Cipher](../configuration/common.md#cipher-adr-005)).

Docker opens published ports past the firewall of a Linux host (ufw, firewalld), so with `PALLASITE_BIND=0.0.0.0` the
server is open to all who can reach the machine.

Do not change the two port numbers: the server tells the client to come to 13001.

### The address the server sees

The server limits connections (`Hosting:MaxConnectionsPerIp`, 5) and wrong logins (`Hosting:MaxLoginFailuresPerIp`, 10)
for each player address. Behind Docker's NAT that address is not always the player's:

- On this machine only (the default), every connection comes from one address of Docker's network.
- Docker Desktop and rootless Docker can do the same to players of other machines. Docker Engine on Linux normally keeps
  their addresses.
- A proxy or load balancer in front of the server also gives all players one address.

Look at the `New connection from` lines of the log after two players are in. If they show one address for both, all players
share the limits: the sixth connection is refused, and ten wrong passwords lock everybody out for 5 minutes. For a public
server use Docker Engine on Linux, or raise both limits (below) knowing that they then protect less.

## Settings

Any [setting](../configuration/index.md) goes in `environment:` of the service, with `__` for `:`:

```yaml
    environment:
      Hosting__MaxConnectionsPerIp: "0"
```

A wrong setting stops the server and Docker starts it again, with a longer pause each time. `docker compose ps` then says
`Restarting`, and `docker compose logs` has the reason, usually in a line that starts with `The server did not start`
(exit code 78). Run `docker compose stop` while you correct it.

## Data, backup and update

| In the container | What it is |
|---|---|
| `/gamedata` | your `data` folder, read only. Read at the start: restart after a change. Your own quests go in `data/quests` |
| `/var/lib/pallasite` | the volume `pallasite_state`: the database (`database.db` and its `-wal` and `-shm` files) and the log files |

On Linux the files of `data` must be readable by user 1654.

**Backup**, with the server stopped, so that the database is whole:

```sh
docker compose stop
docker compose cp pallasite:/var/lib/pallasite ./backup
docker compose start
```

**Update:** back up, then `git pull` and `docker compose up -d --build`; with a published version, change `PALLASITE_VERSION`,
then `docker compose pull` and `docker compose up -d`. The volume stays, and the new version brings the database up to date. `docker compose down` keeps the volume too; `docker compose down -v` **deletes** it, with every account.

Keep `stop_grace_period: 70s`: the stop writes what is waiting ([Write-behind and shutdown](../configuration/write-behind.md)).
With `docker stop`, add `-t 70`.
