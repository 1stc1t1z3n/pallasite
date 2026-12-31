#!/usr/bin/env python3
"""The numbers of horse-numbers.md: a rider's attack against the same character on foot, medals, tests, prices and experience.

Reads a server's data folder and prints aggregates; nothing of that data is written to this repository (CLAUDE.md, rule 9).
The curves of the horse here are ours. Standard library only, a few seconds.

    python -I tools/analysis/horse_numbers.py                         # self-check and the horse's own table
    python -I tools/analysis/horse_numbers.py --data <server>/data
"""
import argparse
import os
import re
import struct
import sys
from collections import Counter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
import experience_model as model  # noqa: E402
import server_data  # noqa: E402

# ---- guesses
WALK, PICK = 2.0, 1.0        # of the 3 seconds a kill costs in the hunting model: riding shortens only the first
SPEED = 2.6                  # horse against person (horse.md)
PACK = 5                     # monsters in a pack, as the hunting model
SWITCH = 2.0                 # seconds to get on and off for each pack, when one fights on foot
CAST = 1.0                   # seconds of a skill
REACH = 3                    # monsters of a pack that a normal hit touches; a splash skill touches them all
YANG = {10: 35_300, 20: 23_400, 30: 60_400, 40: 93_100, 50: 169_900}    # an hour of hunting, pieces sold (drop-tables.md, section 3)

OPEN = "map_n_threeway metin2_map_a1 metin2_map_a3 metin2_map_b1 metin2_map_b3 metin2_map_c1 metin2_map_c3 metin2_map_n_desert_01".split()
CAVES = {25: "metin2_map_monkey_dungeon_11", 35: "metin2_map_monkey_dungeon2", 50: "metin2_map_monkey_dungeon3"}
MEDAL = (1 / 900, 1 / 700, 1 / 500, 1 / 300)                            # by rank: pawn, strong pawn, knight, strong knight
TESTS = [("war", 11, 35, (2105, 2107), 100), (12, 12, 37, (654,), 10), (13, 13, 38, (655,), 10), (14, 14, 39, (704,), 15), (15, 15, 40, (2104,), 20),
         (16, 16, 41, (656,), 15), (17, 17, 42, (2106,), 20), (18, 18, 43, (2105,), 20), (19, 19, 44, (657,), 20), (20, 20, 45, (706,), 20),
         ("military", 21, 50, (2158,), 100), (22, 22, 50, (2107,), 30), (23, 23, 50, (657,), 30), (24, 24, 51, (706,), 30), (25, 25, 51, (656,), 40),
         (26, 26, 52, (2106,), 50), (27, 27, 52, (2158,), 40), (28, 28, 53, (757,), 20), (29, 29, 53, (707,), 20), (30, 30, 54, (2158,), 60)]

CLASS = {"warrior": 4, "ninja": 8, "sura": 16, "shaman": 32}
# class, weapon kind, its motions on foot and in the saddle, hits a swing, skills, own attack buff (0: none), the main point
BUILD = {"warrior, two-handed": ("warrior", 3, "onehand_sword", "horse_twohand_sword", 1, (1, 2, 5), 4, "st"),
         "warrior, sword": ("warrior", 0, "onehand_sword", "horse_onehand_sword", 1, (1, 2, 5), 4, "st"),
         "ninja, daggers": ("ninja", 1, "dualhand_sword", "horse_dualhand_sword", 2, (31, 32, 33, 35), 0, "dx"),
         "sura, weapon": ("sura", 0, "onehand_sword", "horse_onehand_sword", 1, (61, 62, 66), 63, "st"),
         "sura, magic": ("sura", 0, "onehand_sword", "horse_onehand_sword", 1, (76, 77, 80), 0, "iq"),
         "shaman": ("shaman", 5, "fan", "horse_fan", 1, (91, 92, 93), 0, "iq")}
