#!/usr/bin/env python3
"""Reads the monster and item tables of a server's data folder, and writes the monster table back (drop_tables.py).

The formats are the ones src/Libraries/Game.Server reads (MonsterData, ItemData, LzoXtea). Nothing of what is read is
written to this repository. Standard library only; a few seconds for both files.

    python -I tools/analysis/server_data.py        # self-check, with made-up data
"""
import struct

KEYS = {b"MMPT": (0x497446, 0x4A0B, 0x86EB7, 0x68189D), b"MIPX": (0x2A4A1, 0x45415AA, 0x185A8BE7, 0x1AAD6AB)}
HEAD = {b"MMPT": "<4sII", b"MIPX": "<4sIIII"}                           # the last number is the size of what follows
MONSTER = struct.Struct("<I25s25s5B4I2BH3I4B2I2hB2H6s11s2I3B65sf4I25s5B")
ITEM = struct.Struct("<II25s25s4B4I2I10s15s24s12sIH3B")
MIN_YANG = struct.calcsize("<I25s25s5B")                                # where the two yang numbers are in a monster
MASK, DELTA = 0xFFFFFFFF, 0x9E3779B9


def _xtea(data, key, encrypt):
    words, out = struct.unpack(f"<{len(data) // 4}I", data), []
    rounds, total = [], 0
    for _ in range(32):
        first = (total + key[total & 3]) & MASK
        total = (total + DELTA) & MASK
        rounds.append((first, (total + key[(total >> 11) & 3]) & MASK))
    back = rounds[::-1]
    for i in range(0, len(words), 2):
        y, z = words[i], words[i + 1]
        if encrypt:
            for a, b in rounds:
                y = (y + ((((z << 4) & MASK ^ (z >> 5)) + z) & MASK ^ a)) & MASK
                z = (z + ((((y << 4) & MASK ^ (y >> 5)) + y) & MASK ^ b)) & MASK
        else:
            for a, b in back:
                z = (z - ((((y << 4) & MASK ^ (y >> 5)) + y) & MASK ^ b)) & MASK
                y = (y - ((((z << 4) & MASK ^ (z >> 5)) + z) & MASK ^ a)) & MASK
        out += (y, z)
    return struct.pack(f"<{len(out)}I", *out)


def _unpack(s, i):
    """LZO1X, the way of the server's own reader."""
    out, state = bytearray(), 0

    def more(i, n):
        while not s[i]:
            n, i = n + 255, i + 1
        return n + s[i], i + 1

    if s[i] >= 18:
        n = s[i] - 17
        out += s[i + 1:i + 1 + n]
        i, state = i + 1 + n, min(n, 4) if s[i] < 22 else 4
    while True:
        t, i = s[i], i + 1
        if t & 0xC0:
            back, n, then, i = (s[i] << 3) + (t >> 2 & 7) + 1, (t >> 5) + 1, t & 3, i + 1
        elif t & 0x30:
            low = 31 if t & 0x20 else 7
            n = (t & low) + 2
            if n == 2:
                n, i = more(i, low + 2)
            v, i = s[i] | s[i + 1] << 8, i + 2
            back, then = (v >> 2) + 1, v & 3
            if low == 7:
                back = ((t & 8) << 11) + (v >> 2)
                if not back:
                    return bytes(out)
                back += 16384
        elif state == 0:
            n = t + 3
            if n == 3:
                n, i = more(i, 18)
            out += s[i:i + n]
            i, state = i + n, 4
            continue
        else:
            back, n, then, i = (t >> 2) + (s[i] << 2) + (2049 if state == 4 else 1), 3 if state == 4 else 2, t & 3, i + 1
        for _ in range(n):
            out.append(out[-back])
        out += s[i:i + then]
        i, state = i + then, then


def _pack(raw):
    """The same format without compressing: one long literal and the end mark."""
    zeros, last = divmod(len(raw) - 18 - 1, 255)
    return b"\0" + b"\0" * zeros + bytes([last + 1]) + raw + b"\x11\0\0"


def read(path):
    """(kind, the rows as one block of bytes)"""
    data = open(path, "rb").read()
    kind = data[:4]
    if kind not in KEYS:
        raise SystemExit(f"{path}: not a monster or item table of the server")
    start = struct.calcsize(HEAD[kind])
    size, _, real = struct.unpack_from("<4x3I", data, start)
    plain = _xtea(data[start + 16:start + 16 + size], KEYS[kind], False)
    rows = _unpack(plain, 4) if plain[:4] == b"MCOZ" else b""
    if not rows or len(rows) != real:
        raise SystemExit(f"{path}: cannot be read")
    return kind, rows


def without_yang(rows):
    """The monster table with the yang of every monster at 0, to know whether two are the same but for that."""
    out = bytearray(rows)
    for at in range(MIN_YANG, len(out), MONSTER.size):
        out[at:at + 8] = bytes(8)
    return out


def pack_monsters(rows):
    packed = b"MCOZ" + _pack(rows)
    padded = packed + b"\0" * (-len(packed) % 8)
    body = b"MCOZ" + struct.pack("<3I", len(padded), len(packed) - 4, len(rows)) + _xtea(padded, KEYS[b"MMPT"], True)
    return struct.pack(HEAD[b"MMPT"], b"MMPT", len(rows) // MONSTER.size, len(body)) + body


def text(raw):
    return raw.split(b"\0")[0].decode("cp1252", "replace")


def monsters(rows):
    names = ("id", "", "name", "type", "rank", "", "level", "", "min_yang", "max_yang", "exp", "hp", "", "", "defence", "", "", "", "", "dx", "ht")
    for at in range(0, len(rows), MONSTER.size):
        r = MONSTER.unpack_from(rows, at)
        m = {k: v for k, v in zip(names, r) if k}
        m.update(name=text(m["name"]), own=r[32], creature=text(r[36]), at=at)
        yield m


def items(rows):
    for at in range(0, len(rows), ITEM.size):
        r = ITEM.unpack_from(rows, at)
        limits = [struct.unpack_from("<BI", r[14], n) for n in (0, 5)]
        yield dict(id=r[0], name=text(r[3]), type=r[4], sub=r[5], size=r[7], anti=r[8], buy=r[12], sell=r[13],
                   level=next((v for t, v in limits if t == 1), 0), limited=any(t == 1 for t, _ in limits), values=struct.unpack("<6i", r[16]), next=r[18], set=r[19])


def selfcheck():
    import os
    import tempfile
    assert (MONSTER.size, ITEM.size) == (255, 156)
    rows = bytearray(MONSTER.size * 40)
    for n in range(40):
        struct.pack_into("<I", rows, n * MONSTER.size, 100 + n)
        struct.pack_into("<2I", rows, n * MONSTER.size + MIN_YANG, n, 2 * n)
    path = os.path.join(tempfile.mkdtemp(), "mob_proto")
    with open(path, "wb") as f:
        f.write(pack_monsters(bytes(rows)))
    kind, back = read(path)
    os.remove(path)
    os.rmdir(os.path.dirname(path))
    assert kind == b"MMPT" and back == bytes(rows)
    assert [(m["id"], m["max_yang"]) for m in monsters(back)][-1] == (139, 78)


if __name__ == "__main__":
    selfcheck()
