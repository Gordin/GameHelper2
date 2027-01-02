# PoBCompare

Hover identified equipment with the inventory or stash open. The comparison appears beside the game tooltip after 150 ms by default. The hovered tile provides an item pointer. PoBCompare reads the item's rarity, base, quality, sockets, runes and modifier rolls from the game and sends them to the same converter used for equipment sync. It does not simulate input or change the clipboard.

Hover a node on the character passive tree to see the effect of allocating it. When PoB finds a path of several points, the second section shows the total change and the average per point. For an allocated node, the comparison previews a refund and includes dependent nodes in a separate section when applicable. The preview uses PoB's tree and configuration and leaves your allocations unchanged. Turn off **Compare hovered passive tree nodes** to keep only equipment comparisons.

## Setup

1. Use a trusted Windows x64 PoB2 installation, extracted portable release or [source checkout](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2). Save your imported character with the desired main skill and Full DPS settings. PoB can then be closed.
2. Enable PoBCompare. On the first search, the plugin checks running PoB2 executables, then `%APPDATA%/Path of Building Community (PoE2)`. Settings show the detected folder and manifest version. The plugin saves that folder even if no build is available. To switch copies, open the desired copy and click **Find PoB**, or enter the folder containing `Launch.lua` (the repository root for source checkouts) and click **Use folder**. A failed search or invalid folder leaves the saved path unchanged. **Reload build** reuses the saved folder.
3. Enter a saved XML path to pin a character. Otherwise the most recently modified XML is selected recursively under Documents/Path of Building (PoE2)/Builds for an installed copy, Builds in a portable folder, or src/Builds in a checkout. The plugin checks for save changes every 2.5 seconds.

### Release helpers

The first use of an installed or portable release requires internet access. PoBCompare reads the version from `manifest.xml` and downloads `src/HeadlessWrapper.lua`, `src/_SimpleGraphic.def.lua` and `LICENSE.md` from the official GitHub tag for that exact version. It stores them in `Plugins/PoBCompare/cache/<version>/`. The plugin does not change the installation. Source checkouts use their own helpers without any downloads.

Files are checked against SHA-256 hashes reviewed for PoB2 v0.27.0 before caching. The worker verifies the Lua bytes again before execution. A valid cache works offline. If a release changes the helpers or license, verification fails until the pins are reviewed. The plugin never substitutes another release or runs development-branch downloads. Use a trusted source checkout if a matching release is unavailable.

While a release is in use, the plugin checks GitHub for upstream helper changes once every 24 hours and reports changes in settings. The check is informational. Failed checks leave the working cache in place and retry in an hour. A change to the installed manifest triggers release matching again.

## Live sync

Live sync is on by default. It requires a PoB build imported from the active character. The plugin checks the character name against PoB's saved import identifier. If the identifier is missing or different, comparisons use the saved build and the settings show that sync is paused.

While PoE2 has focus, the plugin samples equipment, skills, passive allocations and socketed jewels every 500 ms. Two matching reads are required for changes. A new item normally takes about a second to appear. Changes to an item in place can take several seconds. The plugin also updates character level. Gear includes the first two weapon sets, armour, amulet, up to three rings, belt, two flasks, up to six charms and both Prospero's Coins. The third ring is optional. PoB only counts it and offers a third comparison when the passive tree unlocks that slot. PoB retains the saved settings for temporary flask and charm effects, encounter conditions, main skill and Full DPS selection.

The plugin resolves shared weapons from the game's inventory links, so a locked hand appears in both sets. PoB represents these as separate slot assignments. The worker selects the current weapon set and reads per-set assignments for socketed skills. Persistent non-minion buffs such as Herald of Ash use the game's activation flags. For persistent minion gems, the worker uses the requested count for the calculated weapon set when available. This is experimental. Spectre and companion selection and temporary combat effects still use the saved configuration. After gear or tree changes, PoB regenerates granted skills and the worker matches their supports again. Ambiguous grants are skipped. PoB can use a different set for a main skill restricted to particular weapons. Settings show both values. The resistance penalty follows the highest campaign waypoint unlocked on the character. Acts 1 through 6 use 0%, -10%, -20%, -30%, -40% and -50% respectively. The endgame town waypoint sets -60%. Visiting earlier areas, towns or hideouts does not change it. Until a waypoint snapshot matches the character's visited count, the worker keeps its last confirmed penalty or the saved value. Broken Boss Faces comes from the player's stats. The other permanent node rewards come from the passive tree.

The passive tree can stay closed. PoBCompare reads the allocated nodes, selected attributes and quest rewards from the character. It tracks refunds and changes to existing choices, even if the node count stays the same. PoB adds its own class and ascendancy starting nodes, so exported totals can differ from the live count. Keep the saved base class and tree version current. Unambiguous ascendancy nodes can change the primary ascendancy within that class. Without identifying nodes, the current selection is preserved. An unknown node or missing choice leaves the previous tree in use. Weapon-specific passive node assignments have been tested with simulated inputs only.