FOOT_FOLDER = {"warrior, two-handed": "twohand_sword"}
POWER = {25: .20, 35: .30, 50: .50, 75: .82}                            # skills: M1 at 50, G1 at 75
RIDING = {25: 0, 50: .20, 75: .50}                                      # riding skills: about level 10 at 50, M1 at 75


def between(table, level):
    """The value of a table {level: value} at any level, in a straight line between two of its points."""
    points = sorted(table.items())
    for (a, x), (b, y) in zip(points, points[1:]):
        if level <= b:
            return x + (y - x) * max(0, level - a) / (b - a)
    return points[-1][1]


# ---------------------------------------------------------------- the horse: ours

def kind(level):
    return 0 if level < 1 else 1 + (level - 1) // 10


def stats(level):
    """STR, DEX, VIT, INT of the horse: STR 25, 1 a level and 4 at each new kind; the others in thirds of it."""
    st = 25 + level + 4 * (kind(level) - 1)
    return st, st * 4 // 3, st * 2 // 3, st // 3


def ride_minutes(level):
    """Riding with full stamina; rest gives it back at half that pace, also away and logged out."""
    k, n = kind(level), (level - 1) % 10
    return {1: 24 + 4 * n, 2: 180 + 45 * n, 3: 720 + 50 * n}[k]


def food_points(level):
    """Points of health; one is lost for every 6 hours with the horse outside, and one food gives one back."""
    return 3 + level


# ---------------------------------------------------------------- the operator's data

class Realm:
    def __init__(self, data):
        self.path = lambda *n: os.path.join(data, *n)
        self.mobs, rows = {}, server_data.read(self.path("mob_proto"))[1]
        for at in range(0, len(rows), server_data.MONSTER.size):
            r = server_data.MONSTER.unpack_from(rows, at)
            self.mobs[r[0]] = dict(type=r[3], rank=r[4], level=r[6], exp=r[10], hp=r[11], defence=r[14], dx=r[19], ht=r[20])
        self.items, rows = {}, server_data.read(self.path("item_proto"))[1]
        for at in range(0, len(rows), server_data.ITEM.size):
            r = server_data.ITEM.unpack_from(rows, at)
            limits = dict(struct.unpack_from("<BI", r[14], n) for n in (0, 5))
            self.items[r[0]] = dict(id=r[0], type=r[4], sub=r[5], anti=r[8], price=r[12], level=limits.get(1, 0), set=r[19], v=struct.unpack("<6i", r[16]),
                                    speed=sum(v for t, v in (struct.unpack_from("<Bi", r[15], n) for n in (0, 5, 10)) if t == 7))
        self.skill = {int(c[0]): c for c in (x.split("\t") for x in model.lines(self.path("skilltable.txt"))) if c[0].isdigit()}
        self.group, self.sets = (model.World.groups(self.path(f)) for f in ("group.txt", "group_group.txt"))
        self.world = w = model.World.__new__(model.World)
        w.need = [0] + [int(x) for x in model.lines(self.path("exp.csv")) if x.strip()]
        w.mobs = {m: [b[k] for k in ("level", "hp", "exp", "dx", "ht", "defence")] for m, b in self.mobs.items() if b["type"] == 0 and b["rank"] < 4}
        w.weapon = w.best_weapons([(i["level"], (i["v"][3] + i["v"][4]) / 2, i["v"][5], (i["v"][1] + i["v"][2]) / 4) for v, i in self.items.items()
                                   if i["type"] == 1 and i["sub"] in (0, 3) and not i["anti"] & 4 and v % 10 == 5])
        w.maps = {m: w.spawns(self.path("maps", m), self.group, self.sets) for m in OPEN}

    def best(self, type_, sub, job, level, plus=5):
        able = [i for v, i in self.items.items() if i["type"] == type_ and i["sub"] == sub and not i["anti"] & CLASS[job] and v % 10 == 0
                and 0 < i["level"] <= level and v + 9 in self.items and i["set"] and i["price"] < 400_000]
        force = lambda i: i["v"][1] + 2 * i["v"][5] if type_ == 2 else i["v"][3] + i["v"][4]
        return self.items[max(able, key=lambda i: (i["level"], force(i)))["id"] + plus]

    def pace(self, job, folder, combo):
        """Seconds between two hits: the mean time to the next input of the combo's motions."""
        folder, got = self.path("pc", {"ninja": "assassin"}.get(job, job), folder), []
        for n in range(1, combo + 1):
            got += [float(x.split()[1]) for x in model.lines(os.path.join(folder, f"combo_{n:02}.msa")) if x.split()[:1] == ["DirectInputTime"]]
        return sum(got) / len(got)

    def standing(self, maps):
        """({monster: how many stand}, {monster: how many come back in 30 minutes}) on these maps together."""
        stand, back = Counter(), Counter()
        for name in maps:
            for f in ("regen.txt", "stone.txt", "boss.txt"):
                p = self.path("maps", name, f)
                for c in (x.split() for x in (model.lines(p) if os.path.exists(p) else [])):
                    t = re.fullmatch(r"(\d+)([smh])", c[7]) if len(c) > 10 and c[10].isdigit() else None
                    if not t:
                        continue
                    v, times = int(c[10]), 1800 / max(1, int(t[1]) * dict(s=1, m=60, h=3600)[t[2]])
                    total = sum(w for _, w in self.sets.get(v, [])) or 1
                    who = {"m": [(v, 1)], "g": [(m, 1) for m, _ in self.group.get(v, [])],
                           "r": [(m, w / total) for s, w in self.sets.get(v, []) for m, _ in self.group.get(s, [])]}.get(c[0][0].lower(), [])
                    for m, w in who:
                        if m in self.mobs and self.mobs[m]["type"] in (0, 2):
                            stand[m] += w
                            back[m] += w * times
        return stand, back


