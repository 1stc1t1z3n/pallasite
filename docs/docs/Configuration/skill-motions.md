# Skill motions

An optional CSV file, `skill_motions.csv`, in the data folder. It tells the server how long the motion of each skill takes and which move packet announces it, so that:

* the hits of a cast count while its motion lasts (its last hit plus a margin for the network, 1500 ms at least) and not for a fixed time;
* the move packet of a cast is checked: its motion number must belong to a skill the player has, at a grade he has reached.

Without the file the server knows no lengths: every skill has the generous window of `Game:Skills:CastWindowMs` (3500 ms), and the motion number of a class skill is not checked against the player's skills (the saddle is: no class motion on a horse, no riding motion on foot). The log says at start which of the two it is.

The lengths belong to the realm's own data (they come from its motion files), so the file is never part of this repository.

## Format

* One row for each skill and grade: `skill,grade,motion,last_hit_ms`.
* `skill`: the skill number (1 to 255).
* `grade`: 0 normal, 1 master, 2 grand master, 3 perfect master. A grade a skill has no row for takes the nearest lower one.
* `motion`: the number the move packet carries for the skill at grade 0 (1 to 127). The packet carries this number plus 25 for each grade.
* `last_hit_ms`: milliseconds from the use of the skill to its last hit or arrow (0 to 60000).
* A line that starts with `#`, an empty line, and a header (its first field is not a number) are skipped. A line that does not parse is skipped and counted in the log.

## Example

An invented one:

```csv
skill,grade,motion,last_hit_ms
46,0,16,1900
46,1,16,1900
77,0,3,800
```

* The skill 46 announces itself with motion 16 (41 at grade 1). Its hits count until 1900 + 500 = 2400 ms after the use.
* The skill 77 has a short motion: its window is the 1500 ms minimum, not 800 + 500.
* Every other skill has `CastWindowMs`.
