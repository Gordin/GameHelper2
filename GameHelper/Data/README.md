# Refreshing game data after a PoE2 patch

Run [the exporter](../../tools/export_game_data.py) from the repository root against an updated local install with a loose `Bundles2/_.index.bin`. It reads game files offline. No running client, GH bridge, Ghidra, network requests or separate schema download are needed for the export. An installation containing only a packed Content.ggpk needs an extraction step first.

## Patch workflow

These PowerShell commands were tested with Python 3.12 and pyooz 0.0.8. Adjust the installation directory for your machine.

```powershell
python -m pip install pyooz==0.0.8
$game = 'D:\SteamLibrary\steamapps\common\Path of Exile 2'
python tools/export_game_data.py $game --check
python tools/export_game_data.py $game
git diff --stat -- GameHelper/Data GameHelper/RemoteEnums
python tools/export_game_data.py $game --check
dotnet build GameOverlay.sln -c Release
```

The first check will exit 1 if any generated file is missing or stale. Running without `--check` replaces only changed generated files. The second check should print four current files and exit 0. Both modes also print advisory Atlas differences. Review these separately, as described below. Keep the installation unchanged during the run.

Build the whole solution to embed the TSVs and JSON and recompile plugins that inline enum values. Rebuild separately distributed plugins that use these enums too. Review saved numeric stat filters and animation expressions such as `PlayerAnimation.Equals(268)` by name against the previous enum in Git. The exporter leaves user settings untouched.

## PlayerBuffBar skill icons

Refresh both files together after a game update. The cooldown record gives
the zero-based ActiveSkills row. The exporter reads the stable ID, English
display name and icon path at bytes 0, 8 and 40 respectively (348-byte rows
in 1.0), extracts the referenced DDS textures and writes
`Plugins/PlayerBuffBar/SkillIcons.png` and `GameHelper/Data/SkillIcons.json`. The JSON maps
each row to its ID, name and a 64-pixel cell or -1 for no icon. Row order can change even
when the artwork stays the same.

```powershell
python -m pip install Pillow
python tools/export_skill_icons.py $game
python tools/export_skill_icons.py $game --check
dotnet build GameOverlay.sln -c Release
```

## Sources and conventions

The original area TSV identified `extract_worldareas_dat.py` as its source. The old category TSV credited `pathofexile-dat`. The repository exporter replaces both workflows. It hashes lowercase paths with MurmurHash64A, looks up the bundle and byte range in the index, and uses pyooz to decompress the relevant chunks. All tables below are the base English `Data/Balance/<table>.datc64` files.

| Generated file under GameHelper | Source and transformation | 1.0.0 entries |
|---|---|---:|
| Data/WorldAreaNames.tsv | WorldAreas.Id and Name at byte offsets 0 and 8. Skip blank names and sort by ID. | 557 |
| Data/MonsterCategories.tsv | MonsterVarieties.Id at 0 and Tags at 152. Resolve 16-byte foreign references through Tags.Id. Combine matching MonsterCategory bits and omit zero masks. Preserve exact path whitespace. | 3,054 |
| RemoteEnums/GameStats.cs | Stats.Id at 0, in file order. Replace `+`, `-`, and `%` with `positive_`, `negative_`, and `percentage`. Runtime ID is row index plus one. | 30,149 |
| RemoteEnums/Animation.cs | Animation.Id at 0 in file order. Runtime ID is the zero-based row index. | 1,376 |

Counts are a comparison point for 1.0.0. Check additions, removals and changed IDs on each patch. For example, 1.0.0 has `is_dead = 2402`, `map_ritual_rite_additional_maps = 26245` and `DodgeRoll = 0x128`. When the game is available, compare Actor.AnimationId during a roll and a known stat in the GH data viewer.

## Radar minimap icons

The game stores the sheet as a BC7 texture in `Art/2DArt/Minimap/Player.dds`.
Use the same `$game` directory and pyooz installation as above. The converter
also needs Pillow with BC7 support. Run it before building the solution.

```powershell
python -m pip install Pillow==13.0.0
python tools/export_radar_icons.py $game
python tools/export_radar_icons.py $game --check
```

The converter saves the full-resolution RGBA image to `Plugins/Radar/icons.png`.
The check compares decoded pixels, so PNG compression differences do not matter.
PoE2 1.0.0 uses 14 columns and 90 rows of 64 × 64 pixels. Radar stores selections
as zero-based column and row numbers. If icons move, review existing selections
and defaults in `RadarSettings.cs`. The converter rejects a changed column count
or a shorter sheet to avoid silently dropping saved selections.

## Manual review

- [WorldAreaTags.json](WorldAreaTags.json) contains GH classifications. The script follows EndgameMaps column 0 to WorldAreas and reports missing or renamed `Map*` IDs. For new IDs it suggests JSON using WorldAreas.IsUniqueMapArea at byte 395 and the MapHideout prefix. Check type, group and feature tags before merging. Existing tags and legacy aliases stay intact. The game also references towns and league encounters in EndgameMaps.
- [Atlas2 biome defaults](../../Plugins/Atlas2/json/biome.json) use EndgameMapBiomes row numbers. Compare the ID at byte 0 with each label ignoring spaces. Review changed indices, then choose labels, colors and visibility manually.
- Radar's `*_tgt_files.txt` files are curated. For the Act 5 and 6 landmarks, WorldAreas.Topologies led to the terrain graph folders. The local `tiles.tst` lists tile definitions (`.tdt`). Room placements (`.arm`) and their tags helped identify candidates for transitions, waypoints and bosses. Check orientation and tile coordinates in game before treating a candidate as confirmed. The exporter leaves these files and hand-grouped plugin settings alone.

## If a table layout changes

Each file starts with a little-endian 32-bit row count. The fixed rows are followed by eight 0xBB bytes at the start of the variable section. String pointers are 64-bit offsets relative to that section and strings are UTF-16LE. The exporter verifies the marker at `4 + count * STRIDES[table]` before generating files. If it fails, inspect the new table schema, check the width and all used column offsets, then update the script. A matching width alone cannot detect reordered fields. Review the diff and build even when the checks pass.
