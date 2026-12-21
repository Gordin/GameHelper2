"""Run against the Release worker and a PoB2 source checkout with tree 1_0."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET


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
    for reply in replies:
        assert not reply.get("error"), reply.get("error")
        assert not reply.get("warning"), reply.get("warning")
    start, before, equipped, after, removed, one, two, zero = replies
    assert "Ring 3" not in "\n".join(before["lines"])
    assert "Ring 3" in "\n".join(after["lines"])
    assert ET.fromstring(equipped["xml"]).find("Tree/Spec").get("ascendancyInternalId") == "Huntress3"
    assert equipped["stats"]["Dex"] == removed["stats"]["Dex"] + 20 == start["stats"]["Dex"] + 20
    assert ET.fromstring(removed["xml"]).find(".//Slot[@name='Ring 3']").get("itemId") == "0"
    spirit = [reply["stats"]["SpiritUnreserved"] for reply in (zero, one, two)]
    assert spirit[0] > spirit[1] > spirit[2] and spirit[0] - spirit[1] == spirit[1] - spirit[2], spirit
    print("Ascendancy, third ring, hover comparisons and minion reservations passed.")


if __name__ == "__main__":
    test_sync(Path(sys.argv[1]).resolve())
