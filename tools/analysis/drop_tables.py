#!/usr/bin/env python3
"""Turns the tables of docs/design/items/drop-tables.md into the server's drop files, and checks them with the hunting model (BAL-09).

The rules and every number of ours are in the document, in tables marked with `<!-- table: name -->`. The items and the
monsters are looked up in the operator's own data by what they are (kind, level, class, creature), never by a list
in this repository: nothing of that data is written here (CLAUDE.md, rule 9). The files come out of this script only;
a change is made in the document and the script is run again. Standard library only, a few seconds.

    python -I tools/analysis/drop_tables.py                                            # self-check of the document's tables
    python -I tools/analysis/drop_tables.py --data <server>/data [--out <folder>] [--yang]
    python -I tools/analysis/drop_tables.py --data <server>/data --counts <file>       # what fell in the server's own code

<server>/data is the folder the game server reads. --out can be the same one.
"""
import argparse
import math
import os
import shutil
import struct
import sys
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
import experience_model as model  # noqa: E402
import server_data  # noqa: E402

HEADER = "# Written by tools/analysis/drop_tables.py from docs/design/items/drop-tables.md. Do not edit: change the document and run it."
DOC = os.path.join(HERE, "..", "..", "docs", "design", "items", "drop-tables.md")
EXP = os.path.join(HERE, "..", "..", "src", "Libraries", "Game.Server", "Data", "exp.csv")
SOURCES = {"PAWN": "Pawn", "S_PAWN": "Strong pawn", "KNIGHT": "Knight", "S_KNIGHT": "Strong knight", "BOSS": "Boss", "KING": "Boss"}
RANKS = list(SOURCES)
TYPES = {1: "WEAPON", 2: "ARMOR", 3: "USE", 17: "SKILLBOOK", 28: "COSTUME"}
SUBTYPES = {"WEAPON": dict(enumerate(["SWORD", "DAGGER", "BOW", "TWO_HANDED", "BELL", "FAN", "ARROW"])),
            "ARMOR": dict(enumerate(["BODY", "HEAD", "SHIELD", "WRIST", "FOOTS", "NECK", "EAR"])), "USE": {0: "POTION", 2: "TUNING", 18: "CHANGE", 19: "ADD"}, "COSTUME": {2: "SASH"}}
ONE_IN = 4_000_000                                                     # the sides of the server's dice
YANG_COPY, COPY = ".before-yang", ".before-drop-tables"
FILE, MARK = "mob_drop_item.txt", "drop_tables_"                      # the names of our groups begin with the mark
CLASSES = {"warrior": 4, "ninja": 8, "sura": 16, "shaman": 32}         # the bit that forbids an item to each
PLAYERS = {"warrior": ("warrior", ["SWORD", "TWO_HANDED"]), "dagger ninja": ("ninja", ["DAGGER"]), "archer": ("ninja", ["BOW"]),
           "sura": ("sura", ["SWORD"]), "shaman": ("shaman", ["FAN", "BELL"])}
MAX_LEVEL = 99
# part of the kills of a rank that give yang, and what the lucky piles add (the server's rules); a metin is of the last rank
YANG_CHANCE, YANG_LUCK = {"PAWN": .2, "S_PAWN": .2, "KNIGHT": .25, "S_KNIGHT": .3, "BOSS": .5, "KING": 1}, 1.09
STONES = range(28030, 28044)                                          # the spirit stones at +0; each grade is 100 more
SHOP_KINDS = {"weapon": ("SWORD", "TWO_HANDED", "DAGGER", "BOW", "FAN", "BELL"), "armor": tuple(f"BODY {c}" for c in CLASSES),
              "helmet": tuple(f"HEAD {c}" for c in CLASSES), "shield": ("SHIELD",), "shoes": ("FOOTS",), "bracelet": ("WRIST",),
              "necklace": ("NECK",), "earrings": ("EAR",)}
COMMON = ["SHIELD", "WRIST", "FOOTS", "NECK", "EAR"]
SKILLS = {s for a, b in ((1, 6), (16, 21), (31, 36), (46, 51), (61, 67), (76, 82), (91, 97), (106, 112)) for s in range(a, b)}      # of the eight branches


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


def spans(cell):
    """'68, 70, 75–77' as a set of levels."""
    return {n for part in cell.split(",") for n in span(part.strip())}


