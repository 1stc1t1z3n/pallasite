# The skills of the monsters

On by default (`Game:MonsterSkills:Enabled`, `docs/guide/configuration/game.md`). A monster uses skills when it has a row: an operator's row in
`Game:MonsterSkills:Monsters`, or else the classic row of the server (`Skills/ClassicRows.cs`). Nothing changes for a monster with no row.

## When a skill is used

- At the moment of an attack: the target within the plain attack range plus 15 % and the attack interval over.
- The monster's skills (one or two) are tried in their order. One is used if its cooldown is over and a draw of 50 % (the row) succeeds; the first that
  succeeds wins, otherwise it is a plain hit.
- Each skill has its own cooldown, from the moment it is used. A new monster has all of them ready.
- While the hits are still to come the monster stands; the next attack comes a whole interval after the last hit.

## Where and whom it hits

- The motion is shown to the players in view (`CharacterMove`, `MOB_SKILL`, the slot in the argument). There is no other warning.
- Every hit has a time, a distance and a radius. Its point lies that far straight ahead, towards the target of the moment the skill started, and stays
  there: stepping aside works. Distance 0 is around the monster.
- Everyone attackable within the radius of the point is hit, with no maximum number; never a player in a safe zone.
- Every player at the point is hit, also one who is fighting another monster.
- The point has no check for walls: a row with a long reach can hit behind one (the classic rows stay below 11 m).
- A monster that is stunned or dead at the time of a hit loses that hit.
- A push (a row's `PushUnits`) throws away from the monster only whom the hit hurt and left alive and not stunned (`Entity.Push`, below).

## The numbers, and whose they are

| What | From |
|---|---|
| Which skill, its level | the monster's slot in the monster table (`Skills`, 5 slots; the classic bosses use the first two) |
| Damage, cooldown | the skill's row of `skilltable.txt` when the data has one (the row's `CooldownSeconds` goes before it). Else the row's `DamagePercent` of the monster's melee attack less the defence, and `CooldownSeconds` |
| Times and distances of the hits | the row (`Hits`, at most 10); without any, one hit around the monster at the time of its motion file, else `FallbackWarningSeconds`. In the classic rows: no public source, as for the two slots and the 50 % |
| Radius, cooldown, damage percent, push of the classic rows | our choice: no public source |

The defence of each victim, its resistance and its bonus against skills count as against any skill (`Entity.Damage`).

## Options

- `WarningSeconds` of a row (0, off) makes every hit wait that much longer after the motion: our addition.
- `StunSeconds` of a row (0) stuns the main target: the monster's target if the hit reaches it, else whoever is nearest its point.
- A value outside its bounds stops the start with the message of the option; what comes from the data is clamped where it is read.

## The push

One rule for every push of the server (`Entity.Push`): the boss's `PushUnits` and the players' skills with the `CRUSH` flags (distance and stun of `Game:Skills:Crush*`, unchanged).

- Direction: from the pusher to the victim (to the right if both stand on the same point). The victim walks the line in steps of 25 units, the step the movement check samples with, and stops before the first step that is a wall, off the map or a cell without PvP. No step: no push and nothing is sent.
- In a copy a player is never pushed into the 300 units around the entry of his place, nor closer to it once inside them (the way out is near the entry).
- Not a player who trades or has a private shop open or visits one. One push in a tick for each victim, whatever pushes it. A boss's push also waits `MonsterSkills:PushCooldownSeconds` (1 s) since the last one; the players' skills have no cooldown, so their fights are as they were.
- Not changed: what a player's skill does to a monster that cannot move (`NO_MOVE`: it stays) and to a boss (it slides, as before).
- The client is told with the packet of the knockback (`SyncPositionOut`, GC 0x05) sent to the victim and to everyone who sees him. The place where he ends is the server's.
- The movement check of a pushed player goes on from the pushed place (`MovementValidator.Pushed`) with the budget he had: a push gives no free movement and being hit again and again does not carry him faster or across a wall. For 1.5 s a refused report of his client that is near the line between the old place and the new one (150 units) is dropped without counting as abuse: it was sent before the client got the push. Reports from afar count as always. A new push inside the window does not make it longer: it only gives it the new line, so being hit again and again does not keep it open. A plausible report is accepted as any walk from the pushed place.
- The older knockback (S2-08, a client's sync of a victim) uses the same `Pushed` for a player victim: the budget is kept and only late reports near the line are dropped. It used to fill the budget again on every hit.
- A client that ignores the push can walk back within its budget, so a boss's push does not bind a modified client. The server's place is the one that counts for hits and for the next checks. Accepted for now.
- The time of a push is always the server's, whoever pushes: the boss's cooldown counts from the last push, a player's skill included (the skill itself has no cooldown).

### A knockback from a player's blow counts for the cooldown

The end of a knockback that a client claims is the server's too (`SyncPositionHandler` gives the direction, `Entity.Push` marches the free ground, cut to `Game:Battle:MaxKnockbackUnits` for a player and `MaxKnockbackMonsterUnits` for a monster). It goes through the same `Push`, so it stamps the same time as a boss's push: a victim who has just been thrown is not thrown again at once by a boss. One push per tick, and none for a player who trades or keeps a shop.
