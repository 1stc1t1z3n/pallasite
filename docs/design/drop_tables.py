#!/usr/bin/env python3
"""Turns the tables of docs/design/drop-tables.md into the server's drop files, and checks them with the hunting model (BAL-09).

The rules and every number of ours are in the document, in tables marked with `<!-- table: name -->`. The items and the
monsters are looked up in the operator's own data by what they are (kind, level, class, creature), never by a list
in this repository: nothing of that data is written here (CLAUDE.md, rule 9). The files come out of this script only;
a change is made in the document and the script is run again. Standard library only, a few seconds.

    python -I docs/design/drop_tables.py                                            # self-check of the document's tables
    python -I docs/design/drop_tables.py --share <server>/share --refine <data>/refine_proto.txt [--out <data folder>]

<server>/share is the folder with conf/mob_proto.txt, conf/item_proto.txt and locale/, as experience_model.py takes it.
"""
import argparse
import csv
import math
import os
import shutil
import sys
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
import experience_model as model  # noqa: E402

HEADER = "# Written by docs/design/drop_tables.py from docs/design/drop-tables.md. Do not edit: change the document and run it."
DOC = os.path.join(HERE, "drop-tables.md")
EXP = os.path.join(HERE, "..", "..", "src", "Libraries", "Game.Server", "Data", "exp.csv")
SOURCES = {"PAWN": "Pawn", "S_PAWN": "Strong pawn", "KNIGHT": "Knight", "S_KNIGHT": "Strong knight", "BOSS": "Boss", "KING": "Boss"}
ONE_IN = 4_000_000                                                     # the sides of the server's dice
FILE, MARK = "mob_drop_item.txt", "drop_tables_"                      # the names of our groups begin with the mark
CLASSES = {"warrior": "ANTI_MUSA", "ninja": "ANTI_ASSASSIN", "sura": "ANTI_SURA", "shaman": "ANTI_MUDANG"}
PLAYERS = {"warrior": ("warrior", ["SWORD", "TWO_HANDED"]), "dagger ninja": ("ninja", ["DAGGER"]), "archer": ("ninja", ["BOW"]),
           "sura": ("sura", ["SWORD"]), "shaman": ("shaman", ["FAN", "BELL"])}
COMMON = ["SHIELD", "WRIST", "FOOTS", "NECK", "EAR"]
BRANCHES = [range(1, 6), range(16, 21), range(31, 36), range(46, 51), range(61, 67), range(76, 82), range(91, 97), range(106, 112)]


# ---------------------------------------------------------------- the document

def tables(path=DOC):
    """{name: [row as {column: cell}, and the line of the document in "line"]} of the marked tables."""
    out, name, head = {}, None, None
    for at, line in enumerate(open(path, encoding="utf-8").read().splitlines(), 1):
        if line.startswith("<!-- table:"):
            name, head = line[11:].split("--")[0].strip(), None
            out[name] = []
        elif name and line.startswith("|"):
            cells = [c.strip() for c in line.strip("|").split("|")]
            if head is None:
                head = cells
            elif set(line) - set("|-: "):
                out[name].append(dict(zip(head, cells), line=at))
        elif name and out[name]:
            name = None
    return out


def number(cell):
    """'1/120', '1.5' or '15 %' as pieces per kill; a dash is none."""
    cell = cell.replace(",", "")
    if cell in ("", "-", "—"):
        return 0.0
    if cell.endswith("%"):
        return float(cell[:-1]) / 100
    a, _, b = cell.partition("/")
    return float(a) / float(b or 1)


def span(cell):
    a, _, b = cell.replace("–", "-").partition("-")
    return range(int(a), int(b or a) + 1)


# ---------------------------------------------------------------- the operator's data

