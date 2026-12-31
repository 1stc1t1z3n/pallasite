#!/usr/bin/env python3
"""Hunting on real spawn places under two respawn rules, what followers left behind add up to, and what a death and the recovery cost.

The numbers of docs/design/characters/classic-pace-2.md. The data folder of the server is given, only read, and only aggregates are
printed (CLAUDE.md, rule 9). Standard library only, about three minutes, on three cores.

    python -I tools/analysis/respawn_model.py                 # self-check only, with made-up places
    python -I tools/analysis/respawn_model.py --data <data>
"""
import argparse
import heapq
import math
import multiprocessing
import os
import random
import re
import sys
from statistics import mean, stdev

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
import experience_model as model  # noqa: E402
import first_hour  # noqa: E402
import server_data  # noqa: E402

WALK, BODY, LOOT = 4.5, 5, 1.0          # metres a second on foot; seconds a body stays; seconds a monster costs besides the blows
SKILLS, AOE = 1.5, 5                     # the hunting model's own: skills over plain hits, monsters a blow reaches
BOOT = 16                                # the classic starts the clocks of a map within this many seconds of each other
RANGE, FLOOR = 50, 1 / 3                 # metres of a party; the lowest factor of the dynamic respawn
AREAS = [("1-15", "metin2_map_a1", 10, 0, 15), ("30-45", "map_n_threeway", 38, 35, 45), ("60-75", "metin2_map_n_flame_01", 70, 60, 75)]
PLACES, WARM, HOURS = 60, 1800, 2
LOSS = [(63, 1), (45, 2), (28, 3), (10, 4)]                              # the classic's % of the level, from level
LOW_SP = 1.05                            # skills over plain hits when the SP pays for a tenth of them
RULES = {"today": ("death", False), "today, dynamic on": ("death", True), "classic": ("clock", BOOT), "classic, clocks spread": ("clock", None)}
SEEDS = 10
# three attack skills of a branch, and whether its SP comes back as a caster's; the level, and how far the mastery is (0 to 1)
CASTS = {"warrior, body": ((1, 2, 5), False), "warrior, mind": ((16, 17, 18), False), "ninja, dagger": ((31, 32, 33), False), "shaman, dragon": ((91, 92, 93), True)}
MASTERY = {10: .2, 38: .5, 70: .8}
BLUE = 27005                             # the medium blue potion


class Monster:
    def __init__(self, level, seconds, exp=0.0, yang=0.0, items=0.0):
        self.level, self.seconds, self.exp, self.yang, self.items = level, seconds, exp, yang, items


class Place:
    def __init__(self, x, y, every, draws):
        self.x, self.y, self.every, self.draws = x, y, every, draws       # draws: the groups one of which comes, the leader first


class Field:
    """Places under a rule. A group that stands is a list of monsters, its leader first; `left` are monsters whose leader is gone."""

    def __init__(self, places, rule, dice, others=0, limit=None, followers_left=False, careless=0.0):
        self.places, (self.rule, self.how), self.dice, self.limit = places, rule, dice, limit
        n, self.careless = len(places), careless                          # careless: the chance that a follower is left alive
        self.group, self.left, self.taken, self.gone = [None] * n, [[] for _ in places], [False] * n, [0.0] * n
        self.others, self.followers_left, self.events, self.order, self.refused = others, followers_left, [], 0, 0
        for i, p in enumerate(places):
            self.group[i] = list(dice.choice(p.draws))
            if self.rule == "clock":
                self.at(p.every + dice.random() * (self.how or p.every), i)
        self.full = self.standing() + others

    def at(self, when, i):
        self.order += 1
        heapq.heappush(self.events, (when, self.order, i))

    def standing(self):
        return sum(len(g or ()) for g in self.group) + sum(map(len, self.left))

    def advance(self, now):
        while self.events and self.events[0][0] <= now:
            when, _, i = heapq.heappop(self.events)
            if self.group[i] is None and self.gone[i] <= when:
                if self.limit is None or len(self.left[i]) < self.limit * max(map(len, self.places[i].draws)):
                    self.group[i] = list(self.dice.choice(self.places[i].draws))
                else:
                    self.refused += 1
            if self.rule == "clock":
                self.at(when + self.places[i].every, i)

    def killed(self, i, start, end):
        """The whole group (or only its leader, the followers left standing) and what was left at the place are dead between the two times."""
        p = self.places[i]
        if self.followers_left:
            self.left[i] += self.group[i][1:]
            self.gone[i] = end + BODY
        else:
            self.left[i] = [m for m in self.group[i][1:] + self.left[i] if self.dice.random() < self.careless] if self.careless else []
            self.gone[i] = self.dice.uniform(start, end) + BODY           # the leader is any of the group
        self.group[i] = None
        if self.rule == "death" and not self.followers_left:
            share = max(FLOOR, (self.standing() + self.others) / self.full) if self.how else 1
            self.gone[i] = end + BODY + p.every * share
            self.at(self.gone[i], i)


