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
print("starbase_pad2_contract_test: PASS")
PY