The plugin reads passive jewels directly from the character's inventory. PoB maps each inventory position to its passive socket using the same table as character import. Two matching empty reads clear a socket. An unreadable jewel or an unknown modifier leaves its previous value in place. The worker reads radius modifiers, Controlled Metamorphosis ring sizes and the seed and conqueror for Heroic Tragedy and Undying Hate. Unknown variants may require a tooltip or a fresh import.

Changes stay in the background process. They do not update a running PoB window or the source build. To inspect the result in PoB, turn on the optional XML export and open the generated file under the running GameHelper's `Plugins/PoBCompare/config/Live.xml`. Save edits to a different file because sync replaces this copy. Turning off sync reloads the baseline.

The settings show readable gear slots (including empty slots), skill groups, socketed supports, passive nodes read, allocations applied by PoB, readable versus occupied jewel sockets, the number of jewels in PoB and the last sync result. An unsupported modifier or incomplete read may leave a slot at its previous value. Armour uses the game's base defences when available. Known enchants, corruption modifiers and desecrated modifiers are translated with PoB data. Hover catalyst jewellery and items with display-only grants to supply missing properties from the English tooltip. Unchanged imported items can retain their original metadata. PoB only applies modifiers its parser understands. Save a fresh import in PoB to refresh the baseline.

## Automatic stat check

With live sync enabled, expand **Stat check** in PoBCompare settings to compare your character with the synced PoB build. The check runs every half second while the section is open and PoE2 has focus. Collapsing the section or leaving the settings page stops validation. Live sync continues independently. The check waits for the latest sync to finish and pauses when the main skill calculation uses a different weapon set.

The table compares maximum life, mana and energy shield, total and unreserved Spirit, attributes, armour, evasion and uncapped resistances. The last column subtracts the game value from PoB's value. Resistance differences are in percentage points. Missing values appear as a dash and are excluded from the match count. The game can omit stats that are zero.

For elemental resistances the game column removes the current area penalty and applies PoB's progression penalty. This adjustment is approximate for builds that scale or override resistance. Chaos resistance is unchanged. Check differences while standing still without temporary buffs and review PoB's Configuration. The check never changes your build or the item comparisons.

## Power finder

Open the character passive tree to rank unallocated passives for one stat. The worker allocates each node together with its cheapest path in a preview and sorts by gain per point. Ascendancy nodes, jewel sockets and attribute nodes are not targets, but attribute nodes on the way count towards the points. Small passives are optional. Click a row to mark its path.

The ranking runs in slices of about 0.1 seconds, only while the tree is open. Hovers and live updates go first. A change to the build starts a new ranking and keeps the last list visible until it finishes. Without a skill marked Include in Full DPS, Full DPS falls back to Combined DPS.

The panel stays open while you click into it, and the game gets the focus back after each click. Markers come from the live tree elements. If the hovered node is not where its element claims to be, the markers are hidden and the list remains. The finder never allocates passives. Each row is calculated on its own, so gains of several rows cannot be added up.

PoB cannot read passives such as Viridi's Will, which add extra damage to skills that have consumed a Frenzy Charge. The worker counts them for skills that consume charges and assumes that a Frenzy Charge was available.

## Timeless Jewels

The second tab of the power finder searches every number of Heroic Tragedy or Undying Hate for your jewel sockets, including sockets and passives you do not have yet. Set how many points it may spend, or 0 to keep your tree. Each row shows the change compared with the jewel you have now, the numbers that give this result and the new notables. Enter the number of a jewel you found to see only that one.

By default the table lists every notable in range on its own: its value with its own stats, its value with the best number, the change, the points to reach it and the change per point. One jewel has one number for all passives, so several rows cannot be added up. Numbers that give exactly the shown result are listed apart from numbers that only change this one notable in the same way. The jewel in the socket now is shown with its number. Two more views list the best plan for each number of points and the 25 best plans overall. The points are a total that includes the paths and a new socket. "Without" is the gain of the same points without the jewel. The line above the table shows what the same points give without the jewel. Only a row above its "Without" value is a real improvement. Click a row to mark it in the tree and click it again to hide it. The socket is pink, passives you have are green, new ones yellow and the path is grey. The window lists every step in the same colors: the jewel swap, each changed passive, each new one and the way there. The steps are applied in this order and add up to the total. Hover a marked passive or the socket in the tree to compare the stats before and after.

Below the steps, each button opens a search for the listed numbers on the official trade site in your browser. Set the league there first. The plugin sends nothing itself and reads no results.

Paths and replacements are first valued alone and picked by value per point, then the 30 most promising combinations per socket are calculated together. Undying Hate also turns small passives in range into Tribute. The search is fast but not exhaustive. A keystone in range counts as lost, since its replacement depends on the name on the jewel. The range comes from PoB, which includes one more notable than the original data at 11 of 60 sockets. PoB itself does not convert the notables of a Timeless Jewel you already wear, so the current value is incomplete in that case.

