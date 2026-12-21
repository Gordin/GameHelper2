# PoBCompare

Hover identified equipment with the inventory or stash open. The comparison appears beside the game tooltip after 150 ms by default. The hovered tile provides an item pointer. PoBCompare reads the item's rarity, base, quality, sockets, runes and modifier rolls from the game and sends them to the same converter used for equipment sync. It does not simulate input or change the clipboard.

## Setup

1. Use a Windows x64 [Path of Building for PoE2 source checkout](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) with the bundled runtime. The checkout needs both `src/HeadlessWrapper.lua` and `runtime/lua51.dll`. Only use a trusted checkout because the worker executes its Lua code.
2. In PoB, import your character, select the main skill, configure the skills included in Full DPS and save the build. PoB can then be closed.
3. Enable PoBCompare in GameHelper. The settings show the selected file, level and skill. The plugin checks the running development copy of PoB, then `~/code/PathOfBuilding-PoE2` and `~/PathOfBuilding-PoE2`. It selects the newest XML under `src/Builds`, including subfolders.
4. To pin a character or use a custom location, enter the checkout root and/or XML file path and click **Reload build**. The plugin checks for saves every 2.5 seconds and resets the cache on change.

## Live sync

Live sync is on by default. It requires a PoB build imported from the active character. The plugin checks the character name against PoB's saved import identifier. If the identifier is missing or different, comparisons use the saved build and the settings show that sync is paused.

While PoE2 has focus, the plugin samples equipment, skills, passive allocations and socketed jewels every 500 ms. Two matching reads are required for changes. A new item normally takes about a second to appear. Changes to an item in place can take several seconds. The plugin also updates character level. Gear includes the first two weapon sets, armour, jewellery, belt, two flasks, up to six charms and both Prospero's Coins. PoB retains the saved settings for temporary flask and charm effects, encounter conditions, main skill and Full DPS selection.

The plugin resolves shared weapons from the game's inventory links, so a locked hand appears in both sets. PoB represents these as separate slot assignments. The worker selects the current weapon set and reads per-set assignments for socketed skills. Persistent non-minion buffs such as Herald of Ash use the game's activation flags. Minion counts and temporary combat effects still use the saved configuration. PoB can use a different set for a main skill restricted to particular weapons. Settings show both values. The resistance penalty follows the highest campaign waypoint unlocked on the character. Acts 1 through 6 use 0%, -10%, -20%, -30%, -40% and -50% respectively. The endgame town waypoint sets -60%. Visiting earlier areas, towns or hideouts does not change it. Until a waypoint snapshot matches the character's visited count, the worker keeps its last confirmed penalty or the saved value. Broken Boss Faces comes from the player's stats. The other permanent node rewards come from the passive tree.

The passive tree can stay closed. PoBCompare reads the allocated nodes, selected attributes and quest rewards from the character. It tracks refunds and changes to existing choices, even if the node count stays the same. PoB adds its own class and ascendancy starting nodes, so exported totals can differ from the live count. Keep the saved class, ascendancy and tree version current. An unknown node or missing choice leaves the previous tree in use. Weapon-specific passive node assignments have been tested with simulated inputs only.

The plugin reads passive jewels directly from the character's inventory. PoB maps each inventory position to its passive socket using the same table as character import. Two matching empty reads clear a socket. An unreadable jewel or an unknown modifier leaves its previous value in place. Special unique jewel properties such as radius and timeless effects may require a tooltip or a fresh import.

Changes stay in the background process. They do not update a running PoB window or the source build. To inspect the result in PoB, turn on the optional XML export and open the generated file under the running GameHelper's `Plugins/PoBCompare/config/Live.xml`. Save edits to a different file because sync replaces this copy. Turning off sync reloads the baseline.

The settings show readable gear slots (including empty slots), skill groups, socketed supports, passive nodes read, allocations applied by PoB, readable versus occupied jewel sockets, the number of jewels in PoB and the last sync result. An unsupported modifier or incomplete read may leave a slot at its previous value. New gear can lack exact base defence rolls, catalysts, enchants or granted skill levels. PoB only applies modifiers its parser understands. Save a fresh import in PoB to refresh the baseline.

## Interpretation

PoB calculates each valid slot using the current headless build. Hovering equipped gear can still show a change for the *other* ring or weapon slot. The result depends on PoB's support for the item and modifiers. Unsaved edits in the desktop PoB window are invisible to the worker.

The game UI identifies the hovered tile and supplies the rectangle for placement. Identified unique names and modifier rolls come from item data. For properties that PoB cannot map directly, PoBCompare falls back to English title and modifier text. This fallback may miss hidden effects, advanced descriptions or rune attribution. Neither path uses game colors to determine rarity or identify modifiers. The comparison panel still uses PoB's own output colors to display gains and losses.

A game patch can change the tile and tooltip pointers in HoverReader or component layouts in GearReader. Items without a readable entity or complete data can be skipped.

## Development

Build the whole solution with `dotnet build GameOverlay.sln -c Release`. The plugin stages a separate x64 .NET worker under its Worker directory. Each worker loads one XML file and accepts one JSON-encoded string (serialized item snapshot or PoB item text) for a comparison or an object containing gear, skills, passives, jewels, campaign, level and export for synchronization per line on stdin. Stdout carries JSON responses and stderr carries PoB diagnostics. It uses PoB's own item tooltip code and suppresses writes to the checkout.

To check the worker independently, run its executable from the checkout's src directory with the runtime directory on PATH and an absolute build path as its argument. Check the initial build response, then send a copied item encoded as a JSON string. A second request with the same item should return the same comparison. A malformed item should return an error without terminating the worker.

For a jewel update, send `{"jewels":{"45":null},"export":true}` to clear the socket at zero-based inventory position 45 in the worker. A string value contains the serialized item snapshot or PoB item text. Omit a position to keep its current item. The response includes `jewelCount` and any `jewelWarning`. Check the active spec's socket references in the exported XML because the item list also retains imported items for other loadouts.