def hunt(places, rule, hunters, dice, party=False, hours=HOURS, **kw):
    """Hunters who go to the nearest group that stands, kill it all and go on. A party keeps together: each has his
    own group, and the experience of a monster is already the share of one member."""
    who = [[p.x, p.y] for p in (dice.choice(places) for _ in range(hunters))]     # before the field: the same under each rule
    f = Field(places, rule, dice, **kw)
    if party:
        who = [list(who[0]) for _ in who]
    turn, end = [(dice.random(), h, None) for h in range(hunters)], WARM + hours * 3600
    heapq.heapify(turn)
    kills, exp, yang, items, idle, waits, longest, since, groups = 0, 0.0, 0.0, 0.0, 0.0, 0, 0.0, [None] * hunters, 0
    while turn:
        now, h, job = heapq.heappop(turn)
        if now >= end:
            break
        f.advance(now)
        if job is not None:
            i, start = job
            f.taken[i] = False
            dead = f.group[i][:1] if f.followers_left else f.group[i] + f.left[i]
            f.killed(i, start, now)
            if now >= WARM:
                groups += 1
                kills += len(dead)
                exp += sum(m.exp for m in dead)
                yang += sum(m.yang for m in dead)
                items += sum(m.items for m in dead)
        me = who[h]
        free = [i for i, g in enumerate(f.group) if g and not f.taken[i]]
        far = lambda i, a: math.hypot(places[i].x - a[0], places[i].y - a[1])
        if party and free:
            middle = [mean(w[0] for w in who), mean(w[1] for w in who)]
            free = [i for i in free if far(i, middle) <= RANGE] or [min(free, key=lambda i: far(i, middle))]
        if not free:
            if since[h] is None:
                since[h] = now
            heapq.heappush(turn, (min(now + 5, max(now + .1, f.events[0][0])) if f.events else now + 5, h, None))
            continue
        if since[h] is not None:
            if now >= WARM:
                wait = now - max(WARM, since[h])
                idle, waits, longest = idle + wait, waits + 1, max(longest, wait)
            since[h] = None
        i = min(free, key=lambda i: far(i, me))
        f.taken[i] = True
        there = f.group[i][:1] if f.followers_left else f.group[i] + f.left[i]
        start = now + far(i, me) / WALK
        me[:] = places[i].x, places[i].y
        heapq.heappush(turn, (start + max(max(m.seconds for m in there), sum(m.seconds for m in there) / AOE) + LOOT * len(there), h, (i, start)))
    return dict(kills=kills / hours / hunters, exp=exp / hours / (1 if party else hunters), yang=yang / hours / hunters, items=items / hours / hunters,
                idle=idle / hours / 3600 / hunters, wait=idle / waits if waits else 0.0, longest=longest, standing=f.standing(), full=f.full - f.others,
                refused=f.refused / hours, groups=groups / hours)


def runs(make, n=SEEDS):
    return [make(random.Random(seed)) for seed in range(n)]


def average(results):
    return {k: mean(r[k] for r in results) for k in results[0]}


def change(now, before, key):
    """The change in percent, seed by seed (the same seed starts at the same place), and twice its standard error."""
    d = [(a[key] / b[key] - 1) * 100 for a, b in zip(now, before)]
    return f"{mean(d):+.0f} ± {2 * stdev(d) / len(d) ** .5:.0f} %"


