# Supply chest preview investigation

## Live observation

Abandoned Prison, G4_5_1, instance 33992E6E. All coordinates below are grid X, Y.

* At player position (1929.3, 954.4), the native sleeping entity map contained 2,299 entries. A generic Metadata/MiscellaneousObjects/Doodad at (1344.5, 799.5) had Animated.ModelPath ending in Conquerors/Supplies/Supplies_01.ao. Neither native entity map contained SuppliesChestCampaign. The decoration was about 605 grid units away.
* The same decoration, a RockBucket at (1345.4, 775.2) and a Felling_Torch at (1345.7, 774.6) fit supplies_nomonsters_01.arm without rotation. Their room grid offsets are (33, 40), (34, 16) and (34, 15). The decoration gives a room origin of (1311.5, 759.5).
* The first ServerDoodadNoBlocking placement, StandardCrate at (26, 30), gives (1337.5, 789.5). The real Metadata/Chests/Conquerors/SuppliesChestCampaign appeared at exactly that position with the player at (1227.2, 943.1). This checks the offset retrospectively. The guard spawner at (12, 14) would mark (1323.5, 773.5).
* The live terrain tile references had no path containing 'suppl' or 'conquer'. Searches for room and marker strings timed out. No conclusion about retained room structures follows from these searches.

## Implications for Radar

The bridge's cached sleeping list can be empty even when AreaInstance.ScanSleepingEntities has thousands of objects to inspect. Radar checks awake and sleeping Doodad entities for the supply model prefix below. It uses the decoration position as an approximate target and records chest entities even when their decorations are missing.

In Bastille instance `634B96A3`, an isolated 3×3 forced blank centered at (1161.5, 379.5) contained a supply chest at (1169.5, 390.5). The center was blocked. The Breach at (908.5, 333.5) had a fully walkable 69×69 floor with extra blank tiles touching two corners. Radar excludes known supply rooms, including opened chests, before showing a terrain-based Breach preview. A live Breach initiator takes precedence.

The largest distance between a supply model and the first server placement across the 24 applicable templates is 20.6 grid units. Radar uses a 24-unit radius to allow for placement rounding. An opened chest suppresses any matching marker in that radius for the remainder of the instance, including decorations observed later. Test fresh entry, rotated rooms and adjacent encounters separately. One distant match does not establish full-area availability on entry.

## Additional campaign placements

Three rooms outside the 38 ExtraTerrainFeatures templates use Metadata/MiscellaneousObjects/Conquerors/Doodad_Conquerors. Both awake and sleeping scans accept that path. Act1/1_4/Rooms/RedVale.arm and Act2/2_9/Rooms/Unique/Landmark_01.arm use the dedicated Supplies model folder. Mud Burrow (Act1/1_3/Rooms/Unique/Landmark_02.arm) uses a pattern of expedition containers, crates and piles around the StandardCrate placement.

Offline checks covered all 41 rooms in eight orientations. The Act 2 landmark has no explicit server chest placement in its room file, so only its decoration could be checked. Live validation of the three campaign placements is still pending.

## Installed room templates

The 38 paths come from Exile Forge's room list under Metadata/Terrain/Gallows/Leagues/Conquerors/Encounters/. The table uses the installed game assets read through tools/export_game_data.py. Each room has one GenericGuardWerewolfSpawner and three ServerDoodadNoBlocking placements. The first server placement is a candidate chest anchor validated in only the room above. Coordinates are local to the room before rotation or reflection.

24 rooms use a model under Metadata/Terrain/Doodads/Leagues/Conquerors/Supplies/. Of those, 19 have only one ordinary decoration. The other 14 rooms lack that prefix and have at least six ordinary decorations each. SupplyRooms matches these 14 by relative placement of distinct Doodad models. It tries eight rotations/reflections and requires all but one of the selected models within two grid units of their expected positions. Canopy variants need a longer pattern because they share similar clusters. The marker estimates the first server placement using the matched prop's terrain height.

Offline checks used all 38 templates in eight orientations with both grid and fractional placement coordinates. The 14 generic templates matched at the expected locations and the other 24 produced no extra pattern matches. These checks do not establish live coverage if the game omits props. In Solitary Confinement F31971BD the dedicated model at (654.5, 2133.5) was visible from (625.2, 2785.2). The generic matcher produced no extra markers there.