class Data:
    def __init__(self, share, refine):
        self.sets = {int(c[0]): c for c in (x.split("#")[0].split() for x in model.lines(refine)) if c}
        self.world = model.World(share, EXP)
        conf, loc = os.path.join(share, "conf"), os.path.join(share, "locale", "english")
        self.mobs = {}
        for r in csv.DictReader(model.lines(os.path.join(conf, "mob_proto.txt")), delimiter="\t", quoting=csv.QUOTE_NONE):
            if r["VNUM"].strip().isdigit() and r["TYPE"] in ("MONSTER", "STONE"):
                self.mobs[int(r["VNUM"])] = dict(
                    level=int(r["LEVEL"] or 0), rank=r["RANK"], stone=r["TYPE"] == "STONE", creature=r["FOLDER"],
                    own=int(r["DROP_ITEM"] or 0), hp=int(r["MAX_HP"] or 0), gold=(int(r["GOLD_MIN"] or 0) + int(r["GOLD_MAX"] or 0)) / 2)
        group, sets = (model.World.groups(os.path.join(loc, f)) for f in ("group.txt", "group_group.txt"))
        self.standing = {m: model.World.counts(os.path.join(loc, "map", m), group, sets, self.mobs) for m in model.MAPS}
        self.items = {}
        for line in model.lines(os.path.join(conf, "item_proto.txt"))[1:]:
            c = line.split("\t")
            if len(c) > 29 and c[0].isdigit():
                self.items[int(c[0])] = dict(type=c[2][5:], sub=c[3], anti=c[5], price=int(c[10] or 0), next=int(c[11] or 0),
                                             set=int(c[12] or 0), level=int(c[15] or 0) if c[14] == "LEVEL" else 0,
                                             values=[int(x or 0) for x in c[24:30]])
        self.families()

    def families(self):
        """The ordinary equipment, by kind: [(level, vnum of +0)], and the special weapons. A family is special when it costs
        more than twice another of up to ten levels above: the kind of piece that must not fall from an ordinary monster."""
        kinds = defaultdict(list)
        for v, i in self.items.items():
            if v % 10 or i["type"] not in ("WEAPON", "ARMOR") or not i["set"] or any(v + n not in self.items for n in range(10)):
                continue
            slot = i["sub"].split("_", 1)[1]
            if i["type"] == "WEAPON":
                if slot in ("SWORD", "TWO_HANDED", "DAGGER", "BOW", "FAN", "BELL"):
                    kinds[slot].append((i["level"], v))
            elif slot in ("BODY", "HEAD"):
                able = [c for c, flag in CLASSES.items() if flag not in i["anti"]]
                if len(able) == 1:
                    kinds[f"{slot} {able[0]}"].append((i["level"], v))
            elif slot in COMMON:
                kinds[slot].append((i["level"], v))
        self.kinds, self.special = {}, defaultdict(list)
        for kind, rows in sorted(kinds.items()):
            rows.sort()
            keep = {}
            for level, v in rows:
                if any(level < l <= level + 10 and self.items[u]["price"] * 2 < self.items[v]["price"] for l, u in rows):
                    self.special[level].append(v)
                else:
                    keep.setdefault(level, v)
            self.kinds[kind] = sorted(keep.items())

    def best(self, kind, level, back=0):
        """The best ordinary family of the kind at this level (or the one `back` places before it), or None."""
        able = [f for f in self.kinds[kind] if f[0] <= level]
        return able[-1 - back] if len(able) > back else None

    def materials(self, upto):
        """{material: first upgrade level that asks for it}, of the ordinary equipment up to this level."""
        out = {}
        for rows in self.kinds.values():
            for v in (v for level, v in rows if level <= upto):
                for n in range(9):
                    for item in map(int, self.sets.get(self.items[v + n]["set"], [0] * 3)[3::2]):
                        out[item] = min(n + 1, out.get(item, 9))
        return out

    def of(self, type_, sub="0", test=lambda i: True):
        return sorted(v for v, i in self.items.items() if (i["type"], i["sub"]) == (type_, sub) and test(i))


# ---------------------------------------------------------------- the tables of the server

