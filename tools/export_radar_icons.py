"""Convert PoE2's minimap texture to Radar's PNG without changing its grid."""

import argparse
from io import BytesIO
from pathlib import Path

from PIL import Image

from export_game_data import ROOT, read_files


SOURCE = "art/2dart/minimap/player.dds"
OUTPUT = ROOT / "Plugins/Radar/icons.png"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game_dir", type=Path, help="PoE2 installation containing Bundles2")
    parser.add_argument("--check", action="store_true", help="compare decoded pixels without writing")
    args = parser.parse_args()
    raw = read_files(args.game_dir / "Bundles2", [SOURCE])[SOURCE]
    with Image.open(BytesIO(raw), formats=["DDS"]) as sheet:
        if sheet.mode != "RGBA" or sheet.width != 14 * 64 or sheet.height % 64:
            raise ValueError(f"Review Radar's icon layout for {sheet.size} {sheet.mode}")
        print(f"{SOURCE} has 14 columns and {sheet.height // 64} rows")
        if OUTPUT.exists():
            with Image.open(OUTPUT) as old:
                if sheet.size == old.size and old.convert("RGBA").tobytes() == sheet.tobytes():
                    print("Current: icons.png")
                    return 0
                if sheet.height < old.height:
                    raise ValueError("The installed texture is shorter than Radar's current sheet")
        if args.check:
            print("Outdated: icons.png")
            return 1
        png = BytesIO()
        sheet.save(png, format="PNG")
        OUTPUT.write_bytes(png.getvalue())
        print(f"Updated {OUTPUT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
