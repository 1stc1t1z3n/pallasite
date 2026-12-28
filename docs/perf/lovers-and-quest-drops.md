# The lovers' items and the quest drops: what they cost

Two changes went into `main` with a measurement still owed: the love points and the lovers' items (PR 426), on the hits, and the second part of the quest language (PR 444), on the kill of a monster. Both were compared with the server just before them, with the benchmark on demand ([guide](../docs/Guides/benchmarks.md)).

**In short:** no case that could be judged costs more than 5 % more. The look at the quest drops got faster, most of all for a monster that no quest names. Two of the ten cases were too noisy to judge.

## Runs

| | Lovers' items (PR 426) | Quest language (PR 444) |
|---|---|---|
| Run | [52245119608](https://github.com/1stc1t1z3n/pallasite/actions/runs/52245119608) | [52245124602](https://github.com/1stc1t1z3n/pallasite/actions/runs/52245124602) |
| Date | 2026-12-28 | 2026-12-28 |
| Rounds | 32 | 40 |
| Processor (4 of its CPUs) | Intel Xeon Platinum 8573C | AMD EPYC 9V45 |
| Server before | `92079765c` | `main` at `1382f75da` with PR 442 (`e4876d26a`) |
| Server after | `842640991` | `123000f1b` |

The two ran on different processors, so the times of one do not compare with those of the other.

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

## What these runs do not answer

- **A hit by a married player.** Nobody in these cases has a partner. They show what PR 426 costs everybody else.
- **A drop of a script.** The quests of `QuestDropKill` are written in C#. The condition that a script puts on its drop is not timed.
- **The crowd.** `Crowd_Tick` was too noisy to judge.
- **Today's server.** Both pairs are of 2026-12-27. What came later is not in them.
- **A tick under load.** These are single calls on one thread, not the tick of a server with players.
