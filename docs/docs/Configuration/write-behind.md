# Write-behind and shutdown

Everything the game changes is written to the database by a background queue. When the server stops, the queue is the last
service to stop and drains what it still holds.

```json
{ "WriteBehind": { "StopSeconds": 30 } }
```

- `StopSeconds` (default 30): how long the drain may take, counted from the moment the queue starts to stop. No other service can
  use this time up. If the database does not answer, the stop ends after this time with a critical log that says how many changes
  were lost, and a last line says how many were written and how many were not.
- The host's own shutdown time is raised to `StopSeconds + 30` by the server.

## What your supervisor must allow

A supervisor that kills the process earlier than the drain ends loses saves. Allow at least `StopSeconds + 30` seconds
(60 s with the defaults):

- Docker kills 10 s after the stop signal by default: use `docker stop -t 60`, `stop_grace_period: 60s` in a compose file, or
  `terminationGracePeriodSeconds: 60` in Kubernetes.
- systemd: `TimeoutStopSec=60`.
