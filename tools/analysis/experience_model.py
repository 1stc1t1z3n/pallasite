#!/usr/bin/env python3
"""Hours per level range under each level-difference table, cost of a death, cost of an upgrade.

The numbers of docs/design/characters/game-loop-and-balance.md, sections 2.4, 2.5 and 3.5. It is the hunting model of
section 2.2, cut down to the experience. The game data stays outside the repository: it is read from the paths
given and only aggregates are printed (CLAUDE.md, rule 9). Standard library only, a few seconds.

    python -I tools/analysis/experience_model.py                          # self-check only
    python -I tools/analysis/experience_model.py --share <server>/share --exp <data>/exp.csv
    python -I tools/analysis/experience_model.py --refine <data>/refine_proto.txt --set 19 [--scrolls <data>/refine_scrolls.txt]

--set is the upgrade set of the item at +0; its nine sets have to be consecutive.
"""
import argparse
import csv
import math
import os
import re

# Percent by (monster level - player level), -15 to +15.
ABOVE_REF = [105, 110, 115, 120, 125, 130, 135, 140, 145, 150, 155, 160, 165, 170, 180]
BELOW_NORMAL = [1, 5, 10, 20, 30, 50, 70, 80, 85, 90, 92, 94, 96, 98, 100, 100]
BELOW_BOSS = [1, 3, 5, 7, 15, 30, 60, 90, 91, 92, 93, 94, 95, 97, 99, 100]
TODAY = BELOW_BOSS + ABOVE_REF                                         # what the server uses for every monster
STUDY = BELOW_NORMAL + ABOVE_REF                                       # what the study (and the rates) assumed
WIKI = BELOW_NORMAL + [102 + 2 * i for i in range(14)] + [130]         # the public wiki
RATES = [(70, 2.0), (1, 2.5)]
PARTY = {1: 0, 2: 12, 3: 18, 4: 26, 5: 40, 6: 53, 7: 70, 8: 100}
RANGES = [(1, 9), (10, 19), (20, 29), (30, 39), (40, 49), (50, 59), (60, 69), (70, 79), (80, 89), (90, 98)]
MAPS = """metin2_map_a1 metin2_map_a3 metin2_map_b1 metin2_map_b3 metin2_map_c1 metin2_map_c3 map_n_snowm_01
metin2_map_n_desert_01 metin2_map_n_flame_01 map_n_threeway metin2_map_milgyo metin2_map_trent metin2_map_trent02
metin2_map_WL_01 metin2_map_nusluck01 Metin2_map_CapeDragonHead metin2_map_dawnmistwood metin2_map_BayBlackSand
metin2_map_Mt_Thunder metin2_map_skipia_dungeon_01 metin2_map_skipia_dungeon_02 metin2_map_spiderdungeon
metin2_map_spiderdungeon_02 metin2_map_spiderdungeon_03 metin2_map_devilcatacomb""".split()


def lines(path):
    with open(path, encoding="latin-1") as f:
        return f.read().splitlines()


def spawn_line(line):
    """(kind, number) of a line of a spawn file, or None. As the server's ParserService: columns by tabs, or by two spaces or more."""
    c = re.split(r" {2,}|\t+", line.strip())
    return (c[0][:1].lower(), int(c[10])) if len(c) >= 11 and not c[0].startswith("//") and c[10].strip().isdigit() else None


def rate(level, rates=RATES):
    return next(r for start, r in rates if level >= start)


def percent(table, me, mob):
    return table[max(0, min(30, mob - me + 15))]


# ---------------------------------------------------------------- hunting

