"""Runs the base, a copy of the base and the target in turns, in a random order in each round, and writes the table.

measure.py <folder of the builds> <plan> <base commit> <target commit> <minutes>
measure.py --check     tries the verdicts with made up rounds
"""
import math
import os
import random
import statistics as st
import subprocess
import sys
import time

LIMIT = 5.0  # percent: rule 5 of CLAUDE.md
NOISE = 2.0  # percent: when the base against itself goes over this, nothing is said of the target
ROUNDS = 10  # fewer than these can agree by chance
BUILDS = ("base", "copy", "target")


def run(folder, name, plan):
    results = f"{folder}/{name}.txt"
    if os.path.exists(results):
        os.remove(results)
    out = subprocess.run(["dotnet", f"{folder}/{name}/Game.Benchmarks.dll", "probe", "run", plan, results], capture_output=True, text=True,
                         timeout=900)
    if out.returncode != 0 or not os.path.exists(results):
        print(out.stdout[-3000:], out.stderr[-3000:], file=sys.stderr)
        raise SystemExit(f"The {name} did not end well ({out.returncode})")
    rows = {}
    with open(results, encoding="utf-8") as lines:
        for line in lines:
            case, cpu, count = line.rstrip("\n").split(";")
            rows[case] = (float(cpu), float(count))
    return rows


def interval(values):
    """The median and its 95 % interval, by drawing the rounds again"""
    medians = sorted(st.median(random.choices(values, k=len(values))) for _ in range(4000))
    return st.median(values), medians[100], medians[3899]


def text(v):
    return f"{v[0]:+.2f} % [{v[1]:+.2f}, {v[2]:+.2f}]"


def verdict(copy, change, rounds):
    if rounds < ROUNDS:
        return "not judged: too few rounds"
    if copy[1] < -NOISE or copy[2] > NOISE:
        return "not judged: too much noise"
    if change[2] < LIMIT:
        return "within 5 %"
    return "**slower than 5 %**" if change[1] > LIMIT else "not settled"


def table(rounds, base, target, cases):
    lines = [
        "## Benchmark",
        "",
        f"Base `{base[:9]}`, target `{target[:9]}`, {len(rounds)} rounds. The median change and its 95 % interval; above 0 costs more. The target is "
        f"compared with the two runs of the base in the same round. When the base against itself goes over {NOISE:g} % nothing is judged.",
    ]
    shared = [c for c in cases if all(c in r[b] for r in rounds for b in BUILDS)]
    for index, metric, unit in ((1, "Instructions", ""), (0, "CPU time of the thread", " ns")):
        if not shared or any(r[b][c][index] <= 0 for r in rounds for b in BUILDS for c in shared):
            lines += ["", f"### {metric}", "", "This machine does not count them."]
            continue
        lines += ["", f"### {metric}", "", "| Case | Base, one call | Base against itself | Target | |", "|---|---:|---|---|---|"]
        for c in shared:
            one = st.median(r["base"][c][index] for r in rounds)
            copy = interval([(r["copy"][c][index] / r["base"][c][index] - 1) * 100 for r in rounds])
            change = interval([(r["target"][c][index] / math.sqrt(r["base"][c][index] * r["copy"][c][index]) - 1) * 100 for r in rounds])
            lines.append(f"| {c} | {one:,.0f}{unit} | {text(copy)} | {text(change)} | {verdict(copy, change, len(rounds))} |")
    for c in cases:
        if c not in shared:
            lines += ["", f"The target does not have the case {c}."]
    return "\n".join(lines) + "\n"


def check():
    random.seed(1)

    def made_up(cost, noise, rounds=40):
        draw = lambda k: (1000 * k * random.gauss(1, noise), 0.0)
        return table([{"base": {"x": draw(1)}, "copy": {"x": draw(1)}, "target": {"x": draw(cost)}} for _ in range(rounds)], "a" * 40, "b" * 40, ["x"])

    assert "| within 5 % |" in made_up(1.01, 0.01)
    assert "| **slower than 5 %** |" in made_up(1.08, 0.01)
    assert "| not settled |" in made_up(1.05, 0.01)
    assert "| not judged: too much noise |" in made_up(1.0, 0.2)
    assert "| not judged: too few rounds |" in made_up(1.0, 0.0001, 9)
    assert "This machine does not count them." in made_up(1.0, 0.01)


def main():
    folder, plan, base, target, minutes = sys.argv[1:6]
    with open(plan, encoding="utf-8") as lines:
        cases = [line.split(";")[0] for line in lines if line.strip()]
    print(f"{len(cases)} cases:", *cases, sep="\n  ", flush=True)
    rounds, end = [], time.monotonic() + float(minutes) * 60
    while not rounds or time.monotonic() < end:
        order = random.sample(BUILDS, k=len(BUILDS))
        started = time.monotonic()
        rounds.append({build: run(folder, build, plan) for build in order})
        print(f"round {len(rounds)}: {time.monotonic() - started:.0f} s", flush=True)

    report = table(rounds, base, target, cases)
    print(report)
    if "GITHUB_STEP_SUMMARY" in os.environ:
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
            summary.write(report)


if __name__ == "__main__":
    check() if sys.argv[1:] == ["--check"] else main()
