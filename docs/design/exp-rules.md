# Experience rules of a kill (BAL-04)

What holds in the code; the rest of BAL-04 (the normal level table and the loss on death) waits for the balance study.

## The cap per kill

A kill gives a player at most **a tenth of the experience their level needs** (`exp.csv`, the value of the level they are
at). It is applied last, to **each member's final share**: after the level factor, the party split and the **server rate**.
The order is the one of `game-loop-and-balance.md` (multipliers and the rate, then the cap), and it means the rate cannot be
a way around the cap. `PartyExperience.Cap`; at the last level (nothing needed) it does nothing, no experience is given there.

The cap is ours (a tenth). The official public wiki's page on experience says 20 %; we keep the tenth of the study.

Note on the pace: at x2.5 a mob that gives more than 12 experience at level 1 (300 needed, cap 30) is cut. Real mobs of a level
give much less than a tenth of the level at their own level, so normal hunting is untouched; the cap only bites on kills far
above the player (the "power leveling" it exists for).

## Status points

3 points per level and one for every quarter of the level's experience, **only up to level 90** (`StatusPointRules`). From 91
the level gives nothing new: the total stays what level 90 ends with (270). A character above 90 keeps what it was given,
spent or not: the recalculation never takes points back from it; one that has fewer than 270 is topped up to it.

## The level tables

The experience of a kill by the level difference now comes from two tables as data, one for bosses (rank boss or king) and one
for the rest (`ExperienceConstants`), chosen by the monster. Both hold today's values, so the pace does not move; the normal
table of the original (the wiki's, 50 % at -10 and 130 % at the most) is a change of numbers in one array once the study says
what it does to the launch rates.