class World:
    def __init__(self, share, exp):
        self.need = [0] + [int(x) for x in lines(exp) if x.strip()]
        conf = os.path.join(share, "conf")
        n = lambda r, *ks: [int(r[k] or 0) for k in ks]
        self.mobs, self.bosses = {}, []
        for r in csv.DictReader(lines(os.path.join(conf, "mob_proto.txt")), delimiter="\t", quoting=csv.QUOTE_NONE):
            if not r["VNUM"].strip().isdigit() or r["TYPE"] != "MONSTER":
                continue
            if r["RANK"] in ("BOSS", "KING"):
                self.bosses.append(n(r, "LEVEL", "EXP"))
            else:
                self.mobs[int(r["VNUM"])] = n(r, "LEVEL", "MAX_HP", "EXP", "DX", "HT", "DEF")
        weapons = []                                                    # +5 swords and two-handed, warrior
        for line in lines(os.path.join(conf, "item_proto.txt"))[1:]:
            c = line.split("\t")
            if (len(c) > 29 and c[2] == "ITEM_WEAPON" and c[3] in ("WEAPON_SWORD", "WEAPON_TWO_HANDED")
                    and "ANTI_MUSA" not in c[5] and int(c[0]) % 10 == 5):
                v = [int(x) for x in c[24:30]]
                weapons.append((int(c[15]) if c[14] == "LEVEL" else 0, (v[3] + v[4]) / 2, v[5], (v[1] + v[2]) / 4))
        self.weapon = self.best_weapons(weapons)
        loc = os.path.join(share, "locale", "english")
        group, sets = self.groups(os.path.join(loc, "group.txt")), self.groups(os.path.join(loc, "group_group.txt"))
        self.maps = {m: self.spawns(os.path.join(loc, "map", m), group, sets) for m in MAPS}

    @staticmethod
    def best_weapons(weapons):
        """For each level, the best of [(level, average damage, upgrade bonus, magic damage / 2)]."""
        return [max((w for w in weapons if w[0] <= lv), key=lambda w: w[1] + w[2] + w[3], default=(0, 0, 0, 0))
                for lv in range(100)]

    @staticmethod
    def groups(path):
        out, cur = {}, []
        for p in (x.split() for x in lines(path)):
            if not p or p[0].startswith("//"):
                continue
            if p[0] == "Group":
                cur = []
            elif p[0] == "Vnum":
                out[int(p[1])] = cur
            elif p[0] not in "{}" and p[-1].isdigit():
                member = p[0] == "Leader" or not p[1].isdigit()
                cur.append((int(p[-1]), 1.0) if member else (int(p[1]), float(p[2]) if len(p) > 2 else 1.0))
        return out

    def spawns(self, folder, group, sets):
        count = self.counts(folder, group, sets, self.mobs)
        total = sum(count.values())
        return [(w / total, *self.mobs[m]) for m, w in count.items()]

    @staticmethod
    def counts(folder, group, sets, wanted):
        """How many of each monster of `wanted` stand on the map at once, on average."""
        count = {}
        for name in ("regen.txt", "stone.txt", "boss.txt"):
            path = os.path.join(folder, name)
            for kind, v in filter(None, map(spawn_line, lines(path) if os.path.exists(path) else [])):
                if kind == "m":
                    got = [(v, 1.0)]
                elif kind == "g":
                    got = [(m, 1.0) for m, _ in group.get(v, [])]
                elif kind == "r":
                    total = sum(w for _, w in sets.get(v, [])) or 1
                    got = [(m, w / total) for s, w in sets.get(v, []) for m, _ in group.get(s, [])]
                else:
                    continue
                for m, w in got:
                    if m in wanted:
                        count[m] = count.get(m, 0) + w
        return count

    def hit(self, lv, dx, ht, df, mob_level, extra=0):
        st, my_dx = min(90, 4 + 2 * lv), min(90, 3 + (lv - 1) // 2)
        _, avg, plus, _ = self.weapon[lv]
        mine, his = (min(90, (d * 4 + lv * 2) // 6) for d in (my_dx, dx))
        aim = (mine + 210) / 300 - (his * 2 + 5) / (his + 95) * 0.3
        return max(3.0, (2 * st + avg * 2) * aim + lv * 2 + plus * 2 + extra - (mob_level + ht + df))

    def per_hour(self, lv, table, **kw):
        return self.best_map(lv, table, **kw)[0]

    def best_map(self, lv, table, rates=RATES, party=1, together=False, reach=8, cap=10, kpm=30, aoe=5, extra=0):
        """Best map for one player: experience per hour, its name, kills per hour. A party either hunts the same pack (together: it dies
        faster, the walk is not shared) or spreads over packs in range of each other (each kills as if alone)."""
        best, low = (0.0, "", 0.0), (1e9, (0.0, "", 0.0))
        for name, spawn in self.maps.items():
            if not spawn:
                continue
            exp = ttk = level = 0.0
            for w, mlv, hp, e, dx, ht, df in spawn:
                share = e * (100 + PARTY[party]) / 100 / party * percent(table, lv, mlv) / 100 * rate(lv, rates)
                exp += w * (min(share, self.need[lv] / cap) if cap else share)
                ttk += w * hp / (self.hit(lv, dx, ht, df, mlv, extra) * 1.5 * 1.5)    # hits per second, skills
                level += w * mlv
            fast = party if together else 1
            kills = min(kpm, 60 / (ttk / aoe / fast + 3)) * 60 * (1 if together else party)
            got = (exp * kills, name, kills)
            low = min(low, (level, got))
            if level <= lv + reach:
                best = max(best, got)
        return best if best[0] else low[1]

    def attacker_hours(self, party, attackers, extra, **kw):
        """Hours to 99 of a spread party in which some members have a flat attack bonus (section 4.5)."""
        rate_of = lambda lv, e: self.per_hour(lv, STUDY, party=party, extra=e, **kw)
        return sum(self.need[lv] * party / (rate_of(lv, 0) * (party - attackers) + rate_of(lv, extra) * attackers)
                   for lv in range(1, 99))

    def hours(self, table, **kw):
        return [self.need[lv] / self.per_hour(lv, table, **kw) for lv in range(1, 99)]


def first_levels(w, party, near, order):
    """Minutes for each level from 1 to 15 on the three first maps, on monsters up to `near` levels away, with the
    cap of a tenth of the level per kill: none, after the server rate, or before it."""
    seen, out = {}, []
    for name in ("metin2_map_a1", "metin2_map_b1", "metin2_map_c1"):
        for share, *mob in w.maps[name]:
            seen[tuple(mob)] = seen.get(tuple(mob), 0) + share
    for lv in range(1, 16):
        pack = {m: c for m, c in seen.items() if abs(m[0] - lv) <= near}
        exp = ttk = 0.0
        for (mlv, hp, e, dx, ht, df), c in pack.items():
            c, cap = c / sum(pack.values()), w.need[lv] / 10
            got = e * (100 + PARTY[party]) / 100 / party * percent(STUDY, lv, mlv) / 100
            exp += c * {"none": got * rate(lv), "after": min(got * rate(lv), cap), "before": min(got, cap) * rate(lv)}[order]
            ttk += c * hp / (w.hit(lv, dx, ht, df, mlv) * 1.5 * 1.5)
        out.append(w.need[lv] / (exp * min(30, 60 / (ttk / 5 + 3)) * party))
    return out


def by_range(hours):
    return [sum(hours[a - 1:b]) for a, b in RANGES] + [sum(hours)]


def show(title, columns):
    print(f"\n## {title}\n| Levels | " + " | ".join(columns) + " |\n|---|" + "---:|" * len(columns))
    data = [by_range(h) for h in columns.values()]
    for i, r in enumerate(RANGES + [("1", "98")]):
        base = data[0][i]
        print(f"| {r[0]}-{r[1]} | " + " | ".join(
            f"{d[i]:.1f}" + (f" ({d[i] / base * 100 - 100:+.1f} %)" if n else "") for n, d in enumerate(data)) + " |")


# ---------------------------------------------------------------- death

def death_loss(need, share, cap):
    return min(need * share, cap or math.inf)


# ---------------------------------------------------------------- upgrades

def smith(chances):
    """Attempts at each level when a failure destroys the item; the first number is also how many items it takes."""
    out, items = [], 1.0
    for p in reversed(chances):
        items /= p / 100
        out.insert(0, items)
    return out


def scroll(chances):
    """Attempts at each level when a failure takes one level (nothing is below the first)."""
    total, before = [0.0] * len(chances), [0.0] * len(chances)
    for i, p in enumerate(chances):
        p /= 100
        before = [((j == i) + (1 - p) * before[j]) / p for j in range(len(chances))]
        total = [a + b for a, b in zip(total, before)]
    return total


def upgrades(refine, first, scrolls):
    rows = {}
    for c in (x.split("#")[0].split() for x in lines(refine)):
        if c:
            rows[int(c[0])] = (int(c[2]), int(c[1]))
    chance, yang = zip(*(rows[first + i] for i in range(9)))
    ways = {"blacksmith, items": lambda k: smith(chance[:k]), "blessing": lambda k: scroll(chance[:k])}
    for c in (x.split("#")[0].split() for x in (lines(scrolls) if scrolls else [])):
        if len(c) == 11 and c[1] == "levels":
            ways["scroll with own chances, easier" if int(c[4]) > 65 else "scroll with own chances, harder"] = (
                lambda k, own=[int(x) for x in c[2:]]: scroll(own[:k]))
    print(f"\n## Upgrades from +0, set {first}: used on average (attempts, yang)")
    for name, way in ways.items():
        for k in (5, 6, 7, 8, 9):
            t = way(k)
            used = t[0] if name.startswith("blacksmith") else sum(t)
            print(f"{name} to +{k}: {used:,.1f} ({sum(t):,.0f}, {sum(x * y for x, y in zip(t, yang)):,.0f})")
    items = smith(chance)[0]
    print(f"still no +9 after {items:,.0f} items: {(1 - 1 / items) ** round(items):.0%}")


def selfcheck():
    assert len(TODAY) == len(STUDY) == len(WIKI) == 31 and WIKI[29:] == [128, 130]
    assert percent(STUDY, 50, 40) == 50 and percent(TODAY, 50, 40) == 30 and percent(WIKI, 50, 58) == 116
    assert spawn_line("m       502     502     200     200     0       0       1800s   100     1       8010") == ("m", 8010)
    assert spawn_line("ma\t1\t2\t3\t4\t0\t0\t5s\t100\t1\t101\t") == ("m", 101) and spawn_line("//m\t1") is spawn_line("") is None
    assert (rate(69), rate(70)) == (2.5, 2.0)
    assert smith([50, 50]) == [4, 2] and scroll([50, 50]) == [4, 2]
    assert round(sum(scroll([70, 40, 30])), 2) == 20.24    # a = 1/.7, b = (1 + .6a)/.4, c = (1 + .7b)/.3
    assert death_loss(1000, .03, 20) == 20 and death_loss(1000, .03, None) == 30


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--share")
    ap.add_argument("--exp")
    ap.add_argument("--refine")
    ap.add_argument("--set", type=int)
    ap.add_argument("--scrolls")
    a = ap.parse_args()
    selfcheck()
    if a.refine and a.set:
        upgrades(a.refine, a.set, a.scrolls)
    if not a.share or not a.exp:
        return
    w = World(a.share, a.exp)
    tables = {"Approved": STUDY, "Today": TODAY, "Wiki": WIKI}
    show("Alone, dedicated", {k: w.hours(t) for k, t in tables.items()})
    print("today's code, no cap per kill:", round(sum(w.hours(TODAY, cap=None)), 1),
          " wiki's cap of a fifth:", round(sum(w.hours(STUDY, cap=5)), 1))
    show("Alone, casual", {k: w.hours(t, kpm=10, aoe=2) for k, t in tables.items()})
    print("\n## Cap per kill on the first maps: minutes for levels 1-15 (1-3)")
    for near in (3, 5, 10):
        for n in (1, 2, 8):
            got = {o: first_levels(w, n, near, o) for o in ("none", "after", "before")}
            print(f"monsters within {near} levels, party of {n}: "
                  + ", ".join(f"{o} {sum(g):.1f} ({sum(g[:3]):.1f})" for o, g in got.items()))
    for text, kw in (("same pack", dict(together=True)), ("spread over near packs", {}),
                     ("spread, monsters up to 15 levels above", dict(reach=15))):
        for n in (2, 4, 8):
            show(f"Party of {n}, {text}", {k: w.hours(t, party=n, **kw) for k, t in tables.items()})
    print("\n## Party attack bonus, held from level 1 to 99 (the most it can do): hours to 99 without and with it")
    for n, k, extra in ((2, 1, 35), (4, 2, 35), (8, 2, 35), (8, 2, 50), (8, 3, 72), (2, 1, 72)):
        a, b = w.attacker_hours(n, 0, 0), w.attacker_hours(n, k, extra)
        print(f"party of {n}, {k} attackers with +{extra}: {a:.0f} {b:.0f} ({b / a * 100 - 100:+.1f} %)")
    wiki, ok = by_range(w.hours(WIKI)), by_range(w.hours(STUDY))
    print("\nrate that keeps the approved hours with the wiki table, by range:",
          [f"{r[0]}-{r[1]}: x{rate(r[0]) * a / b:.2f}" for r, a, b in zip(RANGES, wiki, ok)])
    fixed = by_range(w.hours(WIKI, rates=[(70, 2.1), (1, 2.7)]))
    print("wiki table with x2.7 and x2.1:", [f"{x:.1f} ({x / y * 100 - 100:+.1f} %)" for x, y in zip(fixed, ok)])
    print("\n## Bosses: one kill at the player's level, in minutes of hunting (median, most)")
    for lo, hi in RANGES[4:]:
        got = sorted(e * rate(lv) / w.per_hour(lv, STUDY) * 60 for lv, e in w.bosses if lo <= lv <= hi and e)
        if got:
            print(f"{lo}-{hi}: {got[len(got) // 2]:.1f}, {got[-1]:.1f}")
    print("\n## Death, 1 in 3, in minutes of play alone: level, hours of the level, then loss (each time / on average)")
    for lv in (20, 50, 75, 95):
        h, need = w.per_hour(lv, STUDY), w.need[lv]
        r = rate(lv)
        out = []
        for name, share, cap in (("3 % cap 800k", .03, 8e5), ("3 % cap 800k x rate", .03, 8e5 * r),
                                 ("3 % no cap", .03, None), ("1 % no cap", .01, None)):
            m = death_loss(need, share, cap) / h * 60
            out.append(f"{name}: {death_loss(need, share, cap):,.0f} = {m:.1f} / {m / 3:.1f}")
        print(f"{lv}: {need / h:.2f} h, {h:,.0f} exp/h; " + "; ".join(out))
    for cap in (8e5, 2e6):
        print(f"3 % reaches {cap:,.0f} at level", next(lv for lv in range(1, 99) if w.need[lv] * .03 > cap))


if __name__ == "__main__":
    main()
