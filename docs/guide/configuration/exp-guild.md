# Experience Table (Guild)

Equivalent to [exp.csv](exp.md) but for guild leveling


One line for each guild level, with the experience needed to leave it. A second column (the number of members, in older
files) is not read: a guild takes 32 members at level 1 and 2 more for each level. The log warns once, at start, when that
column differs.

A realm without this file has guilds that never go up a level: they stay at level 1, with 32 members and no skill
points. The log warns at start.
