"""Check the extracted mod layout and metadata without starting RimWorld."""

from pathlib import Path
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile


archive, revision = sys.argv[1:]
with ZipFile(archive) as package:
    assert package.testzip() is None, "ZIP integrity check failed"
    root = "RimfolkPhase0A"
    expected = {
        f"{root}/About/About.xml",
        f"{root}/Assemblies/Rimfolk.Phase0A.dll",
        f"{root}/BUILD.txt",
        f"{root}/README.md",
    }
    files = [entry.filename for entry in package.infolist() if not entry.is_dir()]
    assert len(files) == len(expected) and set(files) == expected, files

    metadata = ET.fromstring(package.read(f"{root}/About/About.xml"))
    assert metadata.tag == "ModMetaData"
    assert metadata.findtext("packageId") == "wrightc214.rimfolk.phase0a"
    assert metadata.findtext("modVersion") == "0.1.0"
    assert [element.text for element in metadata.findall("supportedVersions/li")] == ["1.7"]
    dependencies = {element.text for element in metadata.findall("modDependencies/li/packageId")}
    assert dependencies == {
        "brrainz.harmony", "ludeon.rimworld.royalty",
        "ludeon.rimworld.ideology", "ludeon.rimworld.biotech",
    }
    assert dependencies == {element.text for element in metadata.findall("loadAfter/li")}
    assert package.read(f"{root}/Assemblies/Rimfolk.Phase0A.dll").startswith(b"MZ")
    assert f"Commit: {revision}" in package.read(f"{root}/BUILD.txt").decode()

print(f"Verified ZIP integrity, mod layout, metadata and build identity for {Path(archive).name}.")
