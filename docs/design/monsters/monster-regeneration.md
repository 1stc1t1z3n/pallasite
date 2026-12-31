# Monster regeneration (step 2 of the monsters)

Monsters recover life by their data, but only out of combat. Off by default (`Game:Battle:MonsterRegen`, see `docs/guide/configuration/game.md`);
with it off nothing changes.

## The rule

| | |
|---|---|
| Out of combat | no hit taken **and** no hit dealt by the monster for `MonsterRegenIdleSeconds` (10). Every hit counts, a skill and a poison tick too. A target does not matter: a player on a rock out of reach, with the monster below, does not hold the healing |
| Recovery | after that, every `RegenDelay` seconds (the data's unit, read as seconds) it recovers `RegenPercentage` of its maximum life, at least 1, never above the maximum |
| Where | where it stands. It does not walk home or teleport (no leash) |
| Who did damage | the list stays while it recovers partway (the shares are by damage dealt). At full life it is forgotten (with the last attacker), so somebody who hit it before it was whole gets no experience and no drop. A death or a respawn clears it, as before |
| Metins | never recover by default: the data gives them 1 to 2 % every 5 s, **but** they are broken in shifts by many groups and the spirit stones come from them. `MonsterRegenStones` turns it on. Our choice, not the data's |
| No data | `RegenPercentage` or `RegenDelay` of 0: it never recovers |

## What a player can do with it

- **Reset a boss:** leaving the boss alone for 10 s gives it back its life, at the pace of its data. A boss of level 72 with 32 % every 24 s is whole 75 s after the last
  hit, from half life. Break the fight, and the group that returns starts again.
- **Stop a rival's fight:** a rival has to be hit or hit something in 10 s, and any hit counts, so one member keeping the monster hit (or hit by it) is enough. A fight
  held by someone who only taps it every 9 s does not heal it either, and it hurts no one.
- **A pause that passes a boss on:** if every fighter stops for 10 s (a wipe, a wait for the group), the monster starts to recover, and the player who comes back and hits it first
  counts from then on, by the rule: nothing of the earlier hits is forgotten until it is whole. A long pause of the fighters can therefore pass a boss to whoever hits it next.
- **Kiting:** a monster that chases and does not hit for 10 s recovers, a kiter must hit.

## Cost on the tick

Only the monsters that lost life are looked at: the map keeps a list of them (`Map._hurt`), a monster enters on its first hit and leaves when whole, dead, or with no data to recover. A map of
4,000 whole monsters costs nothing; 500 hurt ones cost 500 comparisons of two numbers a tick and a heal each `RegenDelay` seconds (no allocation, no I/O).

## What the wiki says

The wiki shows the recovery only for a monster with `RegenPercentage` above 0 and only when the option is on: "recovers X % every Y s when left alone for 10 s".
