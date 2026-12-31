#!/usr/bin/env python3
"""The experience each level needs, 1 to 99: writes src/Libraries/Game.Server/Data/exp.csv (BAL-10).

A curve of our own: level 1 needs 300 and each level needs a fixed percentage more than the one before. The percentage
changes every ten levels, level 90 adds a step, and the numbers are rounded to three digits. The parameters were chosen
so that the total of each range stays within 2 % of the reference curve, which is only read, from a path, to compare.
Standard library only. See docs/design/characters/game-loop-and-balance.md, section 2.6.

    python -I tools/analysis/experience_curve.py                                      # self-check, writes the file
    python -I tools/analysis/experience_curve.py --reference <data>/exp.csv [--share <server>/share]     # compares too
"""
import argparse
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
# the one copy: the server embeds this file and uses it when the data folder has no exp.csv
EXP_CSV = os.path.join(HERE, "..", "..", "src", "Libraries", "Game.Server", "Data", "exp.csv")
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
import experience_model as model  # noqa: E402

FIRST, LEVELS = 300, 99
GROWTH = [78, 28, 19.5, 11.5, 9, 7.5, 9.5, 11.5, 12.5, 8.5]       # percent per level: up to 9, 10-19, ... 90-99
STEP_LEVEL, STEP = 90, 25                                         # percent more, once: the last stretch


def curve():
    value, out = float(FIRST), []
    for level in range(1, LEVELS + 1):
        if level > 1:
            value *= 1 + GROWTH[level // 10] / 100
        if level == STEP_LEVEL:
            value *= 1 + STEP / 100
        out.append(int(float(f"{value:.3g}")))
    return out


def selfcheck(need):
    assert len(need) == LEVELS and need[:3] == [300, 534, 951]
    assert all(a < b for a, b in zip(need, need[1:]))
    assert need[-1] < 2 ** 31                                     # fits a signed number too


def compare(need, path, share):
    reference = [int(x) for x in model.lines(path) if x.strip()][:LEVELS]
    print("## Total of each range: ours, reference, difference")
    for a, b in model.RANGES + [(1, 98)]:
        ours, theirs = sum(need[a - 1:b]), sum(reference[a - 1:b])
        print(f"{a}-{b}: {ours:,} {theirs:,} {ours / theirs * 100 - 100:+.1f} %")
        assert abs(ours / theirs - 1) < .02
    gaps = [(n / r - 1, i + 1) for i, (n, r) in enumerate(zip(need, reference))]
    print("one level, furthest below and above:", *(f"level {lv}: {g:+.0%}" for g, lv in (min(gaps), max(gaps))))
    if not share:
        return
    old = model.World(share, path)
    new = model.World(share, EXP_CSV)
    for name, kw in (("dedicated", {}), ("casual", dict(kpm=10, aoe=2))):
        model.show(f"Hours alone, {name}", {k: w.hours(model.STUDY, **kw) for k, w in (("Reference", old), ("Ours", new))})
        for k, w in (("reference", old), ("ours", new)):
            h = w.hours(model.STUDY, **kw)
            print(k, {m: round(sum(h[:m - 1]), 1) for m in (30, 50, 75, 90, 99)})
    for lv in (20, 50, 75, 95):
        loss = model.death_loss(new.need[lv], .03, 8e5 * model.rate(lv))
        print(f"death at {lv}: {loss:,.0f}, {loss / new.per_hour(lv, model.STUDY) * 60:.1f} min")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--reference")
    ap.add_argument("--share")
    a = ap.parse_args()
    need = curve()
    selfcheck(need)
    with open(EXP_CSV, "w", encoding="ascii", newline="\n") as f:
        f.write("\n".join(map(str, need)) + "\n")
    if a.reference:
        compare(need, a.reference, a.share)


if __name__ == "__main__":
    main()
