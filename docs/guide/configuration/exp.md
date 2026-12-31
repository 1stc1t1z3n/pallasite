# Experience Table

A CSV file with information about how much experience is required per level.

* The file has only one column.
* All values must be only digits (no delimiter)
* No comments allowed
* Each line represents the exp needed to acquire the next level. The line number represents the current level
* This file implicitly defines the maximum level

# Example

```csv
300
534
951
1690
3010
5360
9540
17000
30200
38700
```

* This would make a level 1 player require 300 experience to level up to level 2.
* This would set the max level to 10

Without a file in the data folder the server uses the table built into it, our own curve of 99 levels (`src/Libraries/Game.Server/Data/exp.csv`, written by `tools/analysis/experience_curve.py`), and says so in the log at start: which table and how many levels. A file in the data folder replaces it.