# ---------------------------------------------------------------- the data

def load(folder):
    import drop_tables as t
    data = t.Data(folder)
    return data, t.Drops(data, t.tables()), t


def seconds(text):
    return int(re.match(r"\d+", text)[0]) * {"m": 60, "h": 3600}.get(text[-1], 1)


def area(folder, loaded, name, level, low, high, party=1, skills=SKILLS):
    """The groups of a map with a mean level from low to high: (all its places, how many monsters the map has)."""
    data, drops, t = loaded
    w, known = data.world, {}
    rate, need = model.rate(level), data.world.need[level]

    def monster(v):
        if v not in known:
            mob = data.mobs[v]
            near = model.percent(model.STUDY, level, mob["level"]) / 100
            hit = w.hit(level, mob["dx"], mob["ht"], mob["defence"], mob["level"])
            known[v] = Monster(mob["level"], mob["hp"] / (hit * 1.5 * skills),
                               min(mob["exp"] * (100 + model.PARTY[party]) / 100 / party * near * rate, need / 10) / need,
                               near * drops.yang(v) * t.YANG_CHANCE[mob["rank"]] * t.YANG_LUCK, near * sum(p for _, p in drops.per_kill(v)))
        return known[v]

    group, sets = (w.groups(os.path.join(folder, f)) for f in ("group.txt", "group_group.txt"))
    out, count = [], 0.0
    for line in model.lines(os.path.join(folder, "maps", name, "regen.txt")):
        c = line.split()
        if len(c) < 11 or c[0][0] not in "mgr" or not c[10].isdigit():
            continue
        v = int(c[10])
        ids = {"m": [[v]], "g": [[m for m, _ in group.get(v, [])]], "r": [[m for m, _ in group.get(s, [])] for s, _ in sets.get(v, [])]}[c[0][0]]
        draws = [[monster(m) for m in g] for g in ids if g and all(m in w.mobs for m in g)]
        if not draws:
            continue
        count += mean(map(len, draws))
        if low <= mean(m.level for g in draws for m in g) <= high:
            out.append(Place(int(c[1]), int(c[2]), seconds(c[7]), draws))
    return out, count