class Fighter:
    """A character of a level with +5 pieces of it and no bonuses; `horse` 0 is on foot. `divisor`: a horse level adds 1/divisor of the attack."""

    def __init__(self, realm, build, level, horse=0, divisor=30, raise_stats=True):
        job, sub, foot, saddle, swings, self.skills, buff, main = BUILD[build]
        self.realm, self.level, self.horse = realm, level, horse
        own = dict(zip(("st", "ht", "dx", "iq"), dict(warrior=(6, 4, 3, 3), ninja=(4, 3, 6, 3), sura=(5, 3, 3, 5), shaman=(3, 4, 3, 6))[job]))
        points = 3 * (level - 1)
        first = min(points, 90 - own[main])
        own[main] += first
        life = min(90 - own["ht"], int((points - first) * .65))
        own["ht"] += life
        own["st" if main == "dx" else "dx"] += points - first - life
        self.st, self.ht, self.dx, self.iq = own["st"], own["ht"], own["dx"], own["iq"]
        self.hp = {"warrior": 600, "ninja": 650, "sura": 650, "shaman": 700}[job] + 40 * self.ht + 40 * (level - 1)    # the horse's VIT gives no life
        self.k = between(POWER, level)
        flat = int(self.value(realm.skill[buff][7])) if buff else 0     # cast on foot: it lasts in the saddle
        if horse and raise_stats:
            self.st, self.dx, self.ht, self.iq = (max(a, b) for a, b in zip((self.st, self.dx, self.ht, self.iq), stats(horse)))
        stat = (4 * self.st + 2 * dict(warrior=self.st, ninja=self.dx, sura=self.st, shaman=self.iq)[job]) // 3
        self.grade = 2 * level + (max(stat, 2 * self.st) if horse else stat)
        if horse and divisor:
            self.grade += self.grade * horse // (2 * divisor if build == "sura, weapon" else divisor)
        self.grade += flat
        self.weapon = realm.best(1, sub, job, level)
        self.sub = sub
        pace = realm.pace(job, saddle, 3) if horse else realm.pace(job, FOOT_FOLDER.get(build, foot), 4)
        self.hits = swings / pace * (100 + self.weapon["speed"]) / 100
        self.defence = level + int(.8 * self.ht)
        for s in (0, 1, 2, 4):
            if s != 2 or sub != 3:
                piece = realm.best(2, s, job, level)
                self.defence += piece["v"][1] + 2 * piece["v"][5]
        if horse:
            self.skills = tuple(s for s, at in ((137, 50), (138, 52), (139, 55)) if horse > 20 and level >= at)
            self.k = between(RIDING, level)

    def value(self, formula, **more):
        """A formula of the operator's skill table: numbers, the names below and number(a, b), taken at its middle."""
        text = re.sub(r"number\(([^,]+),([^)]+)\)", r"((\1+\2)/2)", formula)
        names = dict(atk=0, ar=0, mwep=0, lv=self.level, k=self.k, str=self.st, dex=self.dx, con=self.ht, iq=self.iq, chain=0) | more
        if not set(re.findall(r"[a-z_]\w*", text)) <= set(names):
            raise SystemExit(f"skilltable.txt: a formula with a name that is not known: {formula}")
        return eval(text, {"__builtins__": {}}, names)

    def damage(self, dx, guard):
        """(one normal hit, damage a second on one, damage a second on a whole pack) against this DEX and defence."""
        v = self.weapon["v"]
        mine, his = (min(90, (d * 4 + self.level * 2) // 6) for d in (self.dx, dx))
        ar = (mine + 210) / 300 - (his * 2 + 5) / (his + 95) * .3
        atk = (self.grade + v[3] + v[4] - 2 * self.level) * ar + 2 * self.level + 2 * v[5]
        hit, total, pack, busy = max(3, atk - guard), 0, 0, 0
        for s in self.skills:
            row = self.realm.skill[s]
            times = {1: 3, 33: 3}.get(s, 1)                             # hits of one cast on one victim; 139 strikes once around the rider, whatever HitsPerTarget says
            often = 1 / (self.value(row[11]) + CAST)
            one = -self.value(row[7], atk=atk, ar=ar, mwep=(v[1] + v[2]) / 2 + v[5])
            one = max(0, one - guard) if row[22] == "MELEE" else one
            total, busy = total + one * times * often, busy + CAST * often
            pack += one * times * often * (1 + (min(PACK, int(row[23])) - 1) * float(row[24]))
        plain = hit * self.hits * (1 - min(busy, .8))
        return hit, total + plain, pack + plain * REACH


# ---------------------------------------------------------------- what the page shows

def around(realm, level):
    """Mean DEX and defence of the ordinary monsters of about this level."""
    rows = [b for b in realm.mobs.values() if b["type"] == 0 and b["rank"] < 4 and abs(b["level"] - level) <= 2 and b["exp"]]
    return sum(b["dx"] for b in rows) / len(rows), sum(b["level"] + b["ht"] + b["defence"] for b in rows) / len(rows)


def attack(realm):
    print("\n## In the saddle against on foot. Each: attack grade, one hit, one monster, a pack, one player (times); seconds to kill a player on foot")
    for text, divisor, raised in (("1/30 a level and the horse's stats (classic)", 30, True), ("1/60 and the stats", 60, True), ("only the stats", 0, True), ("1/30, no stats", 30, False)):
        print("#", text)
        for lv, horse in ((35, 11), (50, 20), (50, 21), (50, 30), (60, 20), (65, 30), (75, 30)):
            mob, foes, rows = around(realm, lv), [Fighter(realm, b, lv) for b in BUILD], []
            life = sum(e.hp for e in foes) / len(foes)
            for build in BUILD:
                foot, up = Fighter(realm, build, lv), Fighter(realm, build, lv, horse, divisor, raised)
                (h0, one0, pack0), (h1, one1, pack1) = foot.damage(*mob), up.damage(*mob)
                pvp0, pvp1 = (sum(f.damage(e.dx, e.defence)[1] for e in foes) / len(foes) for f in (foot, up))
                rows.append((up.grade / foot.grade, h1 / h0, one1 / one0, pack1 / pack0, pvp1 / pvp0, life / pvp0, life / pvp1))
                if divisor == 30 and raised:
                    print(f"   {lv}/{horse} {build}:", " ".join(f"{x:.2f}" for x in rows[-1][:5]), f"{rows[-1][5]:.1f} -> {rows[-1][6]:.1f} s")
            print(f"{lv}, horse {horse}, mean:", " ".join(f"{sum(x) / len(x):.2f}" for x in list(zip(*rows))[:5]), " %.1f -> %.1f s" % tuple(sum(x) / len(x) for x in list(zip(*rows))[5:]))


def caves(realm):
    print("\n## Caves: kills an hour of the hunting model, medals an hour")
    for lv, name in CAVES.items():
        stand, back = realm.standing([name])
        small = {m: n for m, n in stand.items() if realm.mobs[m]["rank"] < 4}
        total, w = sum(small.values()), realm.world
        ttk = sum(n * realm.mobs[m]["hp"] / (w.hit(lv, *(realm.mobs[m][k] for k in ("dx", "ht", "defence", "level"))) * 2.25) for m, n in small.items()) / total
        fast, slow = 3600 / (ttk / PACK + 3), min(600, 3600 / (ttk / 2 + 3))
        part = lambda at: sum(n * MEDAL[realm.mobs[m]["rank"]] * model.percent(model.STUDY, at, realm.mobs[m]["level"]) / 100 for m, n in small.items()) / total
        boss = sum(back[m] for m in stand if realm.mobs[m]["rank"] >= 4) * 48
        print(f"{lv} {name}: {total:.0f} standing of level {min(realm.mobs[m]['level'] for m in small)}-{max(realm.mobs[m]['level'] for m in small)}, {sum(back[m] for m in small) * 2:,.0f} come back an hour; "
              f"dedicated {fast:.0f} kills, casual {slow:.0f}; one medal in {1 / min(1, part(lv)):,.0f} kills = {fast * part(lv):.2f} / {slow * part(lv):.2f} an hour;"
              f" at +10 levels {fast * part(lv + 10):.2f}, at +15 {fast * part(lv + 15):.2f}; bosses a day {boss:.0f}")


def tests(realm):
    print("\n## Tests on open maps: supply and minutes alone from the saddle (mean of the six builds)")
    stand, back = realm.standing(OPEN)
    for name, horse, lv, who, count in TESTS:
        mount = min(horse - 1, 30) if name not in ("war", "military") else 0
        sec = 0
        for b in BUILD:
            f = Fighter(realm, b, lv, mount)
            mob = realm.mobs[who[0]]
            sec += mob["hp"] / f.damage(mob["dx"], mob["level"] + mob["ht"] + mob["defence"])[1] / len(BUILD)
        near = (sum(stand[m] for m in who), sum(back[m] for m in who))
        print(f"{name}: {count} of {who}, level {realm.mobs[who[0]]['level']}, life {realm.mobs[who[0]]['hp']:,}; stand {near[0]:.0f}, come back in 30 min {near[1]:.0f};"
              f" {sec:.0f} s each, alone {count * (sec + 8) / 60:.0f} min with 8 s to find each")
    for v in (1002, 503):
        print(v, "stand on open maps:", round(stand[v], 1), "come back in 30 minutes", round(back[v], 1))


def experience(realm):
    """A test of a day gives the horse its level: the horse here is the one of who began at 25 and plays 3 hours a day."""
    w = realm.world
    print("\n## Experience an hour, best open map: on foot; riding between packs and fighting on foot; all from the saddle at 1/30, 1/60 (mean of the six)")
    for lv, horse in ((25, 1), (35, 11), (45, 11), (50, 20), (55, 21), (60, 21), (60, 30)):
        mob = around(realm, lv)
        gain = [sum(Fighter(realm, b, lv, horse, d).damage(*mob)[2] / Fighter(realm, b, lv).damage(*mob)[2] for b in BUILD) / len(BUILD) for d in (30, 60)]
        best = [0.0] * 4
        for spawn in w.maps.values():
            if not spawn or sum(x[0] * x[1] for x in spawn) > lv + 8:
                continue
            exp = sum(x[0] * min(x[3] * model.percent(model.STUDY, lv, x[1]) / 100 * model.rate(lv), w.need[lv] / 10) for x in spawn)
            ttk = sum(x[0] * x[2] / (w.hit(lv, x[4], x[5], x[6], x[1]) * 2.25) for x in spawn) / PACK
            ways = (ttk + WALK + PICK, ttk + WALK / SPEED + PICK + SWITCH / PACK, *(ttk / g + WALK / SPEED + PICK for g in gain))
            best = [max(b, exp * 3600 / max(2, x)) for b, x in zip(best, ways)]
        print(f"{lv} horse {horse}: {best[0] / 1e6:.2f} M, {best[1] / best[0] - 1:+.0%}, " + (f"{best[2] / best[0] - 1:+.0%}, {best[3] / best[0] - 1:+.0%}" if horse > 10 else "cannot hit"))
    hours, level = 0.0, 25
    for day in range(1, 32):
        while level < 98 and hours + w.need[level] / w.per_hour(level, model.STUDY) <= day * 3:
            hours += w.need[level] / w.per_hour(level, model.STUDY)
            level += 1
        if day in (11, 22, 31):
            print(f"day {day} after the first horse, 3 hours a day on open maps: character {level}")


def prices(realm):
    print("\n## Prices in hours of hunting (yang and pieces sold)")
    for what, yang, lv in (("beginner", 100_000, 25), ("war", 500_000, 35), ("war", 500_000, 40), ("military", 1_000_000, 50)):
        lo, hi = lv // 10 * 10, min(50, lv // 10 * 10 + 10)
        hour = YANG[lo] + (YANG[hi] - YANG[lo]) * ((lv - lo) / 10)
        print(f"{what} at {lv}: {yang / hour:.1f} h of {hour:,.0f}")
    for v, lv in ((50054, 30), (50055, 40), (50056, 50)):
        print(f"food {v}: {realm.items[v]['price']:,}, for each hour with the horse outside {realm.items[v]['price'] / 6:,.0f} = {realm.items[v]['price'] / 6 / YANG[lv]:.1%} of the hour's yang at {lv}")


def selfcheck():
    assert [kind(x) for x in (0, 1, 10, 11, 20, 21, 30)] == [0, 1, 1, 2, 2, 3, 3]
    assert between({1: 0, 3: 1}, 2) == .5 and between({1: 0, 3: 1}, 9) == 1
    assert stats(1) == (26, 34, 17, 8) and stats(30)[0] == 63
    assert all(ride_minutes(a) < ride_minutes(a + 1) for a in range(1, 30)) and ride_minutes(30) == 1170


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--data")
    a = ap.parse_args()
    selfcheck()
    print("## The horse: level, STR DEX VIT INT, minutes of riding, points of health (hours outside)")
    for lv in (1, 5, 10, 11, 15, 20, 21, 25, 30):
        print(lv, stats(lv), ride_minutes(lv), f"{food_points(lv)} ({6 * food_points(lv)} h)")
    if not a.data:
        return
    realm = Realm(a.data)
    attack(realm)
    caves(realm)
    tests(realm)
    experience(realm)
    prices(realm)


if __name__ == "__main__":
    main()
