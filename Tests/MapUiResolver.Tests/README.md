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
fixture checks that the controller resolver rejects the legacy keyboard layout
unless its parent is positively identified as the controller `map_overlay` layer.
If both fixed paths fail, the fallback checks direct HUD children by control name,
then validates both viewports. Its name lookup follows the approach in
[poe2-access](https://github.com/Ali-Bueno/poe2-access/blob/643b48c7f85b4f4107626d6d28d2d8db38e505d4/Poe2Accessibility/Services/Layout/InGameFields.cs).
The moved-layer cases are synthetic. For a live failure, use Radar's **Copy map
diagnostics** with the large map open and again with only the minimap visible.

Only 0.5.5 rendering was verified in game. For each new game version, check the HUD
with Radar's Draw Area/Zone Map setting enabled.