class Drops:
    def __init__(self, data, doc):
        self.data, self.doc = data, doc
        self.never = {}                                      # what the server would refuse or never drop, with its line
        self.pieces = defaultdict(list)                      # monster: [(item, how many each time, pieces per kill)]
        self.lists = {}                                      # monster: (one in how many kills, [(item, weight)]): one of the list
        self.plus = {r["Source"]: [(int(k[1:]), number(v) * 100) for k, v in r.items() if k.startswith("+") and number(v)]
                     for r in doc["upgrade level"]}
        self.potions = {}
        for r in doc["potions"]:
            for level in span(r["Monsters of level"]):
                self.potions[level] = int(r["Step"])
        placed = sorted({m for c in data.standing.values() for m in c}, key=lambda m: (data.mobs[m]["level"], m))
        top = max(span(r["Monsters of level"])[-1] for r in doc["chances"])
        self.monsters = [m for m in placed if data.mobs[m]["level"] <= top]
        own = {r["What"]: float(r["Value"]) for r in doc["dealing"]}
        self.favour, self.older = own["times a favourite kind is likelier"], own["older family, share of a favourite kind"]
        self.top = top
        owned = {data.mobs[m]["own"] for m in placed}
        self.orphans = sorted(i for i in data.materials(top) if i in data.items and i not in owned)
        self.kinds = self.deal(sorted(data.kinds), int(own["creatures that favour each kind of equipment"]))
        self.books = self.deal(list(range(len(BRANCHES))), int(own["creatures that give the books of each branch"]))
        for m in self.monsters:
            self.fill(m)

    def band(self, m):
        return self.data.mobs[m]["level"] // 10

    def deal(self, what, copies):
        """Deals the kinds of piece to the common creatures of each ten levels, so that each has `copies` of them."""
        creatures = defaultdict(list)
        for m in self.monsters:
            c = self.data.mobs[m]["creature"]
            if not self.data.mobs[m]["stone"] and self.data.mobs[m]["rank"] in ("PAWN", "S_PAWN", "KNIGHT") and c not in creatures[self.band(m)]:
                creatures[self.band(m)].append(c)
        out = {}
        for band, names in creatures.items():
            hands = defaultdict(list)
            for n in range(len(what) * min(copies, len(names))):
                turn, k = divmod(n, len(what))
                hands[names[(k + turn * (1 + len(names) // 3)) % len(names)]].append(what[k])
            for name in names:
                out[band, name] = sorted(set(hands[name]), key=what.index)
        return out

    def fill(self, m):
        mob = self.data.mobs[m]
        source = "Metin" if mob["stone"] else SOURCES[mob["rank"]]
        for row in self.doc["chances"]:
            chance = number(row[source])
            if not chance or mob["level"] not in span(row["Monsters of level"]):
                continue
            count, before = int(row["Count"]), len(self.pieces[m])
            if row["Item"] == "equipment":
                self.equip(m, mob, chance, source)
                self.small(m, before, row, source)
                continue
            found = self.look(row["Item"], m, mob)
            times = math.ceil(chance / len(found)) if found else 0
            for item in found * times:
                self.pieces[m].append((item, count, chance / len(found) / times))
            self.small(m, before, row, source)

    def small(self, m, before, row, source):
        """The dice of the server has 4,000,000 sides: a chance under one never falls, and one written as 0 stops its load."""
        low = [p for p in (number(row[source]), *(p for _, _, p in self.pieces[m][before:])) if p * ONE_IN < 1]
        if low:
            self.never.setdefault(f"line {row['line']}, {row['Item']}, column {source}", f"{min(low):.2g} per kill for one item of monster {m}")

    def look(self, item, m, mob):
        d = self.data
        if item == "own material":
            return [mob["own"]] if mob["own"] in d.items else []
        if item == "skill book":
            mine = self.books.get((self.band(m), mob["creature"]), range(len(BRANCHES)))      # a rare one gives any
            skills = {s for b in mine for s in BRANCHES[b]}
            return d.of("SKILLBOOK", test=lambda i: i["values"][0] in skills)
        if item == "blessing scroll":
            return d.of("USE", "USE_TUNING", lambda i: not i["values"][0] and i["price"])[:1]
        if item in ("red potion", "blue potion"):
            at = item == "blue potion"
            steps = d.of("USE", "USE_POTION", lambda i: i["values"][at] and not i["values"][not at] and i["price"])
            return [steps[self.potions[mob["level"]] - 1]]
        if item in ("green change", "green add"):            # the two of the server for items up to level 40
            return [{"green change": 71151, "green add": 71152}[item]]
        if item == "material without a monster":
            return self.orphans
        if item.startswith("special weapon of level "):      # those of level 0 are for events and fall from nothing
            return sorted(v for v in d.special[int(item.split()[-1])] if d.items[v]["type"] == "WEAPON")
        raise SystemExit(f"{DOC}: unknown item {item!r}")

    def equip(self, m, mob, chance, source):
        liked, families = self.kinds.get((self.band(m), mob["creature"]), []), []
        for kind in sorted(self.data.kinds):
            new, old = (self.data.best(kind, mob["level"], back) for back in (0, 1))
            weight = self.favour if kind in liked else 1
            share = self.older if kind in liked and old else 0
            families += [(f[1], weight * part) for f, part in ((new, 1 - share), (old, share)) if f and part]
        kind_of_source = "Metin" if mob["stone"] else "Boss" if source == "Boss" else "Monster"
        plus = self.plus[kind_of_source]
        rows = [(v + p, w * weight) for v, weight in families for p, w in plus if self.data.items[v + p]["level"] <= mob["level"]]
        self.lists[m] = (max(1, round(1 / chance)), rows)
        for v, w in rows:
            if round(w * 10) < 1:
                at = next(x for x in self.doc["upgrade level"] if x["Source"] == kind_of_source)
                self.never.setdefault(f"line {at['line']}, {kind_of_source}, column +{v % 10}", f"the weight is written as 0 in the list of monster {m}")
                break
        if chance > 1:                                       # the first piece is the list's, the rest each on its own
            total = sum(w for _, w in rows)
            self.pieces[m] += [(v, 1, (chance - 1) * w / total) for v, w in rows]

    def per_kill(self, m):
        """[(item, pieces per kill)] at the level of the monster."""
        if m in self.lists:
            n, rows = self.lists[m]
            total = sum(w for _, w in rows)
            yield from ((v, w / total / n) for v, w in rows)
        yield from ((v, count * p) for v, count, p in self.pieces[m])

    def groups(self):
        """The text of our groups."""
        out = [HEADER]
        for m in self.monsters:
            if m in self.lists:
                n, rows = self.lists[m]
                out += [f"Group\t{MARK}equip_{m}", "{", "\tType\tKill", f"\tMob\t{m}", f"\tkill_drop\t{n}"]
                out += [f"\t{i}\t{v}\t1\t{round(w * 10)}\t0" for i, (v, w) in enumerate(rows, 1)] + ["}", ""]
            if self.pieces[m]:
                out += [f"Group\t{MARK}items_{m}", "{", "\tType\tDrop", f"\tMob\t{m}"]     # 100 in this file is one kill in four
                out += [f"\t{i}\t{v}\t{count}\t{p * 400:.6f}" for i, (v, count, p) in enumerate(self.pieces[m], 1)] + ["}", ""]
        return out

    def write(self, folder):
        """Puts our groups in the file and leaves what is not ours as it was. Returns how many groups of others were kept
        and replaced, and how many of ours were there from an earlier run."""
        os.makedirs(folder, exist_ok=True)
        path, old = os.path.join(folder, FILE), ""
        if os.path.exists(path):
            with open(path, encoding="latin-1", newline="") as f:     # latin-1 keeps every byte, whatever the names are in
                old = f.read()
            if not os.path.exists(path + ".before-drop-tables"):
                shutil.copyfile(path, path + ".before-drop-tables")
        rest, count = merge(old, set(self.monsters))
        end = "\r\n" if "\r\n" in old else "\n"
        with open(path + ".new", "w", encoding="latin-1", newline="") as f:
            f.write((rest + end * 2 if rest else "") + end.join(self.groups()))
        os.replace(path + ".new", path)
        return count


def merge(old, covered):
    """The text of a drop file without our groups and without the Kill and Drop groups of the monsters we cover. The rest
    stays byte for byte: the other monsters, the Limit groups (we write none) and what is between groups."""
    out, count, block = [], dict(kept=0, replaced=0, ours=0), None

    def close():
        name = (block[0].split() + ["", ""])[1]
        fields = {c[0].lower(): c[-1] for c in (x.split() for x in block[1:]) if c}
        if name.startswith(MARK):
            count["ours"] += 1
        elif fields.get("type", "").lower() in ("kill", "drop") and fields.get("mob", "").isdigit() and int(fields["mob"]) in covered:
            count["replaced"] += 1
        else:
            count["kept"] += 1
            out.extend(block)

    for line in old.splitlines(keepends=True):
        if line.lower().startswith("group"):                         # as the server: a group begins with this word
            if block:
                close()
            block = [line]
        elif block:
            block.append(line)
            if line.strip() == "}":
                close()
                block = None
        elif line.strip() != HEADER:
            out.append(line)
    if block:
        close()
    return "".join(out).rstrip("\r\n"), count


# ---------------------------------------------------------------- the check

class Hunt:
    """What one player finds per hour at each level, on the map the experience model chooses, without metins or bosses."""

    def __init__(self, drops, profile):
        self.drops, self.data, self.profile = drops, drops.data, profile
        self.rows = {}
        for lv in range(1, 99):
            exp, name, kills = self.data.world.best_map(lv, model.STUDY, **profile)
            here = {m: c for m, c in self.data.standing[name].items() if m in self.data.world.mobs}
            total, found, gold = sum(here.values()), Counter(), 0.0
            for m, c in here.items():
                mob = self.data.mobs[m]
                rate = kills * c / total * model.percent(model.STUDY, lv, mob["level"]) / 100
                gold += rate * mob["gold"] * {"PAWN": .2, "S_PAWN": .2, "KNIGHT": .25, "S_KNIGHT": .3}[mob["rank"]] * 1.09
                for item, p in drops.per_kill(m):
                    found[item] += rate * p
            self.rows[lv] = dict(hours=self.data.world.need[lv] / exp, kills=kills, found=found, gold=gold)

    def slots(self, who, level, upto=99):
        """The eight pieces of a full set of the best families of this level or, up to `upto`, better: the vnums for each place."""
        job, weapons = PLAYERS[who]
        for kinds in [weapons, [f"BODY {job}"], [f"HEAD {job}"], *([k] for k in COMMON)]:
            yield {v + n for k in kinds for l, v in self.data.kinds[k] if (self.data.best(k, level) or (999,))[0] <= l <= upto for n in range(10)}

    def set_hours(self, who, level):
        """Average hours to find the eight pieces, hunting at that level."""
        found = self.rows[level]["found"]
        rates = [sum(found[v] for v in s) for s in self.slots(who, level, level)]
        if min(rates) <= 0:
            return math.inf
        step = 0.02 / min(rates)
        return sum((1 - math.prod(1 - math.exp(-r * t * step) for r in rates)) * step for t in range(1500))

    def set_level(self, who, level):
        """The level at which half the players have the set just by levelling up, and the hours since `level`."""
        slots, have, hours = list(self.slots(who, level)), [0.0] * 8, 0.0
        for lv in range(1, 99):
            row = self.rows[lv]
            have = [h + row["hours"] * sum(row["found"][v] for v in s) for h, s in zip(have, slots)]
            hours += row["hours"] if lv >= level else 0
            if math.prod(1 - math.exp(-h) for h in have) >= .5:
                return lv, hours
        return None, hours


def check(drops):
    data, doc, bad = drops.data, drops.doc, []

    def expect(ok, text):
        print(("ok   " if ok else "FAIL ") + text)
        if not ok:
            bad.append(text)

    entries = [(m, v) for m in drops.monsters for v, _ in drops.per_kill(m)]
    gear = [(m, v) for m, v in entries if data.items[v]["type"] in ("WEAPON", "ARMOR")]
    print(f"{len(drops.monsters)} monsters, {len(entries)} lines, {len({v for _, v in entries})} different items")
    expect(all(v in data.items for _, v in entries), "every item exists in the data")
    expect(all(data.items[v]["level"] <= data.mobs[m]["level"] for m, v in gear), "no piece above the level of the monster that gives it")
    specials = {v for vs in data.special.values() for v in vs}
    rare = [data.mobs[m]["rank"] for m, v in gear if v - v % 10 in specials]
    expect(set(rare) <= {"BOSS", "KING", "S_KNIGHT"} and rare, "special weapons only from bosses, metins and strong knights")
    expect(all(p <= 1 for m in drops.monsters for _, _, p in drops.pieces[m]), "no chance above one")
    expect(not drops.never, "every chance is one the server can draw" + "".join(f"\n     {where}: {why}" for where, why in drops.never.items()))

    hunts = {name: Hunt(drops, kw) for name, kw in (("dedicated", {}), ("casual", dict(kpm=10, aoe=2)))}
    hunt = hunts["dedicated"]
    print("\nper hour, dedicated: level, kills, pieces of equipment, own materials, books, scrolls, red potions, yang, yang of the pieces at the NPC")
    own = {data.mobs[m]["own"] for m in drops.monsters}
    books, scroll = set(data.of("SKILLBOOK")), set(data.of("USE", "USE_TUNING"))
    red = set(data.of("USE", "USE_POTION", lambda i: i["values"][0]))
    for lv in (5, 10, 15, 20, 25, 30, 35, 40):
        r, f = hunt.rows[lv], hunt.rows[lv]["found"]
        equip = {v: n for v, n in f.items() if data.items[v]["type"] in ("WEAPON", "ARMOR")}
        print(f"{lv:>3} {r['kills']:6.0f} {sum(equip.values()):6.1f} " + " ".join(f"{sum(n for v, n in f.items() if v in s):6.2f}" for s in (own, books, scroll, red))
              + f" {r['gold']:8,.0f} {sum(n * data.items[v]['price'] / 5 * .97 for v, n in equip.items()):8,.0f}")
    print("\nfull set of eight: the level at which half the players have it just by levelling up; hours of hunting only at its level")
    for row in doc["set targets"]:
        level, most = int(row["Set of level"]), int(row["Half have it by level"])
        for who in PLAYERS:
            a, b = (h.set_hours(who, level) for h in hunts.values())
            lv, hours = hunt.set_level(who, level)
            expect(lv is not None and lv <= most, f"level {level} {who}: at level {lv}, {hours:.1f} h after {level}; only there {a:.0f} h, casual {b:.0f} h")
    given = {v for _, v in entries}
    needs = {i: n for i, n in data.materials(drops.top).items() if i not in given}
    print(f"\nmaterials for equipment up to level {drops.top}: {len(data.materials(drops.top))}, of which {len(drops.orphans)} no monster gives (metins do);"
          f" still from monsters above {drops.top}: {len(needs)}, first asked for " + ", ".join(f"+{p}: {n}" for p, n in sorted(Counter(needs.values()).items())))
    for lv in (10, 20, 30, 40):
        f, best = hunt.rows[lv]["found"], data.best("SWORD", lv)[1]
        chance = [int(data.sets[data.items[best + n]["set"]][2]) for n in range(7)]
        swords, takes = sum(f[best + n] for n in range(10)), model.smith(chance)[0]
        print(f"best sword at level {lv}: {swords:.2f} per hour, dedicated; a +7 takes {takes:.1f} of them at the blacksmith, {takes / swords:.0f} h alone")
    special = [v for vs in data.special.values() for v in vs]
    print("special weapons per hour from strong knights at 30, 35 and 40: "
          + ", ".join(f"{sum(n for v, n in hunt.rows[lv]['found'].items() if v - v % 10 in special):.4f}" for lv in (30, 35, 40)))
    print("\nmetins: pieces, books, scrolls each; bosses the same")
    for m in drops.monsters:
        mob = data.mobs[m]
        if mob["stone"] or mob["rank"] in ("BOSS", "KING"):
            f = Counter()
            for v, p in drops.per_kill(m):
                f["piece" if data.items[v]["type"] in ("WEAPON", "ARMOR") else "book" if v in books else "scroll" if v in scroll else "other"] += p
            print(f"  {'metin' if mob['stone'] else 'boss'} of level {mob['level']}: " + ", ".join(f"{k} {n:.2f}" for k, n in f.items()))
    return bad


def selfcheck():
    assert number("1/120") == 1 / 120 and number("15 %") == .15 and number("—") == 0 and number("1/3,000") == 1 / 3000
    assert span("1–45") == range(1, 46) and span("30") == range(30, 31)
    doc = tables()
    assert set(doc) >= {"chances", "upgrade level", "potions", "dealing", "set targets"}
    for r in doc["upgrade level"]:
        assert abs(sum(number(v) for k, v in r.items() if k.startswith("+")) - 1) < 1e-9, r["Source"]
    # the file of the operator: what is not ours stays as it was, and a second run changes nothing
    other = "// mine\r\nGroup\tA\r\n{\r\n\tMob\t9\r\n\tType\tdrop\r\n\t1\t10\t1\t5\r\n}\r\n"
    limit = "Group B\n{\n\tType\tLimit\n\tMob\t7\n\tLevel_limit\t20\n\t1\t\xb0\xa1\t1\t5\n}\n"
    mine = f"Group\t{MARK}items_7\n{{\n\tType\tDrop\n\tMob\t7\n}}\n"
    theirs = "group C\n{\n\tType\tKill\n\tmob\t7\n\tkill_drop\t3\n}\n"
    text, count = merge(other + theirs + HEADER + "\n" + mine + limit, {7})
    assert (text, count) == ((other + limit).rstrip("\n"), dict(kept=2, replaced=1, ours=1))
    assert merge(text + "\n\n" + HEADER + "\n" + mine, {7}) == (text, dict(kept=2, replaced=0, ours=1))
    return doc


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--share")
    ap.add_argument("--out")
    ap.add_argument("--refine")
    a = ap.parse_args()
    doc = selfcheck()
    if not a.share or not a.refine:
        return 0
    drops = Drops(Data(a.share, a.refine), doc)
    bad = check(drops)
    if a.out and not bad:
        n = drops.write(a.out)
        print(f"\nwritten: {os.path.join(a.out, FILE)}; of the groups that were there, {n['kept']} kept, {n['replaced']} replaced"
              f" and {n['ours']} of an earlier run written again")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
