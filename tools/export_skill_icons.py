"""Export PlayerBuffBar's skill icons and ActiveSkills row index from PoE2."""

import argparse
from io import BytesIO
import json
from pathlib import Path
import struct

from PIL import Image

from export_game_data import ROOT, read_files, string


TABLE = "data/balance/activeskills.datc64"
STRIDE = 348
DEST = ROOT / "Plugins/PlayerBuffBar"
SIZE = 64
COLUMNS = 32


def export(root):
    raw = read_files(root, [TABLE])[TABLE]
    count = struct.unpack_from("<I", raw)[0]
    boundary = 4 + count * STRIDE
    if not count or raw[boundary:boundary + 8] != b"\xbb" * 8:
        raise ValueError("Check ActiveSkills schema and icon column")
    data = raw[boundary:]
    slots = {}
    indices = []
    for pos in range(4, boundary, STRIDE):
        row = raw[pos:pos + STRIDE]
        path = string(row, data, 40).lower()
        if path and not path.endswith(".dds"):
            raise ValueError(f"Unexpected skill icon path: {path}")
        indices.append(dict(id=string(row, data), name=string(row, data, 8),
                            slot=slots.setdefault(path, len(slots)) if path else -1))

    if len({item["id"] for item in indices if item["id"]}) != count:
        raise ValueError("Expected unique nonempty ActiveSkills IDs")

    textures = read_files(root, slots)
    rows = (len(slots) + COLUMNS - 1) // COLUMNS
    sheet = Image.new("RGBA", (COLUMNS * SIZE, rows * SIZE))
    for path, slot in slots.items():
        with Image.open(BytesIO(textures[path]), formats=["DDS"]) as texture:
            if texture.width != texture.height:
                raise ValueError(f"Non-square skill icon: {path}")
            icon = texture.convert("RGBA")
            if icon.width != SIZE:
                icon = icon.resize((SIZE, SIZE), Image.Resampling.LANCZOS)
            sheet.paste(icon, (slot % COLUMNS * SIZE, slot // COLUMNS * SIZE))
    missing = sum(item["slot"] < 0 for item in indices)
    print(f"{count} ActiveSkills rows, {len(slots)} distinct textures, {missing} without art")
    return sheet, indices


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game_dir", type=Path)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    sheet, indices = export(args.game_dir / "Bundles2")
    png = DEST / "SkillIcons.png"
    index = ROOT / "GameHelper/Data" / "SkillIcons.json"
    if args.check:
        with Image.open(png) as old:
            if old.size != sheet.size or old.convert("RGBA").tobytes() != sheet.tobytes():
                raise SystemExit("SkillIcons.png is stale")
        if json.loads(index.read_text()) != indices:
            raise SystemExit("SkillIcons.json is stale")
    else:
        sheet.save(png)
        index.write_text("[\n" + ",\n".join("  " + json.dumps(item) for item in indices) + "\n]\n",
                         encoding="utf-8")


if __name__ == "__main__":
    main()
