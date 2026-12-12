"""Refresh GH data from an unpacked PoE2 Bundles2 installation. See GameHelper/Data/README.md."""

import argparse
import json
from pathlib import Path
import re
import struct

import ooz


ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / "GameHelper/Data"
ENUMS = ROOT / "GameHelper/RemoteEnums"
# PoE2 1.0.0 fixed row widths in bytes. Validate before reading columns.
STRIDES = {
    "worldareas": 736, "monstervarieties": 1046, "tags": 44,
    "stats": 106, "animation": 114, "endgamemapbiomes": 164, "endgamemaps": 249,
}
FLAGS = {"humanoid": 1, "beast": 2, "undead": 4, "construct": 8, "demon": 16, "eldritch": 32}


def path_hash(path):
    """PoE2 file index uses MurmurHash64A on lowercase paths."""
    data = path.lower().encode()
    mask = (1 << 64) - 1
    m = 0xC6A4A7935BD1E995
    h = (0x1337B33F ^ (len(data) * m)) & mask
    for i in range(0, len(data) - 7, 8):
        k = struct.unpack_from("<Q", data, i)[0] * m & mask
        k ^= k >> 47
        h = (h ^ (k * m & mask)) * m & mask
    tail = len(data) % 8
    if tail:
        h = (h ^ int.from_bytes(data[-tail:], "little")) * m & mask
    h = (h ^ (h >> 47)) * m & mask
    return h ^ (h >> 47)


