# The lovers' items and the quest drops: what they cost

Two changes went into `main` with a measurement still owed: the love points and the lovers' items (PR 426), on the hits, and the second part of the quest language (PR 444), on the kill of a monster. Both were compared with the server just before them, with the benchmark on demand ([guide](../guide/guides/benchmarks.md)).

**In short:** no case that could be judged costs more than 5 % more. The look at the quest drops got faster, most of all for a monster that no quest names. Two of the ten cases were too noisy to judge.

Two questions stayed open, and were measured afterwards on one server each ([below](#a-married-player-and-the-drops-of-scripts)): a hit with all the lovers' items costs about 0.1 µs more, and the look at the drops of 5 script quests about 0.1 µs a kill. Neither needs anything done.

## Runs

| | Lovers' items (PR 426) | Quest language (PR 444) |
|---|---|---|
| Run | [52245119608](https://github.com/1stc1t1z3n/pallasite/actions/runs/52245119608) | [52245124602](https://github.com/1stc1t1z3n/pallasite/actions/runs/52245124602) |
| Date | 2026-12-28 | 2026-12-28 |
| Rounds | 32 | 40 |
| Processor (4 of its CPUs) | Intel Xeon Platinum 8573C | AMD EPYC 9V45 |
| Server before | `92079765c` | `main` at `1382f75da` with PR 442 (`e4876d26a`) |
| Server after | `842640991` | `123000f1b` |

The two ran on different processors, so the times of one do not compare with those of the other. The same goes for the two later runs.

## How the pairs were made

Each pair is two commits that differ, in the server, by the one PR. The benchmark code is the same on both sides, with the probe as it was on that day, which waits until the compiler has finished. The commits were on branches made for the runs and deleted afterwards.

- **PR 426:** its merge commit and the first parent of it. The cases existed on both sides already.
- **PR 444:** its merge commit on GitHub, `3a0b7a617`, does not serve. It merged the PR into a later branch that already had the quest language, so against its first parent it shows other work (the key items of the dungeons). The PR reached `main` together with a later one. The server after is therefore the last commit of the PR's own work, and the server before is what that work was built on: `main` as the PR had it, merged with PR 442.
- `QuestDropKill` came with PR 444, so the server before did not have it. It was added there. Its set-up names the drops of a quest in the way that each server has; that is outside what is measured.

## Results

The CPU time of the thread for one call: the median change and its 95 % interval. Above 0 costs more. "Before against itself" is a copy of the server before, measured in the same rounds: when its interval goes over 2 %, nothing is said of the case. "Within 5 %" says that it is not more than 5 % slower, also when it is much faster. The machines did not count instructions.

### Lovers' items (PR 426)

| Case | Before, one call | Before against itself | After | |
|---|---:|---|---|---|
| `Player_Attack_Tick`, 10 players | 2,985 ns | -0.05 % [-1.05, +0.48] | +0.09 % [-0.50, +0.48] | within 5 % |
| `Player_Attack_Tick`, 50 players | 6,127 ns | -0.62 % [-1.28, +0.28] | -0.14 % [-0.68, +0.66] | within 5 % |
| `MobCrowdAttack_Tick`, motion of 1.4 s | 13,538 ns | -1.00 % [-1.56, -0.38] | +0.26 % [-0.73, +0.78] | within 5 % |
| `Crowd_Tick` | 559,074 ns | -0.94 % [-3.23, +2.49] | -2.05 % [-4.15, -0.85] | not judged: too much noise |
| `KillCommon` | 3,668 ns | -0.36 % [-0.85, +0.36] | +0.42 % [-0.18, +1.22] | within 5 % |

The four cases that could be judged show no change: each interval has 0 in it, and none goes over +1.3 %.

### Quest language (PR 444)

| Case of `QuestDropKill` | Before, one call | Before against itself | After | |
|---|---:|---|---|---|
| `NotNamed`, no quests | 3,702 ns | -1.64 % [-3.09, +0.01] | -2.30 % [-2.91, +0.18] | not judged: too much noise |
| `NotNamed`, 5 quests | 3,303 ns | -0.05 % [-1.76, +1.17] | -3.41 % [-4.26, -2.11] | within 5 % |
| `Named`, 5 quests | 4,043 ns | -1.08 % [-1.93, -0.18] | -2.42 % [-3.42, -1.38] | within 5 % |
| `LookNotNamed`, 5 quests | 54 ns | +0.11 % [-1.01, +1.79] | -79.42 % [-79.69, -79.07] | within 5 % |
| `LookNamed`, 5 quests | 690 ns | +0.59 % [-1.59, +1.78] | -6.57 % [-8.86, -5.92] | within 5 % |

`NotNamed` is the kill of a monster that no quest names, `Named` of one that a quest names. The two `Look` cases are the look at the quest drops alone, without the kill around it.

- The look at a monster that no quest names went from 54 ns to about 11 ns: the drops are now found by the kind of the monster.
- That saves about 43 ns of a kill of 3,303 ns, a little over 1 %. The kill with 5 quests measured 3.41 % less, so the look does not explain all of it. A change of this size should not be read closely.
- The PR gave 414 to 484 ns for the same look before the change, from a machine in use and with another tool. The gain is there in both; its size is the one of this page.

## A married player, and the drops of scripts

Nobody has a partner in the cases above, and their quests are written in C#. PR 594 added cases for both. Each was run with one commit against itself, so here the answer is the difference between the rows of one table, and the last column says only how steady the run was.

| | A hit by a married player | A kill with script quests |
|---|---|---|
| Run | [52256062656](https://github.com/1stc1t1z3n/pallasite/actions/runs/52256062656) | [52256003492](https://github.com/1stc1t1z3n/pallasite/actions/runs/52256003492) |
| Date | 2026-12-28 | 2026-12-28 |
| Rounds | 54 | 40 |
| Processor (4 of its CPUs) | Intel Xeon Platinum 8370C | AMD EPYC 7763 |
| Server | `4f9250b99` | `198c047ce` |

| Case | One call | Against itself | Against itself, again | |
|---|---:|---|---|---|
| `CoupleAttack.Hit`, no partner | 2,148 ns | -0.28 % [-0.82, +0.44] | -0.34 % [-1.15, +0.41] | within 5 % |
| `CoupleAttack.Hit`, a partner | 2,184 ns | +0.07 % [-1.01, +0.68] | -0.09 % [-0.73, +0.37] | within 5 % |
| `CoupleAttack.Hit`, a partner and all the lovers' items | 2,235 ns | -0.16 % [-0.66, +0.28] | -0.28 % [-0.96, +0.40] | within 5 % |
| `QuestDropKill.Scripted`, no quests | 2,492 ns | +1.08 % [+0.05, +2.26] | -1.70 % [-2.77, -0.52] | not judged: too much noise |
| `QuestDropKill.Scripted`, 5 quests | 2,702 ns | +1.19 % [-0.28, +2.38] | -1.41 % [-2.59, +0.23] | not judged: too much noise |
| `QuestDropKill.LookScripted`, no quests | 8 ns | +0.00 % [-0.13, +0.06] | +0.06 % [-1.75, +1.88] | within 5 % |
| `QuestDropKill.LookScripted`, 5 quests | 107 ns | +0.11 % [-0.45, +0.73] | -0.31 % [-0.66, +0.13] | within 5 % |

### What a difference between two rows says

The intervals compare a case with itself. None of them is about the difference between two cases, which may also differ by their place in the run and by the world that each one makes. The table of PR 444 shows how far that can go: there a kill with no quests measured 3,702 ns and one with 5 quests 3,303 ns, though quests cannot make a kill cheaper. So a difference gives a size, and a small one next to a long call gives not even that.

- **The lovers' items: about 90 ns a hit, 4 %.** That is more than the run moves against itself. It includes what the items bring about, such as more critical and piercing hits and their effects for the players in view.
- **A partner without items: not told apart from none.** The 36 ns between the two rows are under 2 %.
- **The look at the drops of 5 scripts: about 100 ns, some 20 ns a quest.** This one is clear: the call is short, steady, and 13 times that of no quests.
- **The whole kill with 5 scripts: no number.** The rows are 210 ns apart, but both were too noisy to judge, and the table of PR 444 was wrong by more. The look is made once a kill, so its 100 ns are the better answer.

### Whether something has to be done

No. A server on which 1,000 monsters die in a second, each in front of a player with 5 such quests, spends 0.1 ms of that second on their drops. With 5,000 hits in a second, all by players with every lovers' item, the items take less than 0.5 ms of it. The cost of the look grows with the quests of a player that name the same monster; 5 is the most that was measured.

## What these runs do not answer

- **What the lovers' items cost outside a hit.** Working out what they give, once a second and when the equipment changes, is not in the cases. Nor is what a married player costs when a monster hits him, or at a kill.
- **A drop that falls.** In the cases with scripts the drops are looked at and never fall, so the item on the ground is not timed.
- **A quest that counts kills.** The scripts here only drop an item.
- **The crowd.** `Crowd_Tick` was too noisy to judge.
- **What came later.** The two pairs are of the server of 2026-12-27, the two runs after them of 2026-12-28.
- **A tick under load.** These are single calls on one thread, not the tick of a server with players.
