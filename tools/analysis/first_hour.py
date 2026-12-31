#!/usr/bin/env python3
"""The numbers of first-hour.md: the first fights of each class, the ten wild dogs of the first quest, and the way to level 5.

Reads a server's data folder and prints aggregates; nothing of that data is written to this repository (CLAUDE.md, rule 9).
The formulas are the server's (Entity.MeleeAttackValue, Potions, the refill at each quarter of a level). Standard library only.

    python -I tools/analysis/first_hour.py --data <server>/data [--runs 2000]
"""
import argparse
import math
import os
import random
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
import experience_model as model  # noqa: E402
import server_data  # noqa: E402

# ---- guesses
REACH = 1            # dogs that one swing touches: one is the worst case, who stands with his back to nobody touches two
DRINK = .5           # a player drinks when his life falls under this part (never while a potion still works)
NEXT = 8             # seconds from one pack to the next
TALK = 20            # seconds for each talk with an NPC
LOST = 1.5           # the way of a newcomer against the straight line
SPEED = 4.5          # metres a second on foot
TICK = .1

RATE, POTION, HELMET = 2.5, 300, 5
FIRST, SECOND = 1_000, 1_800                                            # experience of the first two quests
DOG, HUNGRY, WOLF, HUNGRY_WOLF = 101, 171, 102, 172                     # 171 is the same dog to the eye and hits harder; both count for the quest
# start life, STR, VIT, DEX, INT; weapon; folder of its motions; hits a swing
CLASSES = {"warrior": (600, 6, 4, 3, 3, 10, "warrior/onehand_sword", 1), "ninja": (650, 4, 3, 6, 3, 1000, "assassin/dualhand_sword", 2),
           "sura": (650, 5, 3, 3, 5, 10, "sura/onehand_sword", 1), "shaman, bell": (700, 3, 4, 3, 6, 5000, "shaman/bell", 1),
           "shaman, fan": (700, 3, 4, 3, 6, 7000, "shaman/fan", 1)}
ARMOUR = {"warrior": 11200, "ninja": 11400, "sura": 11600, "shaman, bell": 11800, "shaman, fan": 11800}


def classic_pace(motion, speed):
    """Seconds between two blows: 2 s at attack speed 100, and at least the attack motion, which the speed does not shorten."""
    speed = max(0, min(250, speed))
    return max(2 * (2 - speed / 100 if speed < 100 else 100 / speed), motion)


class Realm:
    def __init__(self, data):
        self.path = lambda *n: os.path.join(data, *n)
        self.mobs, self.items = {}, {}
        rows = server_data.read(self.path("mob_proto"))[1]
        for at in range(0, len(rows), server_data.MONSTER.size):
            r = server_data.MONSTER.unpack_from(rows, at)
            if r[0] in (DOG, HUNGRY, WOLF, HUNGRY_WOLF):
                self.mobs[r[0]] = dict(id=r[0], level=r[6], exp=r[10], hp=r[11], guard=r[6] + r[20] + r[14], st=r[18], dx=r[19], low=r[22], high=r[23], mult=r[37],
                                       pace=classic_pace(self.mean(("monster", server_data.text(r[36])), "20", "MotionDuration"), r[24]))
        rows = server_data.read(self.path("item_proto"))[1]
        for at in range(0, len(rows), server_data.ITEM.size):
            r = server_data.ITEM.unpack_from(rows, at)
            limits = [struct.unpack_from("<BI", r[14], n) for n in (0, 5)]
            self.items[r[0]] = dict(v=struct.unpack("<6i", r[16]), level=max(v if t == 1 else 0 for t, v in limits),
                                    speed=sum(v for t, v in (struct.unpack_from("<Bi", r[15], n) for n in (0, 5, 10)) if t == 7))
        self.need = [0] + [int(x) for x in model.lines(self.path("exp.csv")) if x.strip()]

    def mean(self, folder, start, field):
        folder, got = self.path(*folder), []
        for name in sorted(os.listdir(folder)):
            if name.startswith(start) and name.endswith(".msa"):
                got += [float(c[1]) for c in (x.split() for x in model.lines(os.path.join(folder, name))) if c[:1] == [field]]
        return sum(x for x in got if x) / len([x for x in got if x])