def unpack_bundle(path, start=0, size=None):
    with path.open("rb") as f:
        total, count, block = struct.unpack("<I32xII16x", f.read(60))
        end = total if size is None else start + size
        if not (0 <= start < end <= total) or not block or count != (total + block - 1) // block:
            raise ValueError(f"Unexpected bundle layout in {path}")
        sizes = struct.unpack(f"<{count}I", f.read(count * 4))
        first = start // block
        f.seek(sum(sizes[:first]), 1)
        result = bytearray()
        for i in range(first, (end - 1) // block + 1):
            length = min(block, total - i * block)
            chunk = ooz.decompress(f.read(sizes[i]), length)
            if len(chunk) != length:
                raise ValueError(f"Short block in {path}")
            result.extend(chunk[max(0, start - i * block):end - i * block])
        return result


def read_files(root, paths):
    """Read selected virtual files from the installed Bundles2 directory."""
    root = root.resolve()
    index = unpack_bundle(root / "_.index.bin")
    bundles = []
    pos = 4
    for _ in range(struct.unpack_from("<I", index)[0]):
        length = struct.unpack_from("<I", index, pos)[0]
        bundles.append(index[pos + 4:pos + 4 + length].decode())
        pos += length + 8
    count = struct.unpack_from("<I", index, pos)[0]
    entries = memoryview(index)[pos + 4:pos + 4 + 20 * count]
    wanted = {path_hash(path): path for path in paths}
    result = {}
    for key, bundle, offset, size in struct.iter_unpack("<QIII", entries):
        if key not in wanted:
            continue
        name = wanted.pop(key)
        path = (root / (bundles[bundle] + ".bundle.bin")).resolve()
        if not path.is_relative_to(root):
            raise ValueError(f"Invalid bundle path {path}")
        result[name] = unpack_bundle(path, offset, size)
        if not wanted:
            return result
    raise ValueError(f"Missing files: {list(wanted.values())}")


def tables(root):
    files = read_files(root, [f"data/balance/{name}.datc64" for name in STRIDES])
    result = {}
    for filename, raw in files.items():
        name = Path(filename).stem
        stride = STRIDES[name]
        rows = struct.unpack_from("<I", raw)[0]
        boundary = 4 + rows * stride
        if not rows or raw[boundary:boundary + 8] != b"\xbb" * 8:
            raise ValueError(f"Check {name} schema, expected {stride} bytes per row")
        result[name] = ([raw[i:i + stride] for i in range(4, boundary, stride)], raw[boundary:])
    return result


def string(row, data, column=0):
    start = struct.unpack_from("<Q", row, column)[0]
    end = data.find(b"\0\0", start)
    while end >= 0 and (end - start) % 2:
        end = data.find(b"\0\0", end + 1)
    if start < 8 or end < 0:
        raise ValueError(f"Bad string reference {start}")
    return data[start:end].decode("utf-16-le")


def names(table):
    rows, data = table
    return [string(row, data) for row in rows]


def categories(tables):
    tags = names(tables["tags"])
    bits = {tags.index(tag): flag for tag, flag in FLAGS.items()}
    rows, data = tables["monstervarieties"]
    for row in rows:
        count, start = struct.unpack_from("<QQ", row, 152)
        if count and (start < 8 or start + count * 16 > len(data)):
            raise ValueError("Invalid MonsterVarieties.Tags list")
        mask = 0
        for i in range(count):
            tag = struct.unpack_from("<Q", data, start + 16 * i)[0]
            if tag >= len(tags):
                raise ValueError(f"Invalid tag index {tag}")
            mask |= bits.get(tag, 0)
        if mask:
            yield string(row, data), mask


def tsv(header, pairs):
    lines = [header]
    seen = set()
    for key, value in sorted(pairs):
        if not key or key in seen or re.search(r"[\r\n\t]", key + str(value)):
            raise ValueError(f"Invalid or duplicate TSV key {key!r}")
        seen.add(key)
        lines.append(f"{key}\t{value}")
    if not seen:
        raise ValueError("Unexpected empty TSV")
    return "\n".join(lines) + "\n"


def enum(name, ids):
    stats = name == "GameStats"
    lines = [
        f'// <copyright file="{name}.cs" company="None">',
        "// Copyright (c) None. All rights reserved.",
        "// </copyright>", "", "// Generated by tools/export_game_data.py. See GameHelper/Data/README.md.",
        "namespace GameHelper.RemoteEnums", "{",
        f"    public enum {name}" + ("" if stats else " : int"), "    {",
        "#pragma warning disable CS1591, SA1602",
    ]
    seen = set()
    for i, key in enumerate(ids):
        if stats:
            key = key.replace("+", "positive_").replace("-", "negative_").replace("%", "percentage")
        if not re.fullmatch("[a-zA-Z_][a-zA-Z_0-9]*", key) or key in seen:
            raise ValueError(f"Invalid or duplicate {name} member {key!r}")
        seen.add(key)
        value = f"{i} + 1" if stats else f"0x{i:X}"
        lines.append(f"        {key} = {value},")
    return "\n".join(lines + ["#pragma warning restore CS1591, SA1602", "    }", "}", ""])


def review(tables, areas):
    # These JSON files also contain hand-authored labels, colors and feature tags.
    biomes = json.loads((ROOT / "Plugins/Atlas2/json/biome.json").read_text(encoding="utf-8-sig"))
    for i, key in enumerate(names(tables["endgamemapbiomes"])):
        if biomes.get(str(i), {}).get("Label", "").replace(" ", "") != key:
            print(f"Review Atlas2 biome {i}: {key}")
    maps = json.loads((DATA / "WorldAreaTags.json").read_text(encoding="utf-8-sig"))
    for row in tables["endgamemaps"][0]:
        index = struct.unpack_from("<Q", row)[0]
        key, name = areas[index]
        if not key.startswith("Map"):
            continue
        if key not in maps:
            unique = tables["worldareas"][0][index][395]
            if unique not in (0, 1):
                raise ValueError(f"Check WorldAreas.IsUniqueMapArea for {key}")
            entry = {"name": name, "type": "unique" if unique else "normal", "group": "map",
                     "tags": ["hideout"] if key.startswith("MapHideout") else []}
            print("Review WorldAreaTags: " + json.dumps({key: entry}, ensure_ascii=False))
        elif maps[key].get("name") != name:
            print(f"Review WorldAreaTags: {key} = {name}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game_dir", type=Path, help="PoE2 installation containing Bundles2")
    parser.add_argument("--check", action="store_true", help="compare without writing")
    args = parser.parse_args()
    source = tables((args.game_dir / "Bundles2").resolve())
    rows, data = source["worldareas"]
    areas = [(string(r, data), string(r, data, 8)) for r in rows]
    outputs = {
        DATA / "WorldAreaNames.tsv": tsv(
            "# Generated by tools/export_game_data.py from WorldAreas.datc64\n# internal_id\tdisplay_name",
            ((key, name) for key, name in areas if name)),
        DATA / "MonsterCategories.tsv": tsv(
            "# Generated by tools/export_game_data.py from MonsterVarieties.Tags\n# "
            + " ".join(f"{key}={bit}" for key, bit in FLAGS.items()), categories(source)),
        ENUMS / "GameStats.cs": enum("GameStats", names(source["stats"])),
        ENUMS / "Animation.cs": enum("Animation", names(source["animation"])),
    }
    review(source, areas)
    changed = False
    for path, content in outputs.items():
        if path.exists() and path.read_text(encoding="utf-8") == content:
            print(f"Current: {path.name}")
            continue
        changed = True
        if not args.check:
            path.write_text(content, encoding="utf-8")
        print(("Outdated: " if args.check else "Updated: ") + path.name)
    return int(args.check and changed)


if __name__ == "__main__":
    raise SystemExit(main())
