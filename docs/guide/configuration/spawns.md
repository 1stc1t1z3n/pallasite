# Spawn files

Each map has up to four files in `data/maps/<map>/`: `regen.txt`, `npc.txt`, `stone.txt` and `boss.txt`. They have the same format, and one that does not exist is
skipped. Files made for other servers often need two changes before Pallasite reads them: tabs between the columns, and a unit in the time.

```tsv
//type	x	y	rangeX	rangeY	z	direction	time	chance	max	id
m	384	385	10	10	0	0	90s	100	1	101
r	120	240	30	30	0	0	5m	100	1	900
```

- **The columns are separated by one or more tabs, or by two or more spaces.** One space does not separate: the line is read as if it had fewer columns.
- A line needs all the 11 columns; more are ignored. Empty lines and lines that start with `//` are skipped.
- **`time` is a whole number and one unit: `s`, `m` or `h`.** `90s` is right. `90` (no unit) and `1m30s` (two) are not, and stop the reading.

| Column | |
|---|---|
| `type` | `m` a monster, `g` a group of `group.txt`, `r` one group, drawn, of a collection of `group_group.txt`. A second letter `a` (`ga`) is read and not used yet: what attacks first is in `mob_proto`. `e` and `s` are read and spawn nothing |
| `x`, `y` | The centre, in cells from the corner of the map (256 cells for each unit of size in [atlasinfo.txt](atlasinfo.md)) |
| `rangeX`, `rangeY` | How far from the centre they may appear |
| `z` | Not used |
| `direction` | 0 is any direction; 1 to 8 are fixed |
| `time` | How long after the death it comes back |
| `chance`, `max` | Read, and not used yet: they need to be whole numbers up to 32767 |
| `id` | The number of the monster, group or collection |

A line that cannot be read stops the whole map, and the error does not say which line it is. `pallasite-wiki-export` ([guide](../Guides/wiki-export.md)) reads the
files with the same code and names the map: it is a quick way to check all of them without starting the server.