class Player:
    def __init__(self, realm, name, level, helmet=False, naked=False):
        life, self.st, self.ht, self.dx, self.iq, weapon, folder, swings = CLASSES[name]
        self.name, self.level, self.realm = name, level, realm
        self.max = life + 40 * self.ht + 40 * (level - 1)               # no point spent: what a newcomer does
        w = realm.items[weapon]
        self.low, self.high, self.plus = (0, 0, 0) if naked else (w["v"][3], w["v"][4], w["v"][5])
        combo = realm.mean(("pc", *folder.split("/")), "combo_0", "DirectInputTime") if not naked else 1.0
        self.pace = combo * 100 / (100 + (0 if naked else w["speed"])) / (1 if naked else swings)
        armour = realm.items[ARMOUR[name]]["v"]
        self.guard = level + int(.8 * self.ht) + (0 if naked else armour[1] + 2 * armour[5]) + (HELMET if helmet else 0)
        stat = dict(w=self.st, n=self.dx, s=self.iq if name.startswith("shaman") else self.st)[name[0]]
        self.grade = 2 * level + (4 * self.st + 2 * stat) // 3

    def hit(self, mob, dice):
        ar = rating(self.dx, mob["dx"], self.level)
        atk = int((self.grade + 2 * dice.randint(self.low, self.high) - 2 * self.level) * ar) + 2 * self.level + 2 * self.plus
        return atk - mob["guard"] if atk - mob["guard"] >= 3 else dice.randint(1, 5)

    def bite(self, mob, dice):
        ar = rating(mob["dx"], self.dx, mob["level"])
        atk = int((2 * mob["st"] + 2 * dice.randint(mob["low"], mob["high"])) * ar) + 2 * mob["level"]
        got = int(atk * mob["mult"]) - self.guard
        return got if got >= 3 else dice.randint(1, 5)


