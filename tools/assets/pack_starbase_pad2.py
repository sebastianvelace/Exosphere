#!/usr/bin/env python3
"""Joins the parts of the SpaceX-Blender Pad 2 model into the few pieces that the game moves.

Usage: python3 -I tools/assets/pack_starbase_pad2.py <pad2.glb> <out.glb>

The input is the author's pad2_complex_assembly.blend converted to glTF (metres, Y up, tower axis at
the origin, launch mount at x = 31.5 m). Each output node keeps the origin that it turns or slides
about, and the 32 source materials become the palette below. One thing is reshaped: the game cannot dig
into its ground, so the trench is squeezed to the height that the raised slab leaves above grade.
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import glb  # noqa: E402  (the isolated mode of python leaves this folder out of the path)

HINGE = (7.5, 108.0, -6.5)
MOUNT = (31.5, 0.0, 0.0)
SHIP_ARM = (-7.5, 90.4, 7.5)
# Slab top above the ground of the game. The booster of the game stands on the exits of its engines, 19.812 m up,
# and hangs them 2.2 m inside the deck of the mount, which the model has 16.5 m over the slab.
SLAB_RAISE = 5.5
TRENCH_DEPTH = 5.6
TRENCH_SCALE = (SLAB_RAISE - 0.15) / TRENCH_DEPTH
DUG_GROUPS = ("Mount", "TrenchFloor")
# Output node: (origin, name prefixes). The first match wins.
GROUPS = [
    ("HoistBelt", (7.5, 142.8, -6.5), ("Tower_Hoist_Belt_Drop",)),
    ("ActuatorBarrelL", None, ("Carriage_Swing_Actuator_L_Barrel",)),
    ("ActuatorRodL", None, ("Carriage_Swing_Actuator_L_Rod",)),
    ("ActuatorBarrelR", None, ("Carriage_Swing_Actuator_R_Barrel",)),
    ("ActuatorRodR", None, ("Carriage_Swing_Actuator_R_Rod",)),
    ("Carriage", (0.0, 108.0, 0.0), ("Carriage_",)),
    ("ArmL", HINGE, ("Pad2_Chopstick_L", "Pad2_Stabilizer_L")),
    ("ArmR", HINGE, ("Pad2_Chopstick_R", "Pad2_Stabilizer_R")),
    ("PusherL", HINGE, ("Pad2_Pusher_L",)),
    ("PusherR", HINGE, ("Pad2_Pusher_R",)),
    ("ShipArmMount", SHIP_ARM, ("SQD_Tower_Hinge_Mounts",)),
    ("Tower", (0.0, 0.0, 0.0), ("Tower_",)),
    ("ShipArm", SHIP_ARM, ("SQD_", "Pad2_SQD_")),
    ("TrenchFloor", MOUNT, ("Trench_Floor_Liner",)),
    ("Slab", MOUNT, ("Pad_Base_Slab",)),
    ("Mount", MOUNT, ("OLM_", "HoldDown_", "Trench_Wing_Walls", "Flame_Deflector_", "Pad2_BQD_")),
]
PALETTE = {
    "dark_steel": ("Pad2_Chopsticks_Black", "structural_steel_dark", "cryo_stainless", "Mat_Drawworks_Black",
                   "Mat_Rail_Dark_Steel"),
    "mid_steel": ("Mat_Deflector_Body_Steel", "Mat_Clamp_Dark_Inner", "Mat_Interior_Dark", "Mat_Shield_Joint_Dark"),
    "light_steel": ("Pad2_Chopsticks_Steel", "Mat_Deflector_Pipe_Steel", "Mat_Clamp_Silver", "cryo_coupler_silver",
                    "steel_galvanized_grating", "Mat_Tower_Steel_Light"),
    "panel": ("Mat_Shield_Panel_Grey", "Mat_Head_Skirt_Grey"),
    "mount_steel": ("Mat_OLM_Bunker_Grey", "Mat_OLM_Bunker_Dark", "Mat_OLM_Deck_Silver", "Mat_BQD_Armor_Light",
                    "Mat_BQD_Visor_Mid"),
    "concrete": ("Mat_Pad_Base_White", "Mat_Pedestal_Concrete", "Mat_Trench_Floor_Concrete"),
    "white_paint": ("Pad2_Chopsticks_White", "sqd_railing_white", "Mat_Railing_White", "Mat_Hoist_Belt_White",
                    "sqd_floodlight_cyan"),
    "yellow_paint": ("safety_yellow_accent",),
    "beacon": ("Mat_Aviation_Red",),
}


def main(source, target):
    gltf, blob = glb.load(source)
    colour = {name: key for key, names in PALETTE.items() for name in names}
    parts = {}
    origins = {}

    def visit(index, parent):
        node = gltf["nodes"][index]
        world = parent @ glb.local_matrix(node)
        if "mesh" in node:
            group, origin, _ = next(g for g in GROUPS if node["name"].startswith(g[2]))
            origins.setdefault(group, np.array(origin if origin is not None else world[:3, 3]))
            for name, position, direction, faces in glb.placed_primitives(gltf, blob, node, world):
                if group in DUG_GROUPS:
                    position[:, 1] = np.where(position[:, 1] < 0, position[:, 1] * TRENCH_SCALE, position[:, 1])
                parts.setdefault(group, {}).setdefault(colour[name], []).append(
                    (position - origins[group], direction, faces))
        for child in node.get("children", []):
            visit(child, world)

    for root in gltf["scenes"][0]["nodes"]:
        visit(root, np.eye(4))
    glb.write(target, "StarbasePad2", list(PALETTE), {g: (origins[g], parts[g]) for g, _, _ in GROUPS})


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
