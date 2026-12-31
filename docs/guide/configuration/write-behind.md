# Write-behind and shutdown

Everything the game changes is written to the database by a background queue. When the server stops, the queue is the last
service to stop and drains what it still holds.

```json
{ "WriteBehind": { "StopSeconds": 30, "LagWarningSeconds": 30 } }
```

- `StopSeconds` (default 30): how long the drain may take, counted from the moment the queue starts to stop. No other service can
  use this time up. If the database does not answer, the stop ends after this time with a critical log that says how many changes
  were lost, and a last line says how many were written and how many were not.
- `LagWarningSeconds` (default 30, 0 to 3600, 0 turns it off): see "Is the queue keeping up?" below.
- The host's own shutdown time is raised to `StopSeconds + 30` by the server.

## What your supervisor must allow

A supervisor that kills the process earlier than the drain ends loses saves. Allow at least `StopSeconds + 40` seconds
(70 s with the defaults): the `StopSeconds + 30` of the server, and a margin.

- Docker kills 10 s after the stop signal by default: use `docker stop -t 70`, `stop_grace_period: 70s` in a compose file, or
  `terminationGracePeriodSeconds: 70` in Kubernetes.
- systemd: `TimeoutStopSec=70`.

## Is the queue keeping up?

The game never waits for the database: a change goes into the queue and is written a moment later. If the database is slow or
down, the queue grows and the game goes on, but a crash then loses everything that was still waiting. These numbers say how far
behind it is. They are metrics of the meter `Pallasite:Persistence` (OpenTelemetry/Prometheus), and the first two also
come in the management API's health answer (`WriteQueueLength`, `WriteQueueOldestSeconds`).

| Metric | What it is | Normal | Worry when |
|---|---|---|---|
| `WriteBehindPending` | changes waiting to be written | 0 to a few hundred; goes up in a burst (a boss drop, a save of everybody) and back down within seconds | it keeps climbing for a minute, or stays above 10,000 (the log also warns at every 10,000) |
| `WriteBehindOldestWaitSeconds` | age of the oldest change that is not written | under 1 s | above 10 s for more than a minute; while the database is down it grows by one every second |
| `WriteBehindBatchMs` (histogram) | time to commit one batch of up to 256 changes, retries included | a few ms to 100 ms | the p99 passes 1 s: the database is slow (disk, locks, network) |
| `WriteBehindRetries` | batches that failed and were tried again | 0 | any increase that does not stop: look at the error lines above it |
| `WriteBehindDeadLetters` | units the database refused for good (the player is disconnected and logs in again from the database) | 0 | any: read the error line, it has the ids and the counts |
| `WriteBehindStaleSessionWrites` | writes refused because a later session of the player exists | 0 or rare | many: two cores serve the same character |
| `WriteBehindCommitted` | changes written since the start | rises with play | it stops rising while `WriteBehindPending` is above zero: the queue is stuck |

The log says it too, once, without a line per batch:

- `Write-behind is late: the oldest of N waiting changes is S s old (limit L s)` when the oldest change has waited more than
  `LagWarningSeconds`, and `Write-behind caught up` when it is back under. Between the two the only extra lines are the
  errors of the failed attempts.
- `Write-behind is N changes behind the database` at every 10,000 waiting.

What to do: first see whether the database answers (`SELECT 1`, its own logs, disk space, locks held by a backup or a
migration). While it is down nobody is disconnected and nothing is lost as long as the server keeps running, so do not
restart the game: a restart drains the queue only for `StopSeconds`. When it answers again the queue empties by itself.
