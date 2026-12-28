#!/usr/bin/env bash
# Pad 2 of Starbase is drawn with its own tower, square mount and two-sided trench, and agrees with its asset.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
python3 -I - "$ROOT" <<'PY'
import json, pathlib, re, struct, sys
root = pathlib.Path(sys.argv[1])
def need(ok, why):
    if not ok: sys.exit("starbase_pad2_contract_test: FAIL: " + why)
folder = root / "assets/third_party/spacex_blender"
need("SpaceX-Blender" in (folder / "NOTICE.md").read_text(), "the model has no attribution")
data = (folder / "starbase_pad2.glb").read_bytes()
need(data[:4] == b"glTF", "the model is not a binary glTF")
size = struct.unpack("<I", data[12:16])[0]
gltf = json.loads(data[20:20 + size])
nodes = {n["name"] for n in gltf["nodes"] if "mesh" in n}
code = (root / "scripts/LaunchPadController.Pad2.cs").read_text()
used = set(re.findall(r'PlaceModel\(model, "(\w+)"', code))
need({"Tower", "Mount", "Slab", "TrenchFloor"} <= used, "tower, mount, slab or trench is not drawn")
need(used <= nodes, f"pieces missing in the model: {sorted(used - nodes)}")
raised = float(re.search(r"^SLAB_RAISE = ([\d.]+)", (root / "tools/assets/pack_starbase_pad2.py").read_text(), re.M)[1])
drawn = float(re.search(r"Pad2SlabTopM = ([\d.]+)f", code)[1])
need(raised == drawn, f"slab at {drawn} m in the game and {raised} m in the packer")
pad = (root / "scripts/LaunchPadController.cs").read_text()
need(re.search(r"if \(!IsPad2 \|\| !BuildStarbasePad2\(\)\)\s*\{[^}]*BuildOrbitalLaunchMount", pad), "Pad 2 still draws the round mount of Pad 1")
need('Name = "FlameTrench"' in code, "the launch cloud has no trench axis at Pad 2")

# The packed site must come from the map that the game reads.
data = (folder / "starbase_site.glb").read_bytes()
gltf = json.loads(data[20:20 + struct.unpack("<I", data[12:16])[0]])
tanks = [f for f in json.loads((root / "data/launch_sites/starbase_openmap.json").read_text())["features"] if f["kind"] == "tank"]
need(sorted(gltf["nodes"][0]["extras"]["tanks"]) == sorted(t["id"] for t in tanks), "packed tanks are not the mapped ones: pack the site again")
box = next(gltf["accessors"][p["attributes"]["POSITION"]] for m in gltf["meshes"] if m["name"] == "Tanks" for p in m["primitives"])
need(abs(box["min"][0] - (min(t["x"] for t in tanks) - 8.6)) < 6 and abs(box["max"][0] - (max(t["x"] for t in tanks) + 8.6)) < 6,
     "packed tanks stand away from the mapped ones")
site = json.loads((root / "data/launch_sites/starbase_pad2.json").read_text())
need((site["latitude"], site["longitude"]) == (25.9976, -97.1573), "the launch origin of the qualified catch moved: qualify Flight 15 again")
print("starbase_pad2_contract_test: PASS")
PY
