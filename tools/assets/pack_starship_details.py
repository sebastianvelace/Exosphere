#!/usr/bin/env python3
"""Joins the engines and the small hull parts of the SpaceX-Blender ship model into five light meshes.

Usage: python3 -I tools/assets/pack_starship_details.py <ship.glb> <out.glb>

The input is the author's ship_v3_modular.blend converted to glTF (metres, Y up from the skirt edge, tiles
toward +Z). Output axes are those of VesselRenderer: tiles toward -X. The Raptors stand on the centre of
their exit with the hull axis toward -X; the actuators are apart because the fixed engines have none. AftBay and HullDetails stay where they are on the ship.
Colours travel as vertex colours.
"""
import os
import re
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import glb  # noqa: E402  (the isolated mode of python leaves this folder out of the path)

# Model axes to renderer axes.
TURN = np.array([[0.0, 0.0, -1.0], [0.0, 1.0, 0.0], [1.0, 0.0, 0.0]])
HALF_TURN = np.diag([-1.0, 1.0, -1.0])
SL_RING_M, SL_EXIT_M = 0.85, 1.55
VAC_RING_M, VAC_EXIT_M = 2.95, 0.55

# Node name, rotation after TURN, origin after both.
GROUPS = [
    ("RaptorActuators", r"Ship_Raptor3_SL_01_ETVC", np.eye(3), (SL_RING_M, SL_EXIT_M, 0.0)),
    ("RaptorSL", r"Ship_Raptor3_SL_01$", np.eye(3), (SL_RING_M, SL_EXIT_M, 0.0)),
    ("RaptorVac", r"Ship_Raptor3_RVac_03", HALF_TURN, (VAC_RING_M, VAC_EXIT_M, 0.0)),
    ("AftBay", r"AX_(Compression_Ring|EngineBay_Thermal_Shield|HSR_Bottom_Rim|HSR_Clamp|Internal_Stringers|RVac_|"
               r"SL_Mount_Boss|Thrust_Puck_Core)", np.eye(3), (0.0, 0.0, 0.0)),
    ("HullDetails", r"AX_Skirt_VentSlot|AX_Aft_RCS_Pod|FX_Upper_RCS_Pod|NC_RCS_Thruster|"
                    r"(AX|CX|FX)_.*MiniStringer", np.eye(3), (0.0, 0.0, 0.0)),
]
NOZZLES = ("SH_Raptor3_Inconel_Dark", "SH_RVac_Regen_Bronze", "R3_Nozzle_Graphite_Matte")
MATERIALS = ["bell", "bell_inside", "metal"]
# The converter leaves white where the author used a picture: these take the steel of the drawn hull.
HULL_STEEL = (0.39, 0.41, 0.45)
PICTURED = {"SH_Steel_304L_A": HULL_STEEL, "SH_Steel_304L_WeldBand": (0.27, 0.28, 0.31)}
# Strips on the skin stand this far off it, so that they do not flicker against the hull.
SKIN_CLEARANCE_M = 0.015


def split_nozzle(positions, normals, faces):
    """Outer wall and inner wall, by the side of the axis that each face looks at."""
    radial = positions[:, [0, 2]]
    looks_in = (normals[:, 0] * radial[:, 0] + normals[:, 2] * radial[:, 1]) < 0.0
    inside = looks_in[faces].sum(axis=1) >= 2
    return faces[~inside], faces[inside]


def srgb(linear):
    linear = np.array(linear, float)
    encoded = np.where(linear <= 0.0031308, linear * 12.92, 1.055 * linear ** (1 / 2.4) - 0.055)
    return tuple(int(round(255 * c)) for c in encoded) + (255,)


def main(source, target):
    gltf, blob = glb.load(source)
    colours = {m["name"]: m["pbrMetallicRoughness"].get("baseColorFactor", [1, 1, 1])[:3] for m in gltf["materials"]}
    colours.update(PICTURED)
    parts = {name: {} for name, _, _, _ in GROUPS}

    def visit(index, parent):
        node = gltf["nodes"][index]
        world = parent @ glb.local_matrix(node)
        found = next((g for g in GROUPS if re.match(g[1], node["name"])), None)
        if "mesh" in node and found:
            group, _, turn, origin = found
            turn = turn @ TURN
            for material, positions, normals, faces in glb.placed_primitives(gltf, blob, node, world):
                positions, normals = positions @ turn.T - origin, normals @ turn.T
                paint = np.tile(np.array(srgb(colours[material]), np.uint8), (len(positions), 1))
                if "MiniStringer" in node["name"]:
                    radius = np.hypot(positions[:, 0], positions[:, 2])
                    positions[:, [0, 2]] *= (1.0 + SKIN_CLEARANCE_M / radius)[:, None]
                if group.startswith("Raptor") and material in NOZZLES:
                    outer, inner = split_nozzle(positions, normals, faces)
                    parts[group].setdefault("bell", []).append((positions, normals, outer, paint))
                    parts[group].setdefault("bell_inside", []).append((positions, normals, inner, paint))
                else:
                    if material == "SH_TVC_Actuator" and group == "RaptorSL":
                        group_of_piece = "RaptorActuators"
                    else:
                        group_of_piece = group
                    parts[group_of_piece].setdefault("metal", []).append((positions, normals, faces, paint))
        for child in node.get("children", []):
            visit(child, world)

    for root in gltf["scenes"][0]["nodes"]:
        visit(root, np.eye(4))
    for group, surfaces in parts.items():
        surfaces = {m: [p for p in pieces if len(p[2])] for m, pieces in surfaces.items()}
        parts[group] = {m: pieces for m, pieces in surfaces.items() if pieces}
        everything = np.concatenate([p[0] for pieces in parts[group].values() for p in pieces])
        print(group, {m: sum(len(p[2]) for p in pieces) for m, pieces in parts[group].items()},
              everything.min(0).round(2), everything.max(0).round(2))
    glb.write(target, "StarshipDetails", MATERIALS, {g: (np.zeros(3), parts[g]) for g, _, _, _ in GROUPS})


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
