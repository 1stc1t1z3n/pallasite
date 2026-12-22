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
