# Experience rules of a kill (BAL-04)

What holds in the code; the rest of BAL-04 (the normal level table and the loss on death) waits for the balance study.

## The cap per kill

A kill gives a player at most **a tenth of the experience their level needs** (`exp.csv`, the value of the level they are
at). It is applied last, to **each member's final share**: after the level factor, the party split and the **server rate**.
The order is the one of `game-loop-and-balance.md` (multipliers and the rate, then the cap), and it means the rate cannot be
a way around the cap. `PartyExperience.Cap`; at the last level (nothing needed) it does nothing, no experience is given there.

The cap is ours (a tenth). The official public wiki's page on experience says 20 %; we keep the tenth of the study.

Note on the pace: it costs about one minute in levels 1 to 5 (section 2.4 of the game loop study). At x2.5 a real level 1 monster is
cut: 37 experience becomes 30 (a tenth of the 300 that level 1 needs).

## Status points

3 points per level and one for every quarter of the level's experience, **only up to level 90** (`StatusPointRules`). From 91
the level gives nothing new: the total stays what level 90 ends with (270). A character above 90 keeps what it was given,
spent or not: the recalculation never takes points back from it; one that has fewer than 270 is topped up to it.

## The level table

One table for every monster, bosses included: the percentage of a kill's experience by the level of the monster against the
killer's (50 % at -10, up to 180 % at +15). It is the same table the item drops use by level difference
(`DeltaChances.OriginalNormal` is `ExperienceConstants.Table`), the one the approved leveling pace was studied with.

The loss of experience on death is not in yet; the proposed rule is in section 2.5 of the game loop study.