def span(cell):
    a, _, b = cell.replace("–", "-").partition("-")
    return range(int(a), int(b or a) + 1)


# ---------------------------------------------------------------- the operator's data

class Data:
    """The data folder of a server, read as the server reads it (server_data.py)."""

    def __init__(self, folder):
        path = lambda *names: os.path.join(folder, *names)
        self.sets = {int(c[0]): c for c in (x.split("#")[0].split() for x in model.lines(path("refine_proto.txt"))) if c}
        self.rows, self.written = server_data.read(path("mob_proto"))[1], False
        if os.path.exists(path("mob_proto" + YANG_COPY)):            # our yang is in the table: the data's own is in the copy
            before = server_data.read(path("mob_proto" + YANG_COPY))[1]
            if server_data.without_yang(before) == server_data.without_yang(self.rows):
                self.rows, self.written = before, True               # another table since then: the copy is of the old one
        self.mobs, self.keepers = {}, set()
        for m in server_data.monsters(self.rows):
            if m["type"] in (0, 2):
                m.update(stone=m["type"] == 2, rank=RANKS[m["rank"]], yang=(m["min_yang"] + m["max_yang"]) / 2)
                self.mobs[m["id"]] = m
            elif m["type"] == 1:
                self.keepers.add(m["id"])
        self.items = {}
        for i in server_data.items(server_data.read(path("item_proto"))[1]):
            i["type"], i["sub"] = TYPES.get(i["type"], ""), SUBTYPES.get(TYPES.get(i["type"]), {}).get(i["sub"], "")
            self.items[i["id"]] = i
        self.shops = defaultdict(list)                                # {keeper: [item]} of the shops that are there
        if os.path.exists(path("shops.tsv")) and os.path.exists(path("shop_items.tsv")):
            read = lambda f: [c for c in (x.split("\t") for x in model.lines(path(f))[1:]) if len(c) > 2 and c[0].isdigit()]
            keeper = {c[0]: int(c[2]) for c in read("shops.tsv") if c[2].isdigit()}
            for c in read("shop_items.tsv"):
                if c[0] in keeper and c[1].isdigit():
                    self.shops[keeper[c[0]]].append(int(c[1]))
        group, sets = (model.World.groups(path(f)) for f in ("group.txt", "group_group.txt"))
        maps = [m for m in sorted(os.listdir(path("maps"))) if os.path.isdir(path("maps", m))]
        self.standing = {m: model.World.counts(path("maps", m), group, sets, self.mobs) for m in maps}
        self.world = w = model.World.__new__(model.World)            # the hunting model, on the maps it hunts on
        w.need = [0] + [int(x) for x in model.lines(EXP) if x.strip()]
        w.mobs = {m: [b["level"], b["hp"], b["exp"], b["dx"], b["ht"], b["defence"]] for m, b in self.mobs.items()
                  if not b["stone"] and b["rank"] not in ("BOSS", "KING")}
        w.weapon = w.best_weapons([(i["level"], (i["values"][3] + i["values"][4]) / 2, i["values"][5], (i["values"][1] + i["values"][2]) / 4)
                                   for v, i in self.items.items()
                                   if i["type"] == "WEAPON" and i["sub"] in ("SWORD", "TWO_HANDED") and not i["anti"] & 4 and v % 10 == 5])
        w.maps = {m: w.spawns(path("maps", m), group, sets) for m in model.MAPS if m in self.standing}
        self.families()

    def families(self):
        """The ordinary equipment, by kind: [(level, vnum of +0)], and the special weapons. A family is special when it costs
        more than twice another of up to ten levels above: the kind of piece that must not fall from an ordinary monster."""
        kinds = defaultdict(list)
        for v, i in self.items.items():
            if v % 10 or i["type"] not in ("WEAPON", "ARMOR") or not i["set"] or any(v + n not in self.items for n in range(10)):
                continue
            slot = i["sub"]
            if i["type"] == "WEAPON":
                if slot and slot != "ARROW":
                    kinds[slot].append((i["level"], v))
            elif slot in ("BODY", "HEAD"):
                able = [c for c, flag in CLASSES.items() if not flag & i["anti"]]
                if len(able) == 1:
                    kinds[f"{slot} {able[0]}"].append((i["level"], v))
            elif slot in COMMON:
                kinds[slot].append((i["level"], v))
        self.kinds, self.special = {}, defaultdict(list)
        for kind, rows in sorted(kinds.items()):
            rows.sort()
            keep = {}
            for level, v in rows:
                if any(level < l <= level + 10 and self.items[u]["sell"] * 2 < self.items[v]["sell"] for l, u in rows):
                    self.special[level].append(v)
                else:
                    keep.setdefault(level, v)
            self.kinds[kind] = sorted((level, v) for level, v in keep.items() if level <= MAX_LEVEL)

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

    def asked(self, level, plus):
        """The materials whose first use is on ordinary equipment of this level, to reach this upgrade level."""
        first = {}
        for of, v in sorted(f for rows in self.kinds.values() for f in rows):
            for n in range(9):
                for item in map(int, self.sets.get(self.items[v + n]["set"], [0] * 3)[3::2]):
                    first.setdefault(item, set()).add((of, n + 1))
        return sorted(i for i, uses in first.items() if i in self.items and min(uses) == (level, plus))

    def of(self, type_, sub="", test=lambda i: True):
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
        self.by_map = defaultdict(list)                      # monster: the materials that the table of the maps gives it
        for row in doc["materials by map"]:
            found = data.asked(int(row["First asked for by equipment of level"]), int(row["To reach"].strip("+")))
            who = [m for name in row["Map"].split(",") for m in data.standing.get(name.strip(" `"), ()) if data.mobs[m]["level"] in spans(row["Monsters of level"])
                   and not data.mobs[m]["stone"] and SOURCES[data.mobs[m]["rank"]] != "Boss"]
            if not found or not who:
                raise SystemExit(f"{DOC}, line {row['line']}: the data has no such {'monster' if found else 'material'}; nothing was written")
            for m in dict.fromkeys(who):
                self.by_map[m].append(found[-1])             # at level 87 two are asked for together: the first is the alchemist's work
        owned = {data.mobs[m]["own"] for m in placed} | {i for given in self.by_map.values() for i in given}
        self.orphans = {level: sorted(i for i in data.materials(level) if i in data.items and i not in owned)
                        for level in range(1, top + 1)}
        self.grades = {int(k[1:]): number(v) for k, v in doc["spirit stones"][0].items() if k != "line" and number(v)}
        self.kinds = self.deal(sorted(data.kinds), int(own["creatures that favour each kind of equipment"]))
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
            if row["Item"] == "spirit stone":
                self.pieces[m] += [(v + 100 * g, 1, chance * p / len(STONES)) for v in STONES for g, p in self.grades.items()]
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
            mine = [i for i in dict.fromkeys([mob["own"], *self.by_map.get(m, ())]) if i in d.items]
            if mine or mob["own"]:
                return mine
            family = [o for o in d.mobs.values() if o["own"] in d.items and o["creature"] == mob["creature"]]
            return [min(family, key=lambda o: (abs(o["level"] - mob["level"]), o["id"]))["own"]] if family and mob["creature"] else []
        if item == "skill book":
            return d.of("SKILLBOOK", test=lambda i: i["values"][0] in SKILLS)
        if item == "blessing scroll":
            return d.of("USE", "TUNING", lambda i: not i["values"][0] and i["sell"])[:1]
        if item in ("red potion", "blue potion"):
            return [self.potion_steps(item)[self.potions[mob["level"]] - 1]]
        if item in ("green change", "green add"):            # the two of the server for items up to level 40
            return [{"green change": 71151, "green add": 71152}[item]]
        if item == "material without a monster":
            return self.orphans[mob["level"]]
        if item in ("change", "add"):                        # the ordinary ones are the last before the green ones
            return [v for v in d.of("USE", item.upper()) if v < 71151][-1:]
        if item == "soul stone":
            return [50513]
        if item == "first grade sash":
            return d.of("COSTUME", "SASH", lambda i: i["values"][0] == 1)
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

    def yang(self, m):
        """The average yang of a pile: the data's, or the document's where the data has none."""
        mob = self.data.mobs[m]
        if mob["max_yang"]:
            return mob["yang"]
        points = [(int(r["Monster of level"]), number(r["Yang"])) for r in self.doc["yang"]]
        low = max((p for p in points if p[0] <= mob["level"]), default=points[0])
        high = min((p for p in points if p[0] >= mob["level"]), default=points[-1])
        part = (mob["level"] - low[0]) / (high[0] - low[0]) if high[0] > low[0] else 0
        times = self.doc["yang by rank"][0]["Metin" if mob["stone"] else SOURCES[mob["rank"]]]
        return (low[1] + (high[1] - low[1]) * part) * float(times)

    def monster_table(self):
        """(the monster table with the document's yang in the monsters that have none, how many)."""
        rows, changed = bytearray(self.data.rows), 0
        for m, mob in self.data.mobs.items():
            if not mob["max_yang"] and mob["level"]:
                average = self.yang(m)
                struct.pack_into("<2I", rows, mob["at"] + server_data.MIN_YANG, round(average * .8), round(average * 1.2))
                changed += 1
        return server_data.pack_monsters(bytes(rows)), changed

    def shops(self):
        """{keeper: [(item, count)]}"""
        out, d = defaultdict(list), self.data
        for row in self.doc["shops"]:
            wanted = spans(row["Of level"])
            for count in (int(c) for c in row["Count"].split(",")):
                if row["Item"] in ("red potion", "blue potion"):
                    found = [v for n, v in enumerate(self.potion_steps(row["Item"]), 1) if n in wanted]
                elif row["Item"] == "arrow":
                    found = d.of("WEAPON", "ARROW", lambda i: i["level"] in wanted and i["buy"] and i["limited"])
                else:
                    found = [v for kind in SHOP_KINDS[row["Item"]] for level, v in d.kinds[kind] if level in wanted]
                out[int(row["Keeper"])] += [(v, count) for v in found]
        return out

    def potion_steps(self, item):
        at = item == "blue potion"
        return self.data.of("USE", "POTION", lambda i: i["values"][at] and not i["values"][not at] and i["sell"])

    def shop_files(self, old):
        """{file: its text}: our shops, and the ones of other keepers that were there. `old` is the text of each file, or None."""
        shops, names = self.shops(), ("shops.tsv", "shop_items.tsv")
        lists = {names[0]: ["vnum\tname\tnpc_vnum"], names[1]: ["shop_vnum\titem_vnum\tcount"]}
        if all(old[f] is not None for f in names):
            rows = {}
            for f, needed in zip(names, ((0, 2), (0, 1, 2))):
                rows[f] = []
                for at, line in enumerate(old[f].splitlines()[1:], 2):
                    c = line.split("\t")
                    if line.strip():
                        if len(c) < 3 or not all(c[n].strip().isdigit() for n in needed):
                            raise SystemExit(f"{f}, line {at}: not a line of this table; nothing was written")
                        rows[f].append((int(c[0]), int(c[2]), line))
            kept = {shop for shop, keeper, _ in rows[names[0]] if keeper not in shops and shop not in shops}
            for f in names:
                lists[f] += [line for shop, _, line in rows[f] if shop in kept]
        for keeper, things in shops.items():
            lists[names[0]].append(f"{keeper}\tshop_{keeper}\t{keeper}")
            lists[names[1]] += [f"{keeper}\t{v}\t{count}" for v, count in things]
        return {f: "\n".join(x) + "\n" for f, x in lists.items()}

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

    def write(self, folder, data, yang):
        """Writes everything, or nothing: what is there is read and understood first, the new files are written beside, and only
        then they take the place of the old ones, which are copied the first time. Returns what became of the groups of
        drops, and in how many monsters it wrote yang."""
        old = {}
        for f in (FILE, "shops.tsv", "shop_items.tsv"):
            there = next((p for p in (os.path.join(folder, f), os.path.join(data, f)) if os.path.exists(p)), None)
            old[f] = None
            if there:
                with open(there, encoding="latin-1", newline="") as text:    # latin-1 keeps every byte, whatever the names are in
                    old[f] = text.read()
        rest, count = merge(old[FILE] or "", set(self.monsters))
        end = "\r\n" if "\r\n" in rest else "\n"
        new = {FILE: (rest + end * 2 if rest else "") + end.join(self.groups()), **self.shop_files(old)}
        new = {f: x.encode("latin-1") for f, x in new.items()}
        changed = 0
        if yang:
            table, changed = self.monster_table()
            if changed:
                new["mob_proto"] = table

        os.makedirs(folder, exist_ok=True)
        for f, content in new.items():
            with open(os.path.join(folder, f + ".new"), "wb") as out:
                out.write(content)
        for f in new:
            path = os.path.join(folder, f)
            copy = path + (YANG_COPY if f == "mob_proto" else COPY)
            stale = f == "mob_proto" and os.path.samefile(folder, data) and not self.data.written      # a new table of the operator
            if os.path.exists(path) and (stale or not os.path.exists(copy)):
                shutil.copyfile(path, copy)
            os.replace(path + ".new", path)
        return count, changed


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

