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

A ready file with 99 levels is in the repository, `docs/design/data/exp.csv`: copy it to the data folder.
