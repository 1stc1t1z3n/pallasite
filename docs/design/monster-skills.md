# The skills of the monsters (step 3)

Off by default: `Game:MonsterSkills:Enabled`, and the monsters it applies to are the rows of `Game:MonsterSkills:Monsters` (`docs/docs/Configuration/game.md`).
With it off, or for a monster with no row, nothing changes. The first boss is turned on, tried in the game, and then the next one.

## Where each number comes from

| What | From |
|---|---|
| Which skill, its level | the monster's slot in the mob_proto (`Skills`, 5 slots of skill and level). The table row says the slot |
| Radius, damage formula, cooldown, the share of the others in the area, the type | the skill's row in `skilltable.txt` (a number above 255 for a monster's skill: `ISkillManager.GetMonsterSkill`) |
| The damage factor of the boss | already in `Entity.MeleeSkillBase` (the monster's `DamageMultiply`): not multiplied again |
| The time between the motion and the blow | the monster's motion file (first event of type 4 of its `SPECIAL` motion, `AnimationManager`), else `WarningSeconds` of the row, else `FallbackWarningSeconds` (0.6 s) |
| First use, chance, stun | our row (`MonsterSkillRow`) |

Nothing of one monster is fixed in the code.

## How a boss casts

- It is asked every tick while it has a target in reach of its normal hit. The first cast comes 2 to 4 s (the row) after the fight began, then every cooldown (counted from the start of
  the cast). The next normal hit waits a whole interval after a cast. A pause of 10 s without a fight starts the wait again.
- It casts only if somebody who can be hurt is in the radius, and with the chance of the row (100 %); a miss rolls again a second later.
- The cast is the `CharacterMove` packet with `MOB_SKILL` and the slot in its argument (to the players in view): the client plays the special motion. After the warning
  the blow lands on everyone in the radius at that moment: **whoever left the radius is not hit, whoever came in is**. Never a player in a safe zone (as a normal hit).
- The damage is the skill's formula (power at its level `k`, the boss's attack `atk`), then the defence of each victim and its resistances, like a skill of a player on a monster's victim, and `Entity.Damage`
  as a hit from the boss: it counts as a hit for the recovery out of combat, and a stunned or dead boss does not land a cast that was in its warning.
- No limit of victims (`MaxHit` empty). The stun of the main target is `StunSeconds` of the row (0 by default: a stun every few seconds takes the game out of the player's hands).

## Not done

- **The throw.** A crush of a player throws the victims; the server has no push of an entity (not for the players' skills either), so a boss's does not throw yet.
- The special motion's blow in the original is a sphere of radius 150 placed 300 in front of the boss; we use the skill's radius (300) around the boss, only the time comes from the motion.
- Only one skill for a monster (the row's slot); the other slots wait for another boss that needs them.

## Bounds, the main victim and the motion files

- Options are checked when the server starts (`Game:MonsterSkills`): fallback warning 0.1 to 10 s, fallback cooldown 1 to 600 s; in a row slot 0 to 4, first use 0 to 60 s with the minimum not above the maximum, chance 0 to 100, warning 0 to 10 s, stun 0 to 10 s. A value outside them stops the start with the message of the option.
- What comes from the data is clamped to the same bounds where it is read (cooldown from the skill's formula, warning from the motion file). A formula or a file that gives NaN, infinity or a time that is not above 0 takes the fallback; nothing throws in the load or in the tick.
- After a cast the next normal hit waits the monster's own attack interval (the one of its motion and attack speed), not a fixed 2 s.
- The motion files of the skills are read only with `Game:MonsterSkills:Enabled` on, and only for the monsters listed in `Monsters`. A bad file cannot stop a start with the skills off; with them on, an unreadable file is logged and the skill takes the fallback warning.
- The main victim (the full damage and the stun) is the boss's target if it is inside the radius, else the nearest player in it.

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