def rating(mine, his, level):
    a, b = (min(90, (d * 4 + level * 2) // 6) for d in (mine, his))
    return (a + 210) / 300 - (b * 2 + 5) / (b + 95) * .3


def reward(realm, level, mob):
    return min(int(mob["exp"] * model.percent(model.STUDY, level, mob["level"]) / 100 * RATE), realm.need[level] // 10)


def fight(player, mobs, dice, life=None, reach=REACH, potions=0, grow=None):
    """One pack, second by second: (seconds, life lost, life left, potions drunk, dogs dead). Death: life left is 0. `grow` gives experience to
    the player after each kill and answers whether it filled his life."""
    life, alive, pool = player.max if life is None else life, [[m, m["hp"], dice.uniform(.3, 1) * m["pace"]] for m in mobs], 0.0
    t, lost, drunk, swing, dead = 0.0, 0.0, 0, 0.0, 0
    while alive and life > 0:
        t += TICK
        swing -= TICK
        while swing <= 0 and alive:
            swing += player.pace
            for m in alive[:reach]:
                m[1] -= player.hit(m[0], dice)
            for m in [m for m in alive if m[1] <= 0]:
                dead += m[0]["id"] in (DOG, HUNGRY)
                if grow and grow(player, m[0]):
                    life, pool = player.max, 0
            alive = [m for m in alive if m[1] > 0]
        for m in alive:
            m[2] -= TICK
            if m[2] <= 0:
                m[2] += m[0]["pace"]
                bite = player.bite(m[0], dice)
                life, lost = life - bite, lost + bite
        if pool > 0:
            step = min(pool, player.max * .07 * TICK)
            pool, life = pool - step, min(player.max, life + step) if life > 0 else life
        elif life < player.max * DRINK and drunk < potions:
            pool, drunk = POTION, drunk + 1
    return t, lost, max(0, life), drunk, dead


def table(realm, runs):
    print("## One fight from full life, no potion: seconds, life lost in percent, deaths in percent; (dogs touched by a swing: 1 / 2)")
    for name in CLASSES:
        for level in range(1, 6):
            p, out = Player(realm, name, level), []
            for dogs in (1, 2, 3):
                for reach in (1, 2)[:1 if dogs == 1 else 2]:
                    dice = random.Random(1)
                    got = [fight(p, [realm.mobs[DOG]] * dogs, dice, reach=reach) for _ in range(runs)]
                    out.append(f"{dogs}/{reach}: {sum(g[0] for g in got) / runs:.0f} s {sum(g[1] for g in got) / runs / p.max:.0%} dead {sum(g[2] == 0 for g in got) / runs:.0%} {sum(g[1] for g in got) / runs / POTION:.1f}p")
            print(f"{name} {level}: life {p.max}, defence {p.guard}, a hit every {p.pace:.2f} s;", "; ".join(out))
    print("three of another kind, a swing touches one: deaths, potions of life lost")
    for name in CLASSES:
        for level in (1, 2, 3):
            out = []
            for v in (HUNGRY, WOLF, HUNGRY_WOLF):
                p, dice = Player(realm, name, level), random.Random(1)
                got = [fight(p, [realm.mobs[v]] * 3, dice) for _ in range(runs)]
                out.append(f"{v} dead {sum(g[2] == 0 for g in got) / runs:.0%} {sum(g[1] for g in got) / runs / p.max:.0%}")
            print(f"   {name} {level}:", "; ".join(out))
    for name in ("warrior", "shaman, fan"):
        p, dice = Player(realm, name, 1, naked=True), random.Random(1)
        got = [fight(p, [realm.mobs[DOG]] * 3, dice) for _ in range(runs)]
        print(f"naked and with bare hands, {name}, three dogs: dead {sum(g[2] == 0 for g in got) / runs:.0%} in {sum(g[0] for g in got) / runs:.1f} s")


class Growth:
    """The experience of the kills: levels, and the life that fills at each quarter of a level."""

    def __init__(self, realm, name, level=1, exp=0, helmet=False):
        self.realm, self.name, self.exp, self.helmet = realm, name, exp, helmet
        self.player = Player(realm, name, level, helmet)

    def gain(self, amount):
        level, need = self.player.level, self.realm.need
        before = int(self.exp / (need[level] / 4))
        self.exp += amount
        filled = self.exp < need[level] and int(self.exp / (need[level] / 4)) > before
        while self.exp >= need[self.player.level]:
            self.exp -= need[self.player.level]
            self.player.__init__(self.realm, self.name, self.player.level + 1, self.helmet)
            filled = True
        return filled

    def __call__(self, player, mob):
        return self.gain(reward(self.realm, player.level, mob))


def ten_dogs(realm, name, dice, potions, reach, wait, mixed=False):
    """The ten dogs in packs of three; `mixed`: each pack is of 101 or of 171, as the maps draw them. `wait`: stands still between two packs until his life is over 80 %."""
    grow, left, seconds, drunk, dogs = Growth(realm, name), None, 0.0, 0, 0
    while dogs < 10:
        p = grow.player
        t, _, left, used, dead = fight(p, [realm.mobs[HUNGRY if mixed and dice.random() < .5 else DOG]] * 3, dice, left, reach, potions - drunk, grow)
        seconds, drunk, dogs = seconds + t, drunk + used, dogs + dead
        if left <= 0:
            return False, seconds, drunk, dogs, grow
        if dogs >= 10:
            break
        seconds += NEXT
        if wait and left < .8 * p.max:                                  # 10 s without a hit, then 15 and 5 % every 3 s
            ticks = math.ceil((.8 * p.max - left) / (15 + .05 * p.max))
            seconds, left = seconds + max(0, 10 - NEXT) + 3 * ticks, min(p.max, left + ticks * (15 + .05 * p.max))
    return True, seconds, drunk, dogs, grow


def quest(realm, runs):
    print("\n## Ten dogs in packs of three, from level 1: deaths before the tenth, seconds, potions, level at the end")
    for name in CLASSES:
        for potions, reach, wait, mixed in ((5, 1, False, False), (5, 2, False, False), (0, 1, False, False), (5, 1, False, True), (5, 2, False, True), (5, 1, True, True), (0, 1, True, True)):
            dice = random.Random(2)
            got = [ten_dogs(realm, name, dice, potions, reach, wait, mixed) for _ in range(runs)]
            ok = [g for g in got if g[0]] or got
            print(f"{name}: potions {potions}, touches {reach}{', rests' if wait else ''}{', packs as drawn' if mixed else ''}: dead {1 - sum(g[0] for g in got) / runs:.0%}, "
                  f"{sum(g[1] for g in ok) / len(ok):.0f} s, {sum(g[2] for g in ok) / len(ok):.1f} drunk, level {sum(g[4].player.level + g[4].exp / realm.need[g[4].player.level] for g in ok) / len(ok):.2f}")


def way(realm):
    """Metres of the way of the first two quests in each village: start, Captain, Guard, the nearest place of dogs and back, shop, armour."""
    group, sets, out = (*(model.World.groups(realm.path(f)) for f in ("group.txt", "group_group.txt")), {})
    for name in ("metin2_map_a1", "metin2_map_b1", "metin2_map_c1"):
        spots, dogs = {}, []
        for f in ("npc.txt", "regen.txt"):
            for c in (x.split() for x in model.lines(realm.path("maps", name, f))):
                if len(c) > 10 and c[10].isdigit() and c[1].isdigit():
                    v, at = int(c[10]), (int(c[1]), int(c[2]))
                    if f == "npc.txt":
                        spots.setdefault(v, at)
                    elif c[0][0] == "r":
                        packs = [[m for m, _ in group.get(g, [])] for g, _ in sets.get(v, [])]
                        dogs.append((sum(all(m == DOG for m in p) for p in packs) / len(packs), at))
        start = tuple(int(x) for x in model.lines(realm.path("maps", name, "Town.txt"))[0].split()[:2])
        guard = spots[20354]
        good = [at for part, at in dogs if part >= .5]
        near = min(good, key=lambda d: math.dist(d, guard))
        first = min((x for x in dogs if x[0] > 0), key=lambda d: math.dist(d[1], guard))
        stops = [start, spots[20355], guard, near, guard, spots[9003], spots[9002]]
        out[name] = sum(math.dist(a, b) for a, b in zip(stops, stops[1:]))
        print(f"{name}: {len(good)} places where every second pack is of 101, the nearest at {math.dist(near, guard):.0f} m of the Guard; the first dogs one meets are at "
              f"{math.dist(first[1], guard):.0f} m, one pack in {1 / first[0]:.0f}; the whole way {out[name]:.0f} m = {out[name] * LOST / SPEED / 60:.1f} min")
    return sum(out.values()) / len(out)


def to_five(realm, runs):
    print("\n## Minutes to level 5: the way and the talks, the ten dogs, what is left after the two rewards")
    metres = way(realm)
    walk, talk = metres * LOST / SPEED / 60, 7 * TALK / 60              # Captain, Guard twice, shop, buying, armour twice
    for name in CLASSES:
        dice, dogs, rest, kills, dead, after = random.Random(3), 0, 0, 0, 0, 0
        for _ in range(runs):
            ok, seconds, _, _, grow = ten_dogs(realm, name, dice, 5, 1, True, True)
            dead, dogs = dead + (not ok), dogs + seconds
            grow.helmet = True
            grow.gain(FIRST)
            grow.gain(SECOND)
            after += grow.player.level + grow.exp / realm.need[grow.player.level]
            left = None
            while grow.player.level < 5:                                # more dogs in packs of three, resting between them
                t, _, left, _, got = fight(grow.player, [realm.mobs[DOG]] * 3, dice, None, 1, 0, grow)
                rest, kills = rest + t + 25, kills + got
        print(f"{name}: walking {walk:.1f}, talking {talk:.1f}, ten dogs {dogs / runs / 60:.1f} (dead once {dead / runs:.0%}), after the rewards level {after / runs:.2f}, "
              f"{kills / runs:.0f} more dogs in {rest / runs / 60:.1f} min; in all {walk + talk + (dogs + rest) / runs / 60:.0f} min")
    print("experience from 1 to 5:", sum(realm.need[1:5]), "; the third quest begins at 5 and gives", f"{3000 / realm.need[5]:.0%} of level 5")


def selfcheck():
    assert (classic_pace(1.5, 100), classic_pace(2.5, 60), classic_pace(1.5, 250), classic_pace(3, 100)) == (2, 2.8, 1.5, 3)
    assert abs(rating(90, 0, 1) - (60 + 210) / 300 + 5 / 95 * .3) < 1e-9
    toy = type("R", (), dict(need=[0, 100, 100, 100]))
    g = Growth.__new__(Growth)
    g.realm, g.name, g.exp, g.helmet = toy, "", 0, False
    g.player = type("P", (), dict(level=1, __init__=lambda self, r=None, n=None, level=1, h=False: setattr(self, "level", level)))()
    assert not g.gain(20) and g.gain(10) and g.gain(80) and (g.player.level, g.exp) == (2, 10)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--data")
    ap.add_argument("--runs", type=int, default=2000)
    a = ap.parse_args()
    selfcheck()
    if not a.data:
        return
    realm = Realm(a.data)
    print("levels asked by the first weapons:", {n: realm.items[c[5]]["level"] for n, c in CLASSES.items()}, "armours:", {v: realm.items[v]["level"] for v in ARMOUR.values()})
    table(realm, max(1, a.runs // 5))
    quest(realm, a.runs)
    to_five(realm, a.runs)


if __name__ == "__main__":
    main()
