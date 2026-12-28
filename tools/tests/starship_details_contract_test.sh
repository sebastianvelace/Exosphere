#!/usr/bin/env bash
# Starship is drawn with the engines of its asset, and each one follows its simulated engine.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
python3 -I - "$ROOT" <<'PY'
import json, pathlib, re, struct, sys
root = pathlib.Path(sys.argv[1])
def need(ok, why):
    if not ok: sys.exit("starship_details_contract_test: FAIL: " + why)
folder = root / "assets/third_party/spacex_blender"
need("starship_details.glb" in (folder / "NOTICE.md").read_text(), "the model has no attribution")
data = (folder / "starship_details.glb").read_bytes()
gltf = json.loads(data[20:20 + struct.unpack("<I", data[12:16])[0]])
meshes = {m["name"]: m for m in gltf["meshes"]}
code = "".join((root / "scripts" / f).read_text() for f in ("VesselRenderer.Starship.cs", "VesselRenderer.StarshipDetails.cs"))
for piece in ("RaptorSL", "RaptorVac", "RaptorActuators", "AftBay", "HullDetails"):
    need(piece in meshes, f"{piece} is not in the model")
    need(f'"{piece}"' in code, f"{piece} is not drawn")
frame = (root / "ExosphereSimulation/Visual/StarshipAirframe.cs").read_text()
pack = (root / "tools/assets/pack_starship_details.py").read_text()
for piece, name, short in (("RaptorSL", "SeaLevel", "SL"), ("RaptorVac", "Vacuum", "VAC")):
    drawn = {k: float(re.search(rf"{name}Engine{k} = ([\d.]+)", frame)[1]) for k in ("RingM", "ExitM", "ExitRadiusM")}
    ring, height = map(float, re.search(rf"^{short}_RING_M, {short}_EXIT_M = ([\d.]+), ([\d.]+)", pack, re.M).groups())
    need((ring, height) == (drawn["RingM"], drawn["ExitM"]), f"{piece} stands elsewhere in the packer")
    # A bell without its inner wall disappears when it is seen from below.
    names = {gltf["materials"][p["material"]]["name"]: p for p in meshes[piece]["primitives"]}
    need({"bell", "bell_inside", "metal"} <= set(names), f"{piece} lacks a wall of its bell")
    for wall in ("bell", "bell_inside"):
        box = gltf["accessors"][names[wall]["attributes"]["POSITION"]]
        need(abs(box["max"][0] - drawn["ExitRadiusM"]) < 0.02 and abs(box["min"][1]) < 0.02, f"{piece} does not stand on its exit")
need("DrawnEngines.ThrustAxis(state)" in code and "state.ActualThrottle" in code, "the drawn engines ignore the simulated ones")
print("starship_details_contract_test: PASS")
PY
