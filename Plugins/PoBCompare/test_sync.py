"""Run against the Release worker and a PoB2 source checkout with tree 1_0."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET


def weapon(base, path, implicit, explicit=None):
    return json.dumps(dict(name="Test Weapon", rarity="Rare", baseName=base,
                           metadata="Metadata/Items/Weapons/" + path, quality=0, runes=[],
                           implicitMods=[implicit], explicitMods=explicit or [], enchantMods=[]))


def weapon_cases():
    hidden = "local_weapon_implicit_hidden_"
    cold = dict(id="DaggerImplicitColdDamage1", values=[25], hiddenStats=[hidden + "%_base_damage_is_cold"])
    dagger = weapon("Hexed Blade", "OneHandWeapons/Daggers/FourDagger2Endgame", cold,
                    [dict(id="LocalAddedColdDamage6", values=[26, 39])])
    # This mixed implicit also has a visible stat, so the reader leaves it to PoB's template.
    dirk = weapon("Charged Dirk", "OneHandWeapons/Daggers/FourDagger12",
                  dict(id="DaggerImplicitLightningDamageAndElectricImpales1", values=[30, 1]))
    yield dict(gear={"Weapon 1": dirk, "Weapon 2": dagger}, export=True)
    yield dagger
    # Synthetic IDs deliberately have no matching PoB modifier template.
    yield weapon("Smithing Hammer", "OneHandWeapons/OneHandMaces/FourOneHandMace2",
                 dict(id="TestFire", values=[50], hiddenStats=[hidden + "%_base_damage_is_fire"]))
    yield weapon("Crackling Quarterstaff", "TwoHandWeapons/Staves/FourQuarterstaff4",
                 dict(id="TestLightning", values=[1, 35], hiddenStats=[
                     hidden + "added_minimum_lightning_damage", hidden + "added_maximum_lightning_damage"]))
    yield weapon("Cultist Bow", "TwoHandWeapons/Bows/FourBow7",
                 dict(id="TestChaos", values=[7, 19], hiddenStats=[
                     hidden + "added_minimum_chaos_damage", hidden + "added_maximum_chaos_damage"]))
    # A cold stat on a lightning base must still trigger the normal fallback.
    yield weapon("Charged Dirk", "OneHandWeapons/Daggers/FourDagger12", cold)


def test_sync(checkout):
    root = Path(__file__).resolve().parents[2]
    worker = root / "GameHelper/bin/Release/net10.0-windows/win-x64/Plugins/PoBCompare/Worker/PobWorker.exe"
    ring = "Rarity: Rare\nTest Circle\nRuby Ring\n--------\n+20% to Fire Resistance\n--------\n+20 to Dexterity"
    tree = dict(complete=True, hashes=[58574, 34785], specialisations={}, attributes={}, variants={})
    commands = [
        ring,
        dict(passives=tree, gear={"Ring 3": ring}, export=True),
        ring.replace("+20 to Dexterity", "+25 to Dexterity"),
        dict(gear={"Ring 3": None}, export=True),
    ]
    for count in (1, 2, 0):
        gem = dict(gemId="Metadata/Items/Gems/SkillGemSkeletalReaver", level=10, quality=0,
                   supports=[], setMask=3, reservations=[count, 0])
        commands.append(dict(skills=dict(groups=[gem], weaponSet=1, complete=True)))
    # Shimmering has a multi-node route from the Huntress start. The allocated
    # Ritualist mana passive also has a dependent node in this fixture.
    commands.extend(["passive:53941", "passive:58574", "passive:53941", dict(level=58)])
    emerald = dict(name="Test Jewel", baseName="Emerald", metadata="Metadata/Items/Jewels/JewelDex",
                   rarity="Rare", quality=0, runes=[], implicitMods=[], enchantMods=[],
                   explicitMods=[dict(id="JewelProjectileSpeed", values=[8]),
                                 dict(id="JewelCompanionLife", values=[12]),
                                 dict(id="JewelMarkCastSpeed", values=[10])])
    time_lost = dict(emerald, baseName="Time-Lost Emerald", metadata="Metadata/Items/Jewels/JewelRadiusDex",
                     implicitMods=[dict(id="JewelRadiusImplicit", values=[1000])],
                     explicitMods=[dict(id="JewelRadiusBowDamage", values=[1])])
    for jewel in (emerald, time_lost):
        commands.append(dict(jewels={"0": json.dumps(jewel)}, export=True))
    worn_start = len(commands) + 1  # The worker sends a build reply before processing commands.
    helm = "Rarity: Rare\nTest Hat\nIron Crown\n--------\n+100 to maximum Life"
    dagger = "Rarity: Rare\nTest Blade\nHexed Blade\n--------\n+30 to Dexterity"
    commands.extend([
        dict(gear={"Helmet": helm, "Ring 1": ring, "Weapon 1": dagger.replace("+30", "+15"), "Weapon 2": dagger}),
        "equipped:Helmet\n" + helm,
        "equipped:Ring 1\n" + ring,
        "equipped:Weapon 2 Swap|Weapon 2\n" + dagger,
        ring,  # Identical inventory copy.
        dict(level=58),
        dict(gear={"Ring 1": None}),
        "equipped:Ring 1\n" + ring,  # Stale hover after removal.
    ])
    weapon_start = len(commands) + 1
    commands.extend(weapon_cases())

    with tempfile.TemporaryDirectory() as folder:
        save = Path(folder) / "Amazon.xml"
        save.write_text('<PathOfBuilding2><Build className="Huntress" ascendClassName="Amazon" level="58" '
                        'targetVersion="0_1"/><Tree activeSpec="1"><Spec classInternalId="8" '
                        'ascendancyInternalId="Huntress1" nodes="50459" treeVersion="1_0"/></Tree></PathOfBuilding2>')
        process = subprocess.run([worker, save], cwd=checkout / "src", check=True, timeout=60,
                                 env=dict(os.environ, PATH=str(checkout / "runtime") + os.pathsep + os.environ["PATH"]),
                                 input="".join(json.dumps(cmd) + "\n" for cmd in commands),
                                 capture_output=True, encoding="utf-8")
    replies = list(map(json.loads, process.stdout.splitlines()))
    assert len(replies) == len(commands) + 1
    mismatch = replies.pop()
    assert mismatch.get("needsTooltip") and "DaggerImplicitColdDamage1" in mismatch["error"], mismatch
    for reply in replies:
        assert not reply.get("error"), reply.get("error")
        assert not reply.get("warning"), reply.get("warning")
    sync, *hovers = replies[weapon_start:]
    assert all(hover.get("compared") for hover in hovers), hovers
    assert sync["xml"].count("Adds 26 to 39 Cold Damage") == 1
    assert "Impales inflicted with this Weapon are Electrified" in sync["xml"]
    worn, hat, finger, blade, copy, unchanged, empty, stale = replies[worn_start:weapon_start]
    assert "Removing this item from Helmet" in "\n".join(hat["lines"]), hat
    assert any("-100 Total Life" in line for line in hat["lines"]), hat
    assert any("Equipping this item in Ring 3" in line for line in finger["lines"]), finger
    assert any("-20 Dexterity" in line for line in finger["lines"]), finger
    assert any("-30 Dexterity" in line for line in blade["lines"]), blade
    assert any("+15 Dexterity" in line for line in blade["lines"]), blade
    for preview, current, other in ((finger, "Ring 1", "Ring 2"), (blade, "Weapon 2", "Weapon 1")):
        lines = "\n".join(preview["lines"])
        assert "Removing this item from " + current in lines, lines
        assert "Equipping this item in " + other in lines, lines
    for preview in (copy, stale):
        assert "Removing this item" not in "\n".join(preview["lines"]), preview
    assert worn["stats"] == unchanged["stats"]
    assert worn["stats"]["Dex"] == empty["stats"]["Dex"] + 20
    start, before, equipped, after, removed, one, two, zero, allocate, refund, repeat, final, normal, radius = replies[:worn_start]
    for jewel in (normal, radius):
        assert jewel["jewelCount"] == 1 and not jewel.get("jewelWarning"), jewel.get("jewelWarning")
    assert "Emerald" in normal["xml"] and "8% increased Projectile Speed" in normal["xml"]
    assert "Time-Lost Emerald" in radius["xml"] and "Radius: Small" in radius["xml"]
    assert "Ring 3" not in "\n".join(before["lines"])
    assert "Ring 3" in "\n".join(after["lines"])
    assert ET.fromstring(equipped["xml"]).find("Tree/Spec").get("ascendancyInternalId") == "Huntress3"
    assert equipped["stats"]["Dex"] == removed["stats"]["Dex"] + 20 == start["stats"]["Dex"] + 20
    assert ET.fromstring(removed["xml"]).find(".//Slot[@name='Ring 3']").get("itemId") == "0"
    spirit = [reply["stats"]["SpiritUnreserved"] for reply in (zero, one, two)]
    assert spirit[0] > spirit[1] > spirit[2] and spirit[0] - spirit[1] == spirit[1] - spirit[2], spirit
    assert "Allocating this node" in allocate["lines"][0]
    assert any("per point" in line for line in allocate["lines"])
    assert "Unallocating this node" in refund["lines"][0]
    assert any("dependent nodes (2 points)" in line for line in refund["lines"])
    assert repeat == allocate and final["stats"] == zero["stats"]
    print("Ascendancy, third ring, weapon implicits, equipped item removal, alternate slots, passive previews and minion reservations passed.")


if __name__ == "__main__":
    test_sync(Path(sys.argv[1]).resolve())