def kinds_of(drops):
    """{the item of a target: its numbers in the data}"""
    d = drops.data
    return {"skill book": set(d.of("SKILLBOOK")), "blessing scroll": set(d.of("USE", "TUNING")), "soul stone": {50513},
            "spirit stone": {v + 100 * g for v in STONES for g in range(5)},
            "own material": {m["own"] for m in d.mobs.values() if m["own"]} | {i for given in drops.by_map.values() for i in given}}


def check_targets(drops, expect):
    """What an hour gives against the hourly targets, by ten levels: the monsters of the hunting maps, as many as stand there, at their own
    level, with the kills, metins and bosses of the document's hour. A target of 0 is a rule: nobody of those levels gives it."""
    data, kinds = drops.data, kinds_of(drops)
    stand = Counter()
    for name in model.MAPS:
        stand.update(data.standing.get(name, {}))
    for row in drops.doc["hourly targets"]:
        kind, levels = kinds[row["Item"]], spans(row["Levels"])
        low, _, high = row["Per hour"].replace("–", "-").partition("-")
        low, high = float(low) * .9, float(high or low) * 1.1
        gives = {m: sum(p for v, p in drops.per_kill(m) if v in kind) for m in drops.monsters if data.mobs[m]["level"] in levels}
        if not high:
            expect(not any(gives.values()), f"no monster of level {min(levels)} to {max(levels)} gives a {row['Item']}")
            continue
        for ten in sorted({n // 10 for n in levels}):
            hour = next(h for h in drops.doc["an hour"] if min(n for n in levels if n // 10 == ten) in span(h["Levels"]))
            here = {"Kills": [], "Metins": [], "Bosses": []}
            for m in gives:
                mob = data.mobs[m]
                if mob["level"] // 10 == ten and m in stand:
                    here["Metins" if mob["stone"] else "Bosses" if SOURCES[mob["rank"]] == "Boss" else "Kills"].append(m)
            if row["Item"] == "own material":                # among the monsters that have one: the document says where nobody has
                here["Kills"], here["Bosses"] = [m for m in here["Kills"] if gives[m]], []
            elif not here["Metins"]:
                continue
            if here["Kills"]:
                got = sum(float(hour[k]) * sum(gives[m] * stand[m] for m in ms) / sum(stand[m] for m in ms) for k, ms in here.items() if ms)
                expect(low <= got <= high, f"{row['Item']}, levels {max(min(levels), ten * 10)} to {min(max(levels), ten * 10 + 9)}: {got:.3g} an hour, the target is {row['Per hour'].replace('–', '-')}")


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
                gold += rate * drops.yang(m) * YANG_CHANCE[mob["rank"]] * YANG_LUCK
                for item, p in drops.per_kill(m):
                    found[item] += rate * p
            whole = Counter(found)                           # with the metins and the bosses of the document's hour, of the nearest level
            hour = next(h for h in drops.doc["an hour"] if lv in span(h["Levels"]))
            for key, stone in (("Metins", True), ("Bosses", False)):
                near = [m for m in drops.monsters if self.data.mobs[m]["stone"] == stone and (stone or SOURCES[self.data.mobs[m]["rank"]] == "Boss")]
                level = min((self.data.mobs[m]["level"] for m in near), key=lambda n: (abs(n - lv), n))
                near = [m for m in near if self.data.mobs[m]["level"] == level]
                rate = float(hour[key]) / len(near) * model.percent(model.STUDY, lv, level) / 100
                for m in near:
                    for item, p in drops.per_kill(m):
                        whole[item] += rate * p
            self.rows[lv] = dict(whole=whole, hours=self.data.world.need[lv] / exp, kills=kills, found=found, gold=gold)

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


def fits(sizes):
    """Whether these pieces fit in a shop window of 5 by 8, put in as the server does: the first free place, row by row."""
    used = set()
    for size in sizes:
        place = next(((x, y) for y in range(9 - size) for x in range(5) if not any((x, y + n) in used for n in range(size))), None)
        if place is None:
            return False
        used |= {(place[0], place[1] + n) for n in range(size)}
    return True


def npc_pays(item, taken=0):
    """What an NPC gives for one, after its fee (the server's rule); `taken` is what was spent on it."""
    price = item["sell"] // 5
    return price - price * 3 // 100 - taken


def best_sale(data, v, scrolls):
    """The most yang one can make on average from this piece: selling it now, or upgrading it first, to any level. At the
    blacksmith a failure destroys it; with blessing scrolls, counted as if they were free, it loses a level. The materials count
    as free too, so the real gain is never more than this. Returns (yang, levels of upgrade)."""
    steps, at = [], v
    while at in data.items and data.items[at]["next"] in data.items and data.items[at]["set"] in data.sets:
        row = data.sets[data.items[at]["set"]]
        steps.append((int(row[2]), int(row[1])))
        at = data.items[at]["next"]
    best, at = (npc_pays(data.items[v]), 0), v
    for k in range(1, len(steps) + 1):
        at = data.items[at]["next"]
        chances = [c for c, _ in steps[:k]]
        tries = model.scroll(chances) if scrolls else model.smith(chances)
        pieces = 1 if scrolls else tries[0]
        made = npc_pays(data.items[at], sum(t * fee for t, (_, fee) in zip(tries, steps))) / pieces
        best = max(best, (made, k))
    return best


def check_sales(drops, expect):
    """Nobody may buy from an NPC and sell to an NPC for more, not even by way of the blacksmith."""
    data, gains = drops.data, []
    shops = {keeper: [v for v, _ in things] for keeper, things in drops.shops().items()}
    for keeper, things in data.shops.items():
        shops.setdefault(keeper, things)
    for keeper, things in shops.items():
        for v in dict.fromkeys(v for v in things if v in data.items):
            for scrolls in (False, True):
                made, level = best_sale(data, v, scrolls)
                if made > data.items[v]["buy"]:
                    gains.append(f"keeper {keeper}, item {v}: costs {data.items[v]['buy']:,}, gives {made:,.0f} at +{level}"
                                 + (" with scrolls" if scrolls else ""))
    expect(not gains, f"no NPC pays more for a thing of the {len(shops)} shops than it cost, upgraded or not" + "".join(f"\n     {x}" for x in gains))
    found = []
    for v in sorted({v - v % 10 for m in drops.monsters for v, _ in drops.per_kill(m) if data.items[v]["type"] in ("WEAPON", "ARMOR")}):
        now, (made, level) = npc_pays(data.items[v]), best_sale(data, v, False)
        if level:
            found.append((made - now, v, now, level))
    if found:
        more, v, now, level = max(found)
        print(f"note {len(found)} families that fall give more yang to the NPC upgraded first; the most: item {v}, {now:,} as it falls and {now + more:,.0f} at +{level}")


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

    zero = sum(not m["max_yang"] for m in data.mobs.values())
    if data.written:
        print("note the yang in mob_proto is the one an earlier run wrote; --yang writes it again, from the document as it is now")
    elif zero:
        print(f"WARN {zero} of {len(data.mobs)} monsters give no yang in the data"
              + (": THE SERVER HAS NO YANG FROM MONSTERS" if zero == len(data.mobs) else "") + "; --yang writes the document's")
    for keeper, things in drops.shops().items():
        expect(keeper in data.keepers, f"the keeper {keeper} is in the data")
        expect(fits([data.items[v]["size"] for v, _ in things]), f"the {len(things)} things of {keeper} fit in the shop window")

    check_targets(drops, expect)
    check_sales(drops, expect)

    hunts = {name: Hunt(drops, kw) for name, kw in (("dedicated", {}), ("casual", dict(kpm=10, aoe=2)))}
    hunt = hunts["dedicated"]
    print("\nper hour, dedicated: level, kills, pieces of equipment, own materials, books, scrolls, red potions, yang, yang of the pieces at the NPC")
    books, scroll, own = (kinds_of(drops)[k] for k in ("skill book", "blessing scroll", "own material"))
    red = set(data.of("USE", "POTION", lambda i: i["values"][0]))
    for lv in (5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 95):
        r, f = hunt.rows[lv], hunt.rows[lv]["found"]
        equip = {v: n for v, n in f.items() if data.items[v]["type"] in ("WEAPON", "ARMOR")}
        print(f"{lv:>3} {r['kills']:6.0f} {sum(equip.values()):6.1f} " + " ".join(f"{sum(n for v, n in f.items() if v in s):6.2f}" for s in (own, books, scroll, red))
              + f" {r['gold']:8,.0f} {sum(n * data.items[v]['sell'] / 5 * .97 for v, n in equip.items()):8,.0f}")
    print("\nper hour with the metins and bosses of the document's hour: level, books, scrolls, soul stones, spirit stones of these tables, materials with an owner")
    kinds = kinds_of(drops)
    for lv in (30, 50, 75, 95):
        print(f"{lv:>3} " + " ".join(f"{sum(n for v, n in hunt.rows[lv]['whole'].items() if v in kinds[k]):7.3f}" for k in ("skill book", "blessing scroll", "soul stone", "spirit stone", "own material")))
    print("\nfull set of eight: the level at which half the players have it just by levelling up; hours of hunting only at its level")
    for row in doc["set targets"]:
        level, most = int(row["Set of level"]), int(row["Half have it by level"])
        for who in PLAYERS:
            a, b = (h.set_hours(who, level) for h in hunts.values())
            lv, hours = hunt.set_level(who, level)
            expect(lv is not None and lv <= most, f"level {level} {who}: at level {lv}, {hours:.1f} h after {level}; only there {a:.0f} h, casual {b:.0f} h")
    given = {v for _, v in entries}
    needs = {i: n for i, n in data.materials(drops.top).items() if i not in given}
    print(f"\nmaterials for equipment up to level {drops.top}: {len(data.materials(drops.top))}, of which {len(drops.orphans[drops.top])} no monster gives (metins do);"
          f" still from monsters above {drops.top}: {len(needs)}, first asked for " + ", ".join(f"+{p}: {n}" for p, n in sorted(Counter(needs.values()).items())))
    for lv in (10, 20, 30, 40, 50, 60, 75, 87):
        f, best = hunt.rows[lv]["found"], data.best("SWORD", lv)[1]
        chance = [int(data.sets[data.items[best + n]["set"]][2]) for n in range(7)]
        swords, takes = sum(f[best + n] for n in range(10)), model.smith(chance)[0]
        print(f"best sword at level {lv}: {swords:.2f} per hour, dedicated; a +7 takes {takes:.1f} of them at the blacksmith, {takes / swords:.0f} h alone" if swords else f"best sword at level {lv}: none on the map of that level")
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


def compare(drops, path):
    """The count of DropTablesSimulationTests, by the server's own code, against the document: by ten levels and by kind of thing."""
    data, kinds, bad = drops.data, {}, 0
    for v, i in data.items.items():
        kinds[v] = "equipment" if i["type"] in ("WEAPON", "ARMOR") else "skill book" if i["type"] == "SKILLBOOK" else "potion" if i["sub"] == "POTION" else \
            "scroll" if i["sub"] == "TUNING" else "other"
    kinds.update({v + 100 * g: "spirit stone" for v in STONES for g in range(5)})
    kinds.update({i: "material" for i in kinds_of(drops)["own material"]} | {50513: "soul stone"})
    killed, fell, due, spread = {}, Counter(), Counter(), Counter()
    for monster, times, item, count in (map(int, x.split("\t")) for x in model.lines(path)[1:]):
        killed[monster] = times
        fell[data.mobs[monster]["level"] // 10, "yang" if item == 1 else kinds[item]] += count
    ours = set(drops.monsters)
    for monster, times in killed.items():
        if monster not in ours:
            continue
        mob = data.mobs[monster]
        each = drops.yang(monster) * YANG_LUCK
        due[mob["level"] // 10, "yang"] += times * YANG_CHANCE[mob["rank"]] * each
        spread[mob["level"] // 10, "yang"] += times * YANG_CHANCE[mob["rank"]] * each ** 2 * 2.2
        for item, p in drops.per_kill(monster):
            key = data.mobs[monster]["level"] // 10, kinds[item]
            due[key] += times * p
            spread[key] += times * p * 2                     # two at a time at most: the variance is no more than this
    kills = Counter()
    for monster, times in killed.items():
        kills[data.mobs[monster]["level"] // 10] += times
    print("\ncount of the server's own code against the document: levels, kills, thing, fell, expected")
    for key in sorted(due):
        far = abs(fell[key] - due[key])
        stones = key[1] == "spirit stone" and key[0] < 8     # the server gives those of the lower metins by its own configuration
        ok = stones or far <= max(.1 * due[key], 4 * math.sqrt(spread[key]))
        bad += not ok
        print(f"{'ok  ' if ok else 'FAIL'} {key[0] * 10}-{key[0] * 10 + 9} {kills[key[0]]:>7} {key[1]:<13} {fell[key]:>12,} {due[key]:>14,.1f} {fell[key] / due[key] * 100 - 100:+.1f} %")
    return bad


def stone_readings(doc):
    """The average number of soul stones from Grand Master 1 to Perfect Master: the readings are counted over all the steps."""
    one_in, earliest, certain = ([int(v) for k, v in r.items() if k.startswith("G")] for r in doc["soul stone readings"])
    at, total = {0: 1.0}, 0.0                                # {readings so far: chance}
    for sides, first, last in zip(one_in, earliest, certain):
        after = Counter()
        for reads, p in at.items():
            while p:
                reads, total = reads + 1, total + p
                up = 0 if reads < first else 1 if reads > last else 1 / sides
                after[reads] += p * up
                p *= 1 - up
        at = after
    return total


def selfcheck():
    assert number("1/120") == 1 / 120 and number("15 %") == .15 and number("—") == 0 and number("1/3,000") == 1 / 3000
    assert span("1–45") == range(1, 46) and span("30") == range(30, 31)
    doc = tables()
    assert spans("68, 70, 75–77") == {68, 70, 75, 76, 77}
    assert set(doc) >= {"chances", "upgrade level", "potions", "dealing", "set targets", "materials by map", "an hour", "hourly targets", "soul stone readings"}
    for r in doc["upgrade level"]:
        assert abs(sum(number(v) for k, v in r.items() if k.startswith("+")) - 1) < 1e-9, r["Source"]
    # a skill takes the same hours from Master to Grand Master by books (55 good ones at 35 %, one in four of the class) as from there by stones
    hourly = {r["Item"]: float(r["Per hour"]) for r in doc["hourly targets"] if r["Item"] in ("skill book", "soul stone")}
    books, stones = 55 / .35 / (hourly["skill book"] / 4), stone_readings(doc) / hourly["soul stone"]
    assert abs(stones / books - 1) < .05, (books, stones)
    # the file of the operator: what is not ours stays as it was, and a second run changes nothing
    other = "// mine\r\nGroup\tA\r\n{\r\n\tMob\t9\r\n\tType\tdrop\r\n\t1\t10\t1\t5\r\n}\r\n"
    limit = "Group B\n{\n\tType\tLimit\n\tMob\t7\n\tLevel_limit\t20\n\t1\t\xb0\xa1\t1\t5\n}\n"
    mine = f"Group\t{MARK}items_7\n{{\n\tType\tDrop\n\tMob\t7\n}}\n"
    theirs = "group C\n{\n\tType\tKill\n\tmob\t7\n\tkill_drop\t3\n}\n"
    text, count = merge(other + theirs + HEADER + "\n" + mine + limit, {7})
    assert (text, count) == ((other + limit).rstrip("\n"), dict(kept=2, replaced=1, ours=1))
    assert npc_pays(dict(sell=1000)) == 194
    assert merge(text + "\n\n" + HEADER + "\n" + mine, {7}) == (text, dict(kept=2, replaced=0, ours=1))
    return doc


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--data")
    ap.add_argument("--out")
    ap.add_argument("--yang", action="store_true", help="also write mob_proto with yang where the data has none")
    ap.add_argument("--counts", help="the file written by DropTablesSimulationTests, to compare with the document")
    a = ap.parse_args()
    doc = selfcheck()
    if not a.data:
        return 0
    drops = Drops(Data(a.data), doc)
    if a.counts:
        return 1 if compare(drops, a.counts) else 0
    bad = check(drops)
    if a.out and not bad:
        n, yang = drops.write(a.out, a.data, a.yang)
        print(f"\nwritten in {a.out}: {FILE}, shops.tsv, shop_items.tsv; of the groups of drops that were there, {n['kept']} kept,"
              f" {n['replaced']} replaced and {n['ours']} of an earlier run written again")
        if a.yang:
            print(f"and mob_proto, with yang in {yang} monsters that had none" if yang else "mob_proto was not written: every monster has yang of its own")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
