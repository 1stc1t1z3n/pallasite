# The order of a plain hit

The steps of `Entity.Damage` after the attack value is made (`MeleeAttack`, `ArrowDamage`), in the order the classic game takes them, and where ours differs.

| Step | Ours |
|---|---|
| The attack value, the defence, the floor of 1 to 5 under 3, then the weapon resistance of the victim (an arrow: the distance, then the resistance) | the same (`MeleeAttack`, `ArrowDamage`) |
| Poison, stun and slow of the worn items roll: a plain hit with damage above 0, every shot even for 0; before the block is known, a block does not cancel them | the same, at the top of `Damage`; nothing for a hidden victim; nothing for a victim a mode or a safe place refuses; double shot's one shared hit is a skill and rolls none |
| Block (melee) or dodge (arrow): the hit does 0 and everything after stops | the same |
| Reflection of a plain melee hit: the share of the damage so far goes back, before the critical | the amount is taken from the damage so far; it is dealt at the end of the hit, to an attacker who is still there, and only if the victim lived. The reflect of a magic hit (reflect curse) is ours: it takes the final damage |
| Critical (x 2), then piercing (the victim's defence added back, not doubled) | the same |
| Life and spirit steal: 1 hit in 10, the percent of the smaller of the damage so far and what the victim has; the victim loses it on top of the damage | the same; a player victim's spirit goes down by it (never below 0), a monster's spirit is not touched (its life is the base) |
| The percent bonuses of the attacker (normal-hit damage) and of the victim (normal-hit defence, at most 99) | the same |
| The dark protection of a sura: a share of the damage goes from the spirit | the same, for a poison tick too |
| The item shop's defence and attack percents (at most -200 and +300) | not built: MISSING |
| 90 % of the damage of a player on a map of another kingdom | the same |
| The ruler's blessing of the kingdom (+10 % for the attacker's, -10 % for the victim's) | left out (our choice) |
| No damage in a safe place; half damage of a stone-skin monster under its limit | the safe place is checked first (nothing is rolled); the stone skin is not built |

The steal is taken from the damage at its step, so the dark protection, the defence bonus and the 90 % rule after it do not reduce it; a hit that ends at 0 after the shield or the 90 % can still steal. What the thief takes is never more than the life the victim has, and the bonus has no limit. The damage tally of a monster counts the damage and the stolen life together, up to the life it had, so a steal that makes the kill is the killing hit; the number shown to players stays the damage of the hit. The poison tick looks at the map where the poisoner stands at that tick for the 90 % rule.

What a skill gives back on a plain hit (Enchanted Blade: life; a skill with spirit: spirit) is a rule of its own, taken at the same step as the items' steal and after it: its own roll (`Game:Battle:SkillStealChance`, 80 % of the plain hits), the skill's percent of the smaller of the damage and the life the victim had (also for spirit), rounded down. The victim loses nothing extra, so it is not in the damage tally. Plain hits and shots only, nothing on a blocked or dodged one, the same on players and monsters. The items' steal and the skill's can work on the same hit, each with its roll. An attack skill that absorbs by itself is a third rule, left as it is.

## One hit before and after

Attacker with life steal 30 %, critical 100 %, normal-hit damage +20 %; victim with reflect 100 %. A hit of 500 after the defence and the floor, 1 in 10 draw won, victim with 5000 life.

| | Before | After |
|---|---|---|
| Critical | 500 -> 1000 | 500 -> 1000 |
| The bonus +20 % | 1200 | 1200 |
| Damage the victim takes | 1200 | 1200 |
| Life the thief gets | 30 % of 1200 = 360 | 30 % of 1000 = 300 |
| Life the victim loses besides | 0 | 300 (1500 in all) |
| Damage reflected back on the attacker | 100 % of 1200 = 1200 | 100 % of 500 = 500 |
| Stun item 100 %, victim blocks (100 %) | no stun, no damage | stun, no damage |
| Shot of 0 damage, stun item 100 % | no stun | stun |