def ground(places, n):
    """The n places nearest to the middle one of the area (the place with the smallest reach to n neighbours)."""
    near = lambda p: sorted(places, key=lambda q: math.hypot(p.x - q.x, p.y - q.y))[:n]
    reach = lambda p: math.hypot(near(p)[-1].x - p.x, near(p)[-1].y - p.y)
    order = sorted(places[::max(1, len(places) // 60)], key=reach)
    return near(order[len(order) // 2]), reach(order[len(order) // 2])


# ---------------------------------------------------------------- recovery

def sp_back(most, caster, how):
    """SP each 3 seconds: today standing (in a fight too), or the classic in a fight and at rest with full life."""
    if how == "today":
        return 15 + most * 5 // 100
    if how == "fight":
        return 2 + most // (100 if caster else 200)
    return 10 + most * 3 // 100 if caster else 9 + most // 100


def sp_cost(rows, k):
    """SP a second of skills cast whenever they are ready: [(SP at 0, SP more at full mastery, seconds)]."""
    return sum((a + b * k) / wait for a, b, wait in rows)


def recovery(folder, loaded):
    data = loaded[0]
    table = {c[0]: c for c in (x.split("\t") for x in model.lines(os.path.join(folder, "skilltable.txt"))) if len(c) > 11}
    potion = data.items[BLUE]
    out = ["\n## SP a second: skills cast whenever they are ready"]
    for level, k in MASTERY.items():
        for who, (skills, caster) in CASTS.items():
            rows = [(*map(int, re.fullmatch(r"(\d+)\+(\d+)\*k", table[str(v)][8]).groups()), int(table[str(v)][11])) for v in skills]
            most = 200 + 20 * (min(90, 6 + 2 * level) if caster else 3) + 20 * (level - 1)
            cost, (now, fight, rest) = sp_cost(rows, k), (sp_back(most, caster, h) / 3 for h in ("today", "fight", "rest"))
            drunk = (cost - fight) * 3600 / potion["values"][1]
            out.append(f"  {level} {who}: bar {most}, cost {cost:.1f}, today {now:.1f}, classic {fight:.1f} ({fight / cost:.0%}); the bar lasts {most / (cost - fight):.0f} s, "
                       f"fills by resting in {most / now:.0f} -> {most / rest:.0f} s; {drunk:.0f} blue potions an hour, {drunk * potion['buy']:,.0f} yang")
    out.append("\n## Life a second in a fight: a warrior in +3 pieces, a group of the ground's mean size, two seconds between blows")
    blows = {r[0]: r for r in (server_data.MONSTER.unpack_from(data.rows, at) for at in range(0, len(data.rows), server_data.MONSTER.size))}
    for _, name, level, low, high in AREAS:
        here = {m: c for m, c in data.standing[name].items() if m in data.world.mobs and low <= data.mobs[m]["level"] <= high}
        size = mean(len(g) for p in area(folder, loaded, name, level, low, high)[0] for g in p.draws)
        vitality = 4 + level - 1
        worn = [data.items[f[1] + 3]["values"] for f in (data.best(kind, level) for kind in ("BODY warrior", "HEAD warrior", "SHIELD", "FOOTS")) if f]
        guard, life = level + int(.8 * vitality) + sum(v[1] + 2 * v[5] for v in worn), 600 + 40 * vitality + 40 * (level - 1)
        dealt = 0.0
        for m, c in here.items():
            b = blows[m]                                               # 18 strength, 19 dexterity, 22-23 damage, 37 times
            hit = ((2 * b[18] + b[22] + b[23]) * first_hour.rating(b[19], 3, b[6]) + 2 * b[6]) * b[37] - guard
            dealt += max(3, hit) / 2 * size * c / sum(here.values())
        back = (15 + life // 100) / 3
        out.append(f"  {level}: life {life}, a group takes {dealt:.0f}, the classic gives back {back:.0f} ({back / dealt:.0%})")
    return out


# ---------------------------------------------------------------- the report

def one_area(job):
    folder, (title, name, level, low, high) = job
    loaded = load(folder)
    alone, count = area(folder, loaded, name, level, low, high)
    four, _ = area(folder, loaded, name, level, low, high, party=4)
    size = mean(len(g) for p in alone for g in p.draws)
    middle, radius = ground(alone, PLACES)
    index = {id(p): i for i, p in enumerate(alone)}
    here = lambda ps: [ps[index[id(p)]] for p in middle]
    inside = count - sum(mean(map(len, p.draws)) for p in middle)
    few = here(area(folder, loaded, name, level, low, high, skills=LOW_SP)[0])
    out = [f"\n## {title}: {name}, player of {level}; {len(alone)} places, groups of {size:.1f}, every {sorted({p.every for p in alone})} s; "
           f"ground of {PLACES} places in {radius:.0f} m",
           "| Who | Rule | Kills/h | Change | Level %/h | Change | Yang/h | Pieces/h | Nothing to kill | A wait | Longest |\n|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|"]
    cases = [("one", here(alone), 1, False, inside), ("party of 4", here(four), 4, True, inside),
             ("12, each alone", here(alone), 12, False, 0), ("24, each alone", here(alone), 24, False, 0)]          # the whole map as crowded as this ground
    for who, places, n, party, others in cases:
        got = {rule: runs(lambda dice: hunt(places, how, n, dice, party, others=others)) for rule, how in RULES.items()}
        if who == "one":
            got["classic, short of SP"] = runs(lambda dice: hunt(few, RULES["classic"], 1, dice, others=others))
            got["classic, clocks spread, short of SP"] = runs(lambda dice: hunt(few, RULES["classic, clocks spread"], 1, dice, others=others))
        for rule, all_ in got.items():
            r = average(all_)
            out.append(f"| {who} | {rule} | {r['kills']:.0f} | {change(all_, got['today'], 'kills')} | {r['exp'] * 100:.1f} | {change(all_, got['today'], 'exp')} | "
                       f"{r['yang']:,.0f} | {r['items']:.1f} | {r['idle']:.0%} | {r['wait']:.0f} s | {r['longest']:.0f} s |")
    out.append("\nFollowers left standing, classic: monsters over a full ground after 1 h and 4 h")
    for limit in (None, 1, 2):
        ends = [average(runs(lambda dice: hunt(here(alone), RULES["classic"], 1, dice, followers_left=True, limit=limit, hours=h), 3)) for h in (.5, 3.5)]
        out.append(f"  limit {limit}: " + ", ".join(f"{r['standing'] / r['full']:.1f} x" for r in ends))
    out.append("A third of the followers left alive: refills an hour that a limit held back")
    for n in (1, 12):
        for limit in (1, 2):
            r = average(runs(lambda dice: hunt(here(alone), RULES["classic"], n, dice, careless=1 / 3, limit=limit), 5))
            out.append(f"  {n} hunters, limit {limit}: {r['refused']:.1f}")
    return "\n".join(out)


def deaths(data):
    out = ["\n## A death: % of the level lost on average (1 in 3), and minutes of hunting (dedicated, and casual), today and classic"]
    for level in (10, 20, 28, 38, 45, 55, 63, 70, 85, 95):
        need, cap = data.world.need[level], 800_000 * model.rate(level)
        pace = [data.world.per_hour(level, model.STUDY, kpm=k, aoe=a) / 60 for k, a in ((30, 5), (10, 2))]
        cost = [min(need * p / 100, cap) / 3 for p in (3, next(p for start, p in LOSS if level >= start))]
        out.append(f"  {level}: " + " -> ".join(f"{c / need:.2%} ({c / pace[0]:.1f} min, {c / pace[1]:.1f} min)" for c in cost))
    return out


def report(folder):
    with multiprocessing.Pool(len(AREAS)) as pool:
        for text in pool.imap(one_area, [(folder, a) for a in AREAS]):
            print(text)
    loaded = load(folder)
    print("\n".join(deaths(loaded[0]) + recovery(folder, loaded)))


def selfcheck():
    one = lambda **k: [Place(0, 0, 60, [[Monster(1, 1, 1), Monster(1, 1, 1)]])]
    clock, death = ("clock", 1e-9), ("death", False)
    # one place, one hunter: the clock fills it once a round; from the death it takes the kill and the body too
    a, b = (hunt(one(), r, 1, random.Random(1), hours=10)["kills"] for r in (clock, death))
    assert abs(a - 120) < 1 and abs(b - 2 * 3600 / (60 + BODY + 3.5)) < 4, (a, b)
    # nothing is counted twice, and a place never gets two groups while the leader lives
    f = Field(one(), clock, random.Random(1))
    f.advance(1000)
    assert f.standing() == 2
    # followers left standing: today the place waits for them, the clock goes on without end, a limit stops it
    grows = lambda rule, **k: hunt(one(), rule, 1, random.Random(1), followers_left=True, hours=2, **k)["standing"]
    assert grows(death) == 1 and grows(clock) > 120 and grows(clock, limit=2) <= 6
    # a thin map comes back sooner
    f = Field(one() * 4, ("death", True), random.Random(1))
    for i in range(4):
        f.killed(i, 0, 0)
    assert abs(f.gone[3] - BODY - 60 * FLOOR) < 1e-6 and f.gone[0] > f.gone[3]


    # recovery: a bar of 1,000 and of 2,580, and two skills of 100 and 60 SP every 10 s at half mastery
    assert [sp_back(1000, False, h) for h in ("today", "fight", "rest")] == [65, 7, 19]
    assert [sp_back(2580, True, h) for h in ("today", "fight", "rest")] == [144, 27, 87]
    assert sp_cost([(50, 100, 10), (40, 40, 10)], .5) == 16
    assert change([dict(k=11), dict(k=22)], [dict(k=10), dict(k=20)], "k") == "+10 ± 0 %"


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--data")
    a = p.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    selfcheck()
    print("self-check ok")
    if a.data:
        report(a.data)


if __name__ == "__main__":
    main()