Timeless Jewel calculations by [FrZRyZe](https://github.com/FrZRyZe/poe2-timeless-jewels). See `Worker/timeless-LICENSE.txt`.

## Interpretation

With live sync enabled, hover an equipped item to see how your stats would change if you removed it. Rings and weapons also keep PoB's usual comparisons for other eligible slots. Each preview starts from the same headless build and leaves your gear unchanged.

PoBCompare checks the hovered item against the game equipment slot and the worker's last successful sync. An identical item in your backpack or stash still gets a normal equip comparison. If a slot hasn't synced or the weapon belongs only to an inactive set, PoBCompare also uses the normal comparison. The result depends on PoB's support for the item and modifiers. Unsaved edits in the desktop PoB window are invisible to the worker.

For weapons, PoB can include hidden fire, cold, lightning and chaos damage directly in the base. PoBCompare checks the underlying game stats against that exact base before skipping a hidden implicit. Mixed modifiers with visible effects still use PoB's modifier templates.

The game UI identifies the hovered tile and supplies the rectangle for placement. Identified unique names and modifier rolls come from item data. For properties that PoB cannot map directly, PoBCompare falls back to English title and modifier text. This fallback may miss hidden effects, advanced descriptions or rune attribution. Neither path uses game colors to determine rarity or identify modifiers. The comparison panel still uses PoB's own output colors to display gains and losses.

A game patch can change the tile and tooltip pointers in HoverReader or component layouts in GearReader. Items without a readable entity or complete data can be skipped.

## In-game verification checklist

These checks can wait until the appropriate character or item is available. Compare with a fresh PoB import or inspect the optional Live.xml export. Use the same main skill and configuration. The source save is never updated.

- [ ] **Third ring** — On a Ritualist with the extra slot unlocked, equip, swap and remove ring three. Hover a different ring and check all three replacements. Check that removing the unlock stops the third comparison.
- [ ] **Base defences** — Compare two items of the same base with different rolls, including hybrid armour and Ward. Check local quality, partially filled sockets and rune contributions.
- [ ] **Crafting** — Check an enchanted, corrupted and desecrated item. Hover catalyst jewellery and check the catalyst type, quality and affected rolls. Verify a changed item does not inherit old properties.
- [ ] **Granted skills** — Test a new wand, sceptre or trap before and after hover. Check the granted level and supports after swapping gear. Try two sources granting the same skill and check for a warning if ambiguous.
- [ ] **Ascendancy** — After changing ascendancy within a class, allocate an identifying node and verify the exported ascendancy and tree. Ambiguous or absent nodes retain the previous selection.
- [ ] **Weapon passives** — Allocate different branches for sets I and II, switch sets and refund or reassign a node. Compare each set with PoB, including shared nodes.
- [ ] **Special jewels** — Check both timeless families against the actual seed, conqueror and transformed nodes. Check Controlled Metamorphosis ring size and a radius upgrade. Remove each jewel and verify that effects disappear.
- [ ] **Minions** — Set different counts on sets I and II and compare reserved Spirit and group count, including zero. Confirm temporary deaths leave the requested count intact. Check spectres and companions against their saved identities.

## Development

After a Release build, run `python Plugins/PoBCompare/test_sync.py <PoB2-checkout>` from the repository root. This uses a temporary tree 1_0 build and tests an ascendancy change, third-ring comparisons, removal, minion reservations and passive previews without accessing a character save. A passive hover uses a JSON string such as `"passive:27513"` with the unsigned skill graph ID.

Build the whole solution with `dotnet build GameOverlay.sln -c Release`. The plugin stages a separate x64 .NET worker under its Worker directory. Each worker loads one XML file and accepts one JSON-encoded string (serialized item snapshot or PoB item text) for a comparison or an object containing gear, skills, passives, jewels, campaign, level and export for synchronization per line on stdin. Stdout carries JSON responses and stderr carries PoB diagnostics. It uses PoB's own item tooltip code and suppresses writes to the checkout.

To check the worker independently, run it from the folder containing Launch.lua with the runtime directory on PATH and the absolute XML path as its first argument. For packaged versions add the full versioned cache directory as the second argument. For a checkout use src as the working directory and omit the second argument. Check the initial build response, then send a copied item encoded as a JSON string. A second request with the same item should return the same comparison. A malformed item should return an error without terminating the worker.

For a jewel update, send `{"jewels":{"45":null},"export":true}` to clear the socket at zero-based inventory position 45 in the worker. A string value contains the serialized item snapshot or PoB item text. Omit a position to keep its current item. The response includes `jewelCount` and any `jewelWarning`. Check the active spec's socket references in the exported XML because the item list also retains imported items for other loadouts.