| Room | Supply model | Model X,Y | First server placement X,Y | Ordinary decorations |
|---|---|---|---|---:|
| act1_supplies_01.arm | Supplies_01.ao | 40,35 | 28,41 | 7 |
| act1_supplies_02.arm | — | — | 19,27 | 7 |
| act1_supplies_03.arm | — | — | 26,45 | 6 |
| act2_supplies_faridun_01.arm | Act2/Faridin/Supplies_Faridin_01.ao | 33,33 | 28,31 | 4 |
| act2_supplies_lostmen_01.arm | Act2/BonePits/Supplies_01.ao | 34,37 | 38,27 | 1 |
| act2_supplies_maraketh_01.arm | Act2/Supplies_01.ao | 33,38 | 26,24 | 5 |
| act2_supplies_titangrotto_01.arm | Act2/TitanGrotto/Supplies_TitanGrotto_01.ao | 39,40 | 25,28 | 1 |
| act3_supplies_01.arm | Act3/Supplies_01.ao | 29,33 | 23,28 | 1 |
| act3_supplies_apexoffilth_01.arm | Act3/Supplies_VaalSunkenCity_01.ao | 35,40 | 45,22 | 1 |
| act3_supplies_carver_01.arm | Act3/Supplies_Carver_01.ao | 36,37 | 33,23 | 2 |
| act3_supplies_vaalpast_01.arm | Act3/Supplies_VaalPast_01.ao | 33,37 | 31,25 | 1 |
| act3_supplies_vaalpresent_01.arm | Act3/Supplies_VaalPresent_01.ao | 34,33 | 40,25 | 1 |
| act3_supplies_vaalsunkencity_01.arm | Act3/Supplies_VaalSunkenCity_01.ao | 35,40 | 45,22 | 1 |
| act4_supplies_goblin_01.arm | Act4/Supplies_Goblin_01.ao | 39,36 | 30,26 | 1 |
| act4_supplies_karui_01.arm | Act4/Supplies_Karui_01.ao | 33,33 | 30,21 | 1 |
| act4_supplies_kedgebay_01.arm | Act4/Supplies_KedgeBay_01.ao | 40,36 | 28,27 | 1 |
| act4_supplies_precursor_01.arm | — | — | 35,20 | 7 |
| act4_supplies_prison_01.arm | Act4/PrisonSupplies01.ao | 32,42 | 26,34 | 1 |
| act4_supplies_prison_02.arm | Act4/PrisonSupplies02.ao | 34,41 | 23,37 | 1 |
| act4_supplies_twilight_01.arm | Act4/SuppliesTwilighAct4t01.ao | 38,45 | 25,36 | 1 |
| act5_supplies_blightoriath_01.arm | Act5/BlightOriath01.ao | 39,33 | 24,22 | 1 |
| act5_supplies_dominus_01.arm | Act5/SuppliesDominus01.ao | 34,36 | 23,32 | 1 |
| act5_supplies_gardens_01.arm | Act5/SuppliesGardensOriath01.ao | 38,35 | 21,26 | 1 |
| act5_supplies_gemling_01.arm | — | — | 25,25 | 10 |
| act5_supplies_oriathan_01.arm | Act5/SuppliesLessRuinedOriath01.ao | 37,37 | 20,31 | 1 |
| act5_supplies_ruinedoriathan_01.arm | Act5/SuppliesRuinedOriath01.ao | 34,41 | 25,23 | 1 |
| act5_supplies_twilight_01.arm | Act5/SuppliesTwilight01.ao | 34,42 | 21,32 | 1 |
| act6_supplies_beast_01.arm | — | — | 31,35 | 8 |
| canopy_supplies_01.arm | — | — | 14,43 | 25 |
| canopy_supplies_02.arm | — | — | 25,15 | 34 |
| canopy_supplies_03.arm | — | — | 14,25 | 32 |
| cemetery_supplies_01.arm | — | — | 19,23 | 16 |
| cemetery_supplies_02.arm | — | — | 8,36 | 8 |
| cemetery_supplies_03.arm | — | — | 37,25 | 10 |
| manor_supplies_01.arm | — | — | 21,24 | 11 |
| manor_supplies_02.arm | — | — | 15,45 | 10 |
| manor_supplies_03.arm | — | — | 18,21 | 17 |
| supplies_nomonsters_01.arm | Supplies_01.ao | 33,40 | 26,30 | 3 |
