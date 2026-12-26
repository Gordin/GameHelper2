# Controller map regression checks

Build the full application solution first, as required by the repository:

```powershell
dotnet build GameOverlay.sln -c Release
dotnet run --project Tests/MapUiResolver.Tests -c Release
```

This package-free console runner links the production map resolver and references the
real GameOffsets project. It checks hidden maps, stale/unreadable pointers, invalid
vectors and transforms, and replacement of the map pair. A failed assertion returns
a nonzero exit code. It does not attach to a game or validate live offsets.

## Historical validation and manual checks

PoE2 1.0 on v3.0.8-controller-r2: the active HUD changed during a keyboard to
controller switch. The previous controller parent at index 0 had no children.
The production resolver returned the large map and minimap at indices [2][1]
and [2][2] on a live controller HUD. Both had zoom 0.5. This checks lookup,
not the final overlay rendering. Repeat the manual checks after game updates.

Live read-only inspection of PoE2 0.5.5 confirmed controller viewports at
`GameUi[0][1]` (large) and `GameUi[0][2]` (mini). Both have the same viewport
vtable, valid parent backlinks and zoom 0.5. The large viewport was visible and
the minimap hidden with the large map open. The production resolver was also
run directly against that process and resolved both viewports successfully.

The former `ControllerModeMapParentPtr` (+0xB98) points at ordinary containers;
their bytes at the zoom offset decode to `Int32BitsToSingle(7)`, which the first
candidate incorrectly accepted. The regression runner covers that false positive
and both mode-specific paths. The user subsequently confirmed the second build
works in-game in controller mode. The broader gameplay regression checklist is:

- Start in keyboard/mouse mode in a combat area. Check both maps, map pan/zoom,
  terrain outlines, POIs and icons.
- Switch to controller mode. Check the large map and minimap while moving.
- Open/close the large map, change minimap size, resize the game window, travel to
  another area, then switch back to keyboard/mouse. Repeat in both startup modes.
- Check that inventory, world map, passive tree and other blocking panels hide
  Radar correctly. Their controller paths are outside this patch's scope.
- If testing local co-op, separately check its map placement and blocking panels;
  this patch does not change co-op camera tracking or input-mode detection.

The current build keeps upstream's keyboard lookup. The synthetic keyboard
fixture checks that the controller resolver rejects the legacy keyboard layout.
Only 0.5.5 rendering was verified in game. For each new game version, check the HUD
with Radar's Draw Area/Zone Map setting enabled.
