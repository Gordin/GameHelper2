# Changelog

All notable changes to GameHelper2 are documented here. This project tracks
Path of Exile 2. Game patch numbers in the entries refer to the targeted game version.

Sections marked **For plugin devs** cover plugin APIs, compatibility and tooling.

## [Unreleased]

### Added

- **PoBCompare** ranks unallocated passives by gain per point while the passive
  tree is open. Choose the stat and the maximum points. The best nodes are
  marked in the tree, and a click on a row shows its path.
- **PoBCompare** searches all numbers of Heroic Tragedy and Undying Hate for your
  jewel sockets, including new sockets and passives. It lists the numbers with
  exactly the same result and can open a trade search for them. Timeless Jewel
  calculations by [FrZRyZe](https://github.com/FrZRyZe/poe2-timeless-jewels).
- **PoBCompare** has a German translation for the new window.

## [3.1.1] - 2026-12-30

### Added

- **Radar** marks boss arenas and draws paths to them in Vaal City,
  Creek, Sinkhole (Yama) and Bastille.
- **HealthBars** can show Rage and Darkness together in a single bar
  below your health.
- **PoBCompare** previews how your stats would change if you removed
  an equipped item. With live sync enabled, hover the item to see the
  preview alongside any other eligible ring or weapon slot comparisons.

### Changed

- **HealthBars** now positions your own bars relative to the screen
  center by default. In the **Self** tab, adjust the offset or turn off
  **Position relative to screen center** to follow your character.
  The option to show mana instead of energy shield is also in this tab.

### Fixed

- **Radar** locates Breaches in Plaza and Bastille more reliably and
  excludes supply rooms from Breach previews, even after you open the crate.
- **Radar** and **HealthBars** no longer show the Spirit of the Owl's
  on-death effect as a monster. Temporary monsters now respect the
  shared ignore list.
- Fixed an error that could occur when GameHelper tried to read process
  information after Path of Exile 2 closed.

## [3.1.0] - 2026-12-28

### Added

- **Settings → Updates** checks for stable GameHelper releases on GitHub.
  You can opt into daily startup checks and automatic downloads. Choose
  **Restart now** after downloading or install on your next launch.
- GameHelper verifies the publisher signature and SHA-256 checksum before
  opening an update ZIP. You can restore the previous version or clear
  its backup from the Updates page.
- **Radar** recognizes the Steppe and Mire boss arenas. New boss arena
  icons show orange paths by default. Map diagnostics are available for
  troubleshooting controller mode.
- **PoBCompare** previews passive tree changes when you hover a node.

### Fixed

- Controller mode can find the map and minimap after their UI layers move.
- **Radar** hides estimated Abyss pit icons and paths when you reach them,
  recognizes Azmeri spirit paths with trailing underscores and preserves
  the boss list on reload.
- **PoBCompare** handles implicit weapon damage, inline item names and
  time-lost jewel radii.
- Resolved compiler warnings in world area tag loading and the animated
  model path documentation.

## [3.0.14] - 2026-12-26

### Added

- **PlayerBuffBar** can now show current and required Glory for each
  selected skill. Open **Skill Glory** on a bar and select an equipped
  skill. Its icon lights up when you have enough Glory.
- **AutoHotKeyTrigger** now offers a `SKILL_GLORY` condition for checking
  whether a skill has enough Glory or comparing its current amount with
  a threshold. Dynamic rules can use `GloryReady("eclipse")`,
  `GloryCurrent("eclipse") >= 40` and `GloryRequired("eclipse")`.

### For plugin devs

- `Actor.ReadGloryBySkillId()` returns current and required Glory by stable
  skill ID, combining matching weapon sets. Use `Actor.ReadSkillGlory()`
  for individual skill keys. The shared `SkillInfo.Rows` catalog maps
  ActiveSkills rows to IDs, names and icon slots.

## [3.0.13] - 2026-12-26

### Added

- **LootValue** now shows item prices in War Spoils chests when using
  mouse and keyboard. You can turn these labels off in LootValue settings.
  Thanks to [@iemn02](https://github.com/iemn02) for the contribution.

### Fixed

- **Radar** now finds the large map and minimap in controller mode and
  refreshes their placement when switching input modes in the same area.
  Thanks to [@oqpsk](https://github.com/oqpsk) for the controller fix and
  regression tests.
- **Radar** now removes nearby estimated Abyss pit markers when it finds
  the actual pit, preventing duplicate markers in areas such as Crypt.
- Switching input modes now clears stale passive tree nodes so plugins
  can tell when the tree is closed.
- **AutoHotKeyTrigger** rules now work across changes to buff source IDs.
  Use `PlayerBuffs.Has("invocation_skill_ready")` for new rules. Existing
  rules and **PlayerBuffBar** watchlists still accept two-digit hexadecimal
  suffixes like `_77`, `_86` and `_8A`. An exact match takes priority.
- **PlayerBuffBar** dumps and enemy aura labels now show the original buff
  names without the suffix GameHelper used to append.

### For plugin devs

- `Buffs.StatusEffects` now groups effects by their original name across
  sources. Entries with the same name combine stacks and keep the longest
  remaining duration.

## [3.0.12] - 2026-12-24

### Path of Exile 2 1.0.1

- Updated game offsets and regenerated the stat IDs, animations, monster
  categories and area names for patch 1.0.1. Area levels display correctly
  again, and the offset helper recognizes the updated life component layout.
- Updated **Atlas2** and the shared Atlas reader for map connections,
  badges, hideout rewards and Ritual planning. Corrected Grand Mirror
  detection and Delirium percentage labels.

### Added

- **LootValue** shows market prices on vendor offers and the estimated total
  value of priced items in the open stash tab. You can set a minimum tab
  total and abbreviate large values with a `k` suffix.
- **LootValue** covers more PoE 2 1.0 currencies and uniques, including
  Forgemarks and Sevira's Signets. When using PoE2 Scout, it fills gaps in
  exchange prices with poe.ninja data while keeping Scout's exchange rates.
- **Radar** adds Virtuous Statues, Sanguar Acolyte, Guarded Tomb and Sealed
  Gate to the Act 5 campaign map.

### Changed

- **Radar** now routes to the entrances for Ichor of Isolation and both
  Gnawing Alcove doors. Reaching either door counts as visiting both.
  You can still toggle each path independently.
- In Asala's Dream, **Radar** now points to the entrances for Asala's
  Ambition (previously Underground Ambush) and Court of Sacred Waters
  (previously Waterfall Room).
- **LootValue** skips unrelated UI panels when scanning ground labels,
  reduces repeated item scans and updates translations across all supported
  languages.

### Fixed

- **LootValue** corrects currency conversions and matches ground prices
  to the right stack or unique more reliably, including unidentified items
  and uniques that share a base. The option to hide prices on hover now
  works on unpriced items too.
- **Radar** can locate markers that only have position data. Saving settings
  or closing GameHelper now preserves external updates to the POI file
  unless you edited the list in Radar.

### Contributors

Thanks to [@YokkenUA](https://github.com/YokkenUA) and
[@IemN02](https://github.com/IemN02) for the 1.0.1 offset changes.

Thanks also to [@IemN02](https://github.com/IemN02) for expanding LootValue's
currency and unique pricing, improving ground label matching and adding
stash tab totals and compact prices in [#23](https://github.com/Gordin/GameHelper2/pull/23).

## [3.0.11] - 2026-12-21

### Added

- **PoBCompare** shows how equipping an identified item would change your
  stats. Hover over gear in your inventory or stash to see Path of Building 2
  comparisons beside the game tooltip, including both weapon slots and a
  third ring when unlocked. Adjust the tooltip size and delay in settings.
- **Live sync** updates a background copy of your imported PoB build with
  your level, equipment, shared weapons, active weapon set, skills, supports,
  persistent buffs, passives, ascendancy, jewels and campaign progress.
  The resistance penalty follows progression even in town or a hideout.
  Your saved build and open PoB window stay unchanged.
- Expand **Stat check** in PoBCompare settings to compare attributes,
  defences, resources and resistances with the game. PoB's configured combat
  conditions can cause differences. You can also export the synced build
  to a separate `Live.xml` file.
- **Radar** adds a **POI paths** window. Click a destination to show or hide
  its path. Radar remembers reached destinations and manual choices for each
  map instance across restarts for two hours after you leave.
- **Radar** now marks The Fair Marylene in Oriath Harbour.

### PoBCompare setup

1. Import your character in PoB2, choose your main skill and Full DPS
   groups, review Configuration and save. You can then close PoB2.
2. Enable PoBCompare. It remembers the detected folder and defaults to your
   most recently saved build. For a portable copy, open PoB2 and click
   **Find PoB**, or enter the folder manually. Installed and portable copies
   need internet access on first use to fetch verified helper files from
   the matching PoB2 release on GitHub.
3. Focus the game on the imported character. Some catalysts and granted
   skills require hovering the item with English tooltips. Minion counts,
   weapon-specific passives and special jewels still need more in-game testing.

### Fixed

- **Radar** retries map generation after area loading so the map no longer
  stays blank when terrain data arrives late. The Hideaway marker now lines
  up with the exit in Oriath Harbour.
- Fixed exceptions and runaway recursion when the game rebuilds UI panels
  and a cached parent disappears or points back to another element in the chain.

## [3.0.10] - 2026-12-19

### Added

- **Radar** shows Map Content below the game's panel. Hover over an Azmeri
  Spirit to see its type or an Essence encounter to see its rewards when
  available. The panel also tracks Abysses, Breaches, Breach Strongholds,
  Rituals and Runestones. Adjust icon size and position in Radar settings.
- **Radar** can preview Supply Chests, Abyss pits and Breaches before you
  get close. It marks individual Abyss pits and routes to the nearest open
  one. For Breach Strongholds, the marker stays at the center while the
  path leads to a reachable section of the ring.
- **Conquerors** shows where to move troops already in the wrong slot.
  A green border marks correctly placed stacks. Troops in the suggested
  army now show their power estimates even before you move them.

### Fixed

- **Radar** hides opened Supply Chests and closed Abyss pits. Breach
  previews recognize more terrain layouts. The panel can show multiple
  Breaches based on area stats before Radar has located each one.
- Fixed a loaded-file lookup that could miss map content after restarting
  GameHelper or re-entering an area.

### For plugin devs

- Read area stat IDs and values with `AreaInstance.ReadAreaStats()`.
  Use `LoadedFiles.ScannedAreaHash` to check whether the current area's
  preload scan has finished.

## [3.0.9] - 2026-12-19

### Added

- **Settings → Plugins** can install and update third-party plugins from a
  GitHub repository URL. Check manually or once a day at startup. Each install
  or update asks for confirmation. Bundled plugins still ship with GameHelper.
- **Reload all plugins** picks up new DLLs without restarting GameHelper.
  Open the plugins folder or log from the same screen. Failed operations
  appear together in a popup with the reason for each failure.
- Updates verify the downloaded ZIP, preserve `config/` and replace other
  plugin files. GameHelper keeps the previous installation for recovery
  and attempts to restore it if the new plugin fails to load or start.
- **GH version** shows a matching build in green, a different build in
  yellow and missing information in red. A different build alone is a
  warning. The plugin's declared GameHelper range determines compatibility.
- Debug builds in a GameHelper checkout can add plugin repositories to the
  solution, discover existing Git projects, fetch updates and fast-forward
  with **Pull**. Rebuild the solution and reload after pulling.

Thanks to [yokkenUA](https://github.com/yokkenUA) for the plugin loader,
lifecycle helpers, GitHub updater interface and packaging approach adapted
from [their GameHelper2 fork](https://github.com/yokkenUA/GameHelper2).

### Fixed

- **Atlas2** Ritual hover previews and the planner now use the same selectable
  starting nodes. Atlas2 recognizes Deadly and Pinnacle bosses, batches node
  reads and reuses unchanged labels and routes. Thanks to
  [yokkenUA](https://github.com/yokkenUA) for the Ritual fix, boss tier data
  and incremental refresh approach in [Atlas](https://github.com/yokkenUA/Atlas).
- **Conquerors** detects battles in Act 3 and on reordered mission panels.
  Planning, power totals and card labels now reserve Back 2 for Menacing
  Ritual Site and its endgame variant, keeping Back 3 for other missions.
- Refreshed area names, area tags, monster categories and game stats for
  **PoE2 1.0.0c**.

### For plugin devs

- [Create a plugin](README.md#developing-a-plugin) with `tools/New-Plugin.ps1`.
  The shared build generates and validates `plugin.json` and the ZIP.
  Use `tools/Publish-Plugin.ps1` to preview, draft or publish a GitHub release.
- Set the plugin version in the project file. The release tag, manifest and
  DLL must agree. `1.2` and `1.2.0` are equivalent. GameHelper bounds are
  inclusive. Omit the maximum for an open range or use a numeric version.
  Wildcards are unsupported.
- Use `StartCoroutine`, `DisableToken` and `Logger` for work tied to a plugin's
  lifetime. Resolve assets relative to `DllDirectory` and keep settings under
  `config/`.

## [3.0.8] - 2026-12-17

### Fixed

- Restored **Atlas2** graph connections and route drawing for **PoE2 1.0.0c**.
- Updated **Atlas2** Ritual predictions to read the current candidate table,
  line ID, and both pending and committed nodes.
- Fixed an empty path list in the **Atlas2** Head of the King planner by
  restoring access to Ritual stats.
- Updated **LootValue** to find the Ritual reward grid in its new UI location.

## [3.0.7] - 2026-12-16

### Fixed

- Restored **Atlas2** graph connections and routes for **PoE2 1.0.0b**.
  Thanks to [jason11040](https://github.com/Gordin/GameHelper2/pull/14)
  for the connections fix and graph styling changes.
- Updated **Atlas2** Ritual candidate lookup for the new Atlas layout.

### Added

- **Atlas2** now lets you adjust graph line thickness and set separate
  outline colors, opacity and widths for graph lines and paths. Both line
  thicknesses default to 5. Outlines start disabled and default to 1 px
  per side, white for paths and black for graph lines.
- **Radar** now marks the Artificer's Orb pillar as a point of interest.
- **PickupHelper** picks up Prospero's Coin by default. You can turn this
  off under **Assassin coins** in the category list.
- **Conquerors** now credits Arsenic's OriathHub plugin in its About section.

## [3.0.6] - 2026-12-15

### Added

- Enable **Conquerors** in the plugin list to plan battles on the world map.
  Select or hover a mission to see the enemy lineup and a suggested army.
  **Lock enemy** keeps that matchup while you browse other missions.
- Open your army to include reserve troops. Gold labels show where each
  recommended stack belongs. Green borders confirm correct placements.
- Reserve cards and correctly placed troops show estimated effective power
  above the stack's gray base power. Green means higher, red means lower,
  and white means equal. Estimates account for placement, resistances,
  troop abilities and bonuses to allies.
- The planner accounts for 2×2, 2×3 and 2×4 formations. It reserves Back 3
  for missions flagged as sieges, based on the layout in Arid Reservoir.

### For plugin devs

- `WorldMapContainer` and `GetPanelAt` on `ImportantUiElements` expose the
  shared world map and let plugins resolve additional panels.
  `Core.Process.TryRead<T>` reads fixed-size records through GameHelper.

## [3.0.5] - 2026-12-14

### Added

- PlayerBuffBar can now show skill cooldowns alongside buffs and totems.
  Each skill shows its available uses, maximum uses and time until the next
  charge returns. A red border means no uses remain.
- Choose skills under **Buff bars → Skill cooldowns**. The list opens by
  default and updates as you change equipment or skills. Each bar remembers
  its selections. Shroud starts on the first enabled bar.
- The selector uses English in-game names and 851 bundled icons. Skills that
  share an internal effect, such as Freezing Trap and Shrapnel Trap, can be
  tracked independently.

### For plugin devs

- `Actor.CooldownSkillRows` lists distinct ActiveSkills rows.
  `Actor.TryGetSkillCooldown` reports available uses, maximum uses and the
  next recharge time at the current recovery rate.

## [3.0.4] - 2026-12-13

### Fixed

- GameHelper recognizes both the expanded and minimized Escape menu in PoE 2
  1.0 when using a keyboard and mouse. AutoHotKeyTrigger stops sending keys
  while paused, preventing repeated Escape presses when health stays low.
- Radar marks nearby terrain POIs as reached on area entry, even before you
  open the map. It measures distance to the nearest point on the tile, so it
  no longer draws a route back to an entrance you're standing beside.

### Changed

- AutoHotKeyTrigger continues evaluating condition previews while paused.
  The “(Game paused)” label is green for true and red for false.

### For plugin devs

- `Core.States.GameCurrentState` reports `EscapeState` for both pause menu
  layouts. Plugins can also check `Core.States.InGameStateObject.GameUi.IsPauseMenuOpen`.

## [3.0.3] - 2026-12-12

### Added

- Radar's default POIs now cover 20 encounters across Acts 1–4, including
  Werewolf Arena and Entombed Acolyte. The Colossus of Corruption shares
  the Corruption Altar marker.
- Nine of these encounters use entities or minimap icons for labels and
  routes. They appear once Radar locates the object in the area. In-game
  verification is still pending for most of the new markers, especially
  Parasite's Lair and Bloated Whale Carcass.

### Changed

- Radar's icon picker now uses the PoE2 1.0.0 minimap sheet, with 197
  additional occupied icon slots. Existing selections keep their coordinates.
- Performance Stats is off by default. Saved preferences are preserved.

### Fixed

- Radar now uses the Supplies Chest icon at column 5, row 85 by default.
- OffsetHelper now checks all tracked UI roots in its layout sweep.
  Previously it skipped panels after the first six resolved roots.

### For plugin devs

- Added `Core.States.InGameStateObject.GameUi.GenericItemContainer` for the
  mouse and keyboard UI. Its address is zero in controller mode.
- Added a [Radar icon exporter](GameHelper/Data/README.md#radar-minimap-icons)
  that converts the installed game's minimap texture to PNG.

## [3.0.2] - 2026-12-12

### Added

- Atlas2 now labels player hideout rewards and draws routes to them.
- Radar adds 93 landmarks across Acts 5 and 6. These were identified from
  game files and still need in-game verification.
- Added 30 Atlas map IDs and three castle biomes to the Atlas defaults.

### Fixed

- Refreshed monster categories, area names, stat IDs and animation IDs for
  PoE2 1.0.0. If your filters or trigger rules use numeric stat or animation
  IDs, check them against the new values before relying on them.

### For plugin devs

- The core Atlas node API now exposes player hideout reward data.
- Rebuild plugins that use `GameStats` or `Animation` constants. The compiler
  embeds their numeric values in plugin DLLs.
- Added an [offline exporter and patch guide](GameHelper/Data/README.md)
  for refreshing game data from a local PoE2 installation.

## [3.0.1] - 2026-12-12

### Added

- Radar marks unopened Conquerors supplies chests and shows paths to them.
  The markers and paths disappear when you open the chests. Customize them
  under Supplies in Radar settings.

### Fixed

- Fixed area change detection and reads for actor animations, deployed
  entities, model paths, and the Trial of the Sekhemas map panel in PoE2 1.0.0.
- Updated Atlas map content and badge detection, including Delirious maps.
- Updated Atlas2's Ritual modifier data and fixed how it reads Rite paths,
  additional maps, and the chance for a second modifier.

### Changed

- GameHelper now uses SkiaSharp for icons and Radar map textures. This
  removes the vulnerable ImageSharp dependency and the Six Labors license
  requirement for Release builds.

## [3.0.0] - 2026-12-11

**Tested plugins on PoE2 1.0.0:** Only Radar, Atlas2, AutoHotKeyTrigger, and HealthBars have been tested.

### Changed

- Updated GameHelper for Path of Exile 2 1.0.0, including area and terrain
  data, entity components, actor skills and cooldowns, UI labels, and Atlas UI paths.
- Radar now reads the zoom used by the game to draw the overlay map. The map
  aligns at the default Large Map Fix value of 1.
- LootValue now defaults to Conquerors of Wraeclast and respects poe.ninja
  rate limits when refreshing prices.
- OffsetHelper checks the record sizes for area stats, graph regions, and
  environments. The static-address scanner has a fallback for GameCullSize.

### Fixed

- Atlas2 can trace routes between map nodes again using the updated Atlas
  connection data from core.
- Core now tracks the Gemcutting and Support Gemcutting panels through stable
  pointers. OffsetHelper recognizes when chat has focus.

## [2.9.0] - 2026-11-14

### Changed

- **Path of Exile 2 0.5.5g support.** Updated the area-change signature and
  area-instance, world-area, and Atlas node layouts for the current patch.
- **OffsetHelper coverage.** Added Atlas node probes and typed vector checks
  for area content tags, map modifiers, and Atlas content and badges.

### Fixed

- **Loaded area files.** Updated loading-state fields, file entry size, and
  area-change counters used by CurrentAreaLoadedFiles.
- **Atlas discovery.** Corrected the world-map child path so Atlas2 can find
  the Atlas panel and populate its node cache.
- **Atlas2 ritual rewards.** Corrected the ritual seed and Atlas-stat pointer,
  refreshed predictions when stats change, and suppressed predictions when
  stat reads fail. Corrected the two-Perfect-Augmentation reward label.
- **Atlas2 ritual routes.** Added missing tower classifications for Mesa,
  Bluff, Alpine Ridge, and Sinking Spire so they cannot appear in ritual routes.

## [2.8.0] - 2026-09-15

### Added

- **PlayerBuffBar totem counters.** Buff bars can now show the player's living
  deployed totems, grouped by totem type with optional automatically downloaded
  wiki icons.
- **For plugin devs: deployed-entity records.** `Actor` now exposes deployed
  entity records, including ownership and source-skill identifiers.

### Changed

- **Atlas2 Head of the King planner.** Start maps now come from the game's live,
  dynamically generated selectable set for both the introductory quest and
  repeat Rites. Reward routes are ranked with editable Forbidden Rites economy
  defaults, while non-item utility rewards remain neutral.

### Fixed

- **Atlas2 Rite of the Nameless prediction.** Removed a stale special-map field
  check that excluded valid maps, accepted selectable-start sets larger than 64
  nodes, and corrected the Greater Exalted Orb reward quantity.
- **Trial of the Sekhemas terrain.** Raised the guarded terrain-size ceiling for
  legitimate large Trial layouts while retaining the exact tile-vector shape
  validation used to reject invalid memory data.

## [2.7.5] - 2026-09-11

### Fixed

- **Controller-mode map detection.** Updated the controller map-parent offset
  after the game layout changed, restoring map access when using a controller.
- **LootValue poe2scout requests.** Switched price requests to poe2scout's
  current API host and reject non-JSON responses so provider failures are
  detected cleanly instead of being treated as valid price data.

## [2.7.4] - 2026-09-07

### Fixed

- **LootValue price-provider failover.** Slow poe2scout and poe.ninja requests
  now time out without surfacing `TaskCanceledException` first-chance breaks.
  After two consecutive request failures, LootValue automatically switches to
  the other provider, preserves its saved preference, and reports the active
  fallback in settings. Provider requests use a short 10-second deadline so an
  outage cannot leave the plugin showing `Loading...` for roughly 90 seconds.
- **Gemcutting panel detection.** Skill and Support Gemcutting screens now count
  as large blocking panels using their conditionally visible `[53][3]` and
  `[54][3]` UI elements.
- **Radar minimap layer parity.** The minimap now draws the walkable-map
  outlines, terrain POIs, and POI paths already shown on the large map, with
  every layer clipped to the minimap bounds.

## [2.7.3] - 2026-09-05

### Changed

- **Forbidden Rites economy defaults.** LootValue, LootTracker, and
  RunecraftHelper now default to the current league and migrate saved untouched
  Runes of Aldur defaults once, while preserving later explicit selections.

## [2.7.2] - 2026-09-05

### Fixed

- **Radar in the Trial of the Sekhemas.** Legitimate large Trial terrain now
  passes core validation, restoring walkable-map outlines while retaining an
  exact tile-vector shape check against invalid offset data.
- **Atlas2 Ritual prediction.** Updated the 0.5.5 Ritual stat-table IDs, reward
  pool conditions, and shifted stats pointer chain used by the Head of the King
  planner.
- **Atlas2 font scaling.** Planner and map-label scaling no longer leaks into
  GameHelper windows rendered later in the frame.

## [2.7.1] - 2026-09-05

### Added

- **RitualWispAlert plugin.** Incorporated the former RitualHelper wisp-range
  visualization under its own focused name. It draws only the configurable
  Ritual wisp circle, imports existing RitualHelper circle settings, and leaves
  Ritual reward pricing in LootValue.

## [2.7.0] - 2026-09-05

### Added

- **PlayerBuffBar plugin.** Added configurable buff and resource bars with
  duration, stack-count, and skill-alias support.
- **OffsetHelper recovery tooling.** Added diagnostics and constrained
  semantic recovery for shifted static patterns, Area Instance fields, and UI
  panel chains to make patch-day failures easier to identify and repair.

### Changed

- **Updated for Path of Exile 2 patch 0.5.5.** Refreshed game-state,
  Area Instance, World Area, UI-element, map UI, Atlas-node, and related plugin
  offsets and signatures. Thanks to **YokkenUA** for finding and sharing many
  updated offsets used in this release.
- **Settings navigation redesigned.** Replaced tab navigation with a side menu,
  added a minimize control, and prevented plugin rendering over settings
  windows.
- **Unified item pricing.** LootValue now prices ground, stash, inventory, and
  Ritual reward, and Currency Exchange items, replacing the separate
  StashValueByZx0 and RitualHelper pricing implementations. Existing stash
  display settings are imported on first run.
- **RitualHelper retired.** The standalone plugin is no longer built or shipped;
  Ritual reward values now use LootValue's maintained item pipeline. Its separate
  Ritual wisp-range circle is not included in LootValue.
- **Atlas2 content and routing expanded.** Added current content mappings,
  persistent fog-node data, mist nodes, Ritual-line tools, and Uncharted Waters
  ship and leyline visualization.
- **Radar coverage expanded.** Improved area-change handling, map points of
  interest, hidden-monster presentation, and Abyss, Delirium, and Azmeri Spirit
  handling.

### Fixed

- **Patch 0.5.5 runtime recovery.** Fixed game-state attachment, area changes,
  entities, terrain, panel visibility, passive-tree detection, radar scaling,
  map transitions, and World Area details after the game layout changes.
- **Atlas2 after patch 0.5.5.** Restored map names, topology, completion and
  accessibility state, content and Delirious values, ship reads, and the
  refreshed content-token table.
- **LootValue after patch 0.5.5.** Restored stash and inventory item pointers
  and anchored ground-loot labels. Special and scrollable stash tabs are
  validated, cached, clipped, and throttled to avoid invalid reads and stalls.
- **LootValue data refresh.** Accepts current poe2scout response shapes,
  structured unique modifiers, and currency entries with missing metadata.
- **AutoHotKeyTrigger startup exception.** Empty dynamic-condition expressions
  remain uncompiled until a condition is entered.

## [2.6.0] - 2026-07-17

### Added

- **Atlas2 Ritual-line tools.** Ported the Ritual helpers from the legacy Atlas
  plugin, including deterministic Rite-mod predictions and a configurable
  **Head of the King** route planner with reward filtering and weights.
- **Atlas2 Uncharted Waters visualization.** Atlas2 can mark ships hidden in the
  fog and highlight the atlas nodes and leylines revealed by the ship under the
  cursor.
- **Monster categories (for plugin devs).** Entities now expose
  `Entity.MonsterCategory`, a flags value covering Humanoid, Beast, Undead,
  Construct, Demon, and Eldritch classifications. The mapping is loaded from an
  embedded table generated from the game's monster-variety data.
- **Plugin conflict declarations (for plugin devs).** Plugins can override
  `PCore.ConflictsWith` and `ConflictPriority` to declare mutually exclusive
  plugins and deterministic startup precedence. Enabling one automatically
  disables active conflicts after saving their settings and running cleanup.
- **More Atlas state exposed (for plugin devs).**
  `ImportantUiElements.AtlasOceanButtons` exposes Uncharted Waters region
  buttons, while persistent badge data keeps Atlas content available for
  fogged and off-screen nodes.
- **Atlas reverse-engineering credit.** Thanks to **yokkenUA** for documenting
  the Atlas offsets and behavior behind Ritual-line prediction, Uncharted
  Waters ships and leylines, mist nodes, and persistent fog-node content; those
  findings form the basis of the Atlas2 and core implementations in this release.

### Changed

- **Atlas2 content and routing expanded.** Ported the Expedition/Ritual Atlas
  helpers and added mappings for the current Atlas contents, including Breach,
  Expedition, Delirium, Ritual, Irradiated, Abyss, Vaal Beacons, Azmeri Spirits,
  Shrines, Strongboxes, Rogue Exiles, Grand Expedition, and other special nodes.
- **Atlas and Atlas2 are mutually exclusive.** The plugin manager now resolves
  their declared conflict instead of allowing both overlays to run together.
- **Confirmed compatible with game patch 0.5.4c.** Updated the Area Instance
  offsets for environments, server data/local player, awake and sleeping
  entities, and terrain metadata.

### Fixed

- **Atlas content in fog.** Map modifiers remain detectable when the game's
  badge UI children are culled for fogged or off-screen nodes.
- **AutoHotKeyTrigger startup exception.** The blank dynamic-condition editor no
  longer sends an empty expression to the parser; null or whitespace expressions
  remain uncompiled until the user enters a condition.
- **LootValue poe2scout refresh.** Accepts the current top-level array returned by
  poe2scout's leagues endpoint, while remaining compatible with the previous
  object-wrapped and string-wrapped response shapes. Currency entries with null
  item metadata and unique-item modifiers represented as structured objects are
  now parsed without aborting the category.

## [2.5.2] - 2026-07-11

### Added

- **Atlas2 content visualization.** Atlas nodes can display their detected content
  as in-game icons above the map name, while the detailed content text remains
  below it. Icon size is configurable, unknown values can be shown in a debug
  view, and a **Show Node Index (debug/RE)** option labels nodes by their Atlas
  child index. (Icons copied over from yokkenUA's Atlas plugin, thanks!)
- **Atlas2 unified map categories and pathing.** The old separate pathing and Map
  Groups editors are now one ordered, expandable category list. Each category
  controls pathing, maximum hops, node foreground/background colors, individual
  built-in targets, and additional user-entered map names. Built-in categories
  cover search, Atlas progression, league/boss targets, Expedition maps, Towers,
  good layouts, unique maps, and other special maps; custom categories can be
  added, reordered, renamed, and removed. Route colors are selected from the more
  colorful of the category's foreground/background colors.
- **Atlas2 route destination labels.** Paths now identify their destination and
  hop count on the first edge (for example `Secluded Temple (7)`). Routes sharing
  a first edge are grouped into a centered, non-overlapping label stack.
- **OffsetHelper patch-day tool.** Added Settings → Tools → **OffsetHelper (OH)**,
  which checks live struct-field offsets and static-address signature patterns to
  help diagnose game-patch breakage without first opening Ghidra.
- **Panel Finder Tool.** In **OffsetHelper (OH)** → UI Panel finder.
  Can be used to find the pointer chain to any panel by letting it detect visible
  panels, than opening tho panel you want, and detect it. Not remotely finished.
  Created by looking at screenshots from a similar tool in the OriathHub project.
- **Radar: Azmeri Spirit icons.** Added configurable radar icons for the known
  Wild, Vivid, Primal, Sacred, and Abyss spirit variants, including spirits whose
  entities would otherwise be discarded as useless.
- **PickupHelper: more built-in categories.** Added Soul Cores, Breach, the Trial of
  Sekhemas (shown as "Djinn Barya (Trial of Sekhemas)"), and the Trial of Chaos (shown
  as "Ultimatum (Chaos Trials)") as built-in item categories. These, plus Jewels, are
  now enabled by default (in addition to the existing Currency, Gems, Tablets, and
  Waystones).
- **Structured Atlas content APIs (for plugin devs).** `AtlasMapNode.Badges` and
  `AtlasMapNode.Effects` expose resolved `AtlasMapNodeBadge` /
  `AtlasMapNodeEffect` metadata alongside the existing raw badge IDs and content
  tokens. Known entries carry their detection ID, description, and optional icon
  basename through static `Known` lists.
- **Temple Console panel detection.** The Temple Console is now exposed as
  `ImportantUiElements.TempleConsole` and counts as a large panel, so overlays
  that hide for large UI panels no longer draw over it.

### Changed

- **Atlas content decoding expanded.** Added and corrected known mappings for
  Breach, Abyss, Ritual, Vaal Beacons, Grand Mirror, Delirium, bosses, and other
  Atlas badge/effect values. Deliriousness percentages are decoded from their
  packed token values, including values above 127%.
- **Atlas2 search and routing improvements.** Search matches map names and detected
  content, does not route while the query is empty, and content-specific borders
  and routes use the unified category colors. Expedition, Lineage, Citadel,
  Breach, unique, tower, and other targets can be enabled individually.

### Fixed

- **Co-op panel detection.** Left/right panel addresses are now resolved correctly
  in controller co-op mode.
- Fixed incorrect Atlas mappings where Abyss, Breach, Vaal Beacon, and Mirror of
  Delirium effects could be mislabeled.
- Fixed Deliriousness values at 128% and above being truncated (for example 200%
  being displayed as 72%).
- Fixed Atlas2 route-label stacks drifting or appearing far away when many routes
  shared an accessible starting node but took different first edges.
- Fixed Radar Azmeri Spirit path matching for the known variants.

## [2.5.1] - 2026-07-04

### Added

- **PickupHelper plugin.** A lightweight hover-to-pickup assistant: when the ground
  item under your cursor matches your filter, it left-clicks it in place. It never
  moves the cursor and never interacts with league mechanics (rituals, essences,
  altars, etc.). An item is picked up when it matches the whitelist **or** an enabled
  category **or** an enabled rarity:
  - **Categories** are derived from each item's metadata path and auto-discovered as
    you play. Currency, Gems, Tablets, and Waystones are enabled by default.
  - **Explicit whitelist** by base type, with a configurable hotkey to add whatever
    you are currently hovering.
  - **Rarity** toggles (Normal / Magic / Rare / Unique).
  - Optional **hold-a-key-to-pick-up** mode, a **max pickup distance**, a randomized
    **detection-to-click delay** (configurable min/max), click cooldowns, and a
    **block while a large panel is open** safety toggle.
  - A debug window shows the hovered item's name, path, category, rarity, distance,
    and whether it would be picked up.
  - Localized in all 11 supported languages. Uses only existing `Core.*` APIs — no
    core changes required.
- **`Stack` component now exposes stack caps (for plugin devs).** In addition to
  `Count`, the `Stack` component on stackable items now reports `MaxStack` (the
  normal stack cap for the backpack and normal stash tabs) and `MaxStackTab` (the
  currency stash tab stack cap).

## [2.5.0] - 2026-07-03

### Added

- **Multi-language overlay UI.** Overlay text is now translated through keyed JSON
  resources, with a **UI Language** selector in the Settings → General tab.
  Supported languages: English, French, German, Spanish (Spain), Japanese, Korean,
  Portuguese (Brazil), Russian, Thai, Simplified Chinese, and Traditional Chinese.
  Missing keys fall back to English. The core UI and the bundled plugins are
  localized; each plugin owns its translations under
  `Plugins/<Name>/Localization/<lang>.json`.

  **For plugin devs:**
  - `GameHelper.Localization.OverlayLocalization` — static helpers for core/overlay
    text: `T(key, fallback)`, `F(key, fallback, args)`, `Label(key, fallback, id)`,
    `Title(key, fallback, id)`, plus `CurrentLanguage` and `SupportedLanguages`.
  - `PCore<TSettings>.PluginText` (a `PluginLocalization`) — loads your plugin's own
    `Localization/*.json` and exposes the same `T`/`F`/`Label`/`Title` API. Override
    `GetDescription()` (defaults to the `plugin.description` key) to show a localized
    one-liner in the plugin manager.
  - `Plugins/Directory.Build.targets` auto-copies each plugin's `Localization/*.json`
    into the deployed plugin folder — no per-plugin `.csproj` change required.
- **Plugin manager description column.** The plugin list now shows a short,
  localized description for each plugin next to its enable toggle.
- **Atlas Skills panel is now a "large panel".** Radar and Health Bars hide while
  the Atlas skill tree is open, matching the other large panels.

### Changed

- **Confirmed compatible with game patch 0.5.4b** — no offset or signature
  changes were required; the version shown in the About section is now `0.5.4b`.
- **Renamed the `Atlas` plugin to `Atlas2`.**
- **Removed the legacy German/English-only translation shim**
  (`OverlayLocalization.L(english, german)` / `IsGerman`) in favor of the keyed
  multi-language system above. Plugins that used it (MapKillCounter, PlayerBuffBar)
  were migrated, and their German text is preserved as `de-DE.json` resources.

### Fixed

- Reduced memory read-failure log spam.
- The debugger no longer breaks on a first-chance `NullReferenceException` in
  `GameProcess.Pid` on every startup (now a null check instead of throw/catch).

## [2.4.2] - 2026-06-26

### Added

- **Radar:** Expedition explosive/remnant post icons.
- **Mouse-over entity in game state.** The entity currently under the cursor is
  now tracked and reset cleanly when nothing is hovered.

  **For plugin devs** — `GameHelper.RemoteObjects.States.InGameState.MouseOverEntity`
  (an `Entity`, reachable as `Core.States.InGameStateObject.MouseOverEntity`).
  Use it to act on whatever the player is hovering (tooltip, highlight, price
  lookup, etc.). It follows the host→sub→entity pointer chain each frame; when
  nothing is hovered its `Address` is `IntPtr.Zero` and `IsValid` is `false`, so
  always gate on `IsValid` before reading `Path`/`Id`.

## [2.4.1] - 2026-06-25

### Added

- **LootValue plugin.** Reads ground/inventory item identity from memory and
  prices it against poe.ninja / poe2scout — no clipboard copy required.
- **Item identity components for plugins.** Two new entity components were added
  to support price lookups and item identification.

  **For plugin devs:**
  - `GameHelper.RemoteObjects.Components.Base` — present on item entities. Exposes
    `BaseItemName` (localized display name, e.g. "Greater Orb of Augmentation")
    and `InternalName` (locale-independent BaseItemTypes id, e.g.
    `CurrencyAddModToMagic2`). Use `BaseItemName` as a price key for non-uniques
    and `InternalName` as a stable cross-language/patch key. Reading these means
    you no longer need the user to copy an item to the clipboard to learn its name.
  - `GameHelper.RemoteObjects.Components.RenderItem` — present on item entities.
    Exposes `ResourcePath`, the full 2D inventory art (.dds) path. The basename is
    a stable, unambiguous identity for uniques (each has its own icon) and matches
    poe.ninja / poe2scout's `IconUrl` basename, so it works as a unique price key
    without reading the item's name. Currency tiers share one art — prefer `Base`
    for non-uniques.
- **Universal font in core.** DejaVuSans + GNU Unifont are bundled and applied
  app-wide so non-Latin glyphs (item/affix names, etc.) render correctly.

  **For plugin devs** — `GameHelper.Utils.UniversalFont` (`ApplyFromSettings()`,
  `ApplyConfigured()`). The core applies this for you; you generally just get
  correct glyph coverage in your `DrawUI` for free.
- **Chat-active detection via UI flag.** Whether the chat box is focused is now
  read from a UI element flag instead of inferred from background color
  (more reliable).

  **For plugin devs** — `GameHelper.RemoteObjects.UiElement.ChatParentUiElement.IsChatActive`
  (a `bool`). Check it before sending input or reacting to key presses so you
  don't act while the user is typing in chat.
- **More Atlas/map data exposed** (`ImportantUiElements`) and partial parsing of
  in-map content info, used by the Atlas plugin.
- **Radar:** Rituals, Breaches, Abyss, Sacred Water, Research Strongboxes,
  Runestone encounters and adjustable Runestone socket-count display; Breach
  Strongholds and Hive Fortresses are now identified.
- **HealthBars:** Ward and Life are now combined into a single bar.
- `pull-external-plugins.bat` to `git pull` all plugin repos cloned into `Plugins`.
- **Memory read-failure diagnostic tool** for troubleshooting offset/read issues.

### Changed

- Updated offsets and signature patterns for game patch **0.5.4**.
- Radar no longer recalculates paths that have already been reached, and hides
  them once reached.
- Discord invite URL updated to the new server.

### Fixed

- App locking up completely after the earlier memory-read hardening.
- Many memory-read exceptions are now caught instead of crashing reads.
- Bad pointers used when parsing Atlas nodes.
- Disabled plugins' settings being overwritten on close.
- Co-op (multiplayer) read fix.

[2.7.0]: https://github.com/Gordin/GameHelper2/compare/v2.6.0...v2.7.0
[2.6.0]: https://github.com/Gordin/GameHelper2/compare/v2.5.2...v2.6.0
[2.5.2]: https://github.com/Gordin/GameHelper2/compare/2.5.1...2.5.2
[2.5.1]: https://github.com/Gordin/GameHelper2/compare/2.5.0...2.5.1
[2.5.0]: https://github.com/Gordin/GameHelper2/compare/2.4.2...2.5.0
[2.4.2]: https://github.com/Gordin/GameHelper2/compare/2.4.1...2.4.2
[2.4.1]: https://github.com/Gordin/GameHelper2/compare/v2.4.0...2.4.1
