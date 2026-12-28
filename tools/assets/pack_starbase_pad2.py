#!/usr/bin/env python3
"""Joins the parts of the SpaceX-Blender Pad 2 model into the few pieces that the game moves.

Usage: python3 -I tools/assets/pack_starbase_pad2.py <pad2.glb> <out.glb>

The input is the author's pad2_complex_assembly.blend converted to glTF (metres, Y up, tower axis at
the origin, launch mount at x = 31.5 m). Each output node keeps the origin that it turns or slides
about, and the 32 source materials become the palette below. One thing is reshaped: the game cannot dig
into its ground, so the trench is squeezed to the height that the raised slab leaves above grade.
"""
import json
import struct
import sys

import numpy as np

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


def load(path):
    with open(path, "rb") as f:
        data = f.read()
    size = struct.unpack("<I", data[12:16])[0]
    return json.loads(data[20:20 + size]), data[28 + size:]


def local_matrix(node):
    if "matrix" in node:
        return np.array(node["matrix"], float).reshape(4, 4).T
    x, y, z, w = node.get("rotation", [0, 0, 0, 1])
    out = np.eye(4)
    out[:3, :3] = np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]) * np.array(node.get("scale", [1, 1, 1]))
    out[:3, 3] = node.get("translation", [0, 0, 0])
    return out


def read(gltf, blob, index):
    accessor = gltf["accessors"][index]
    view = gltf["bufferViews"][accessor["bufferView"]]
    kind = {5123: np.uint16, 5125: np.uint32, 5126: np.float32}[accessor["componentType"]]
    width = {"SCALAR": 1, "VEC3": 3}[accessor["type"]]
    start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    return np.frombuffer(blob, kind, accessor["count"] * width, start).reshape(-1, width)


def main(source, target):
    gltf, blob = load(source)
    colour = {name: key for key, names in PALETTE.items() for name in names}
    parts = {}
    origins = {}

    def visit(index, parent):
        node = gltf["nodes"][index]
        world = parent @ local_matrix(node)
        if "mesh" in node:
            group, origin, _ = next(g for g in GROUPS if node["name"].startswith(g[2]))
            origins.setdefault(group, np.array(origin if origin is not None else world[:3, 3]))
            normal = np.linalg.inv(world[:3, :3]).T
            for primitive in gltf["meshes"][node["mesh"]]["primitives"]:
                material = colour[gltf["materials"][primitive["material"]]["name"]]
                position = read(gltf, blob, primitive["attributes"]["POSITION"]) @ world[:3, :3].T + world[:3, 3]
                if group in DUG_GROUPS:
                    position[:, 1] = np.where(position[:, 1] < 0, position[:, 1] * TRENCH_SCALE, position[:, 1])
                direction = read(gltf, blob, primitive["attributes"]["NORMAL"]) @ normal.T
                direction /= np.maximum(np.linalg.norm(direction, axis=1, keepdims=True), 1e-9)
                faces = read(gltf, blob, primitive["indices"]).reshape(-1, 3).astype(np.uint32)
                if np.linalg.det(world[:3, :3]) < 0:
                    faces = faces[:, ::-1]
                parts.setdefault(group, {}).setdefault(material, []).append(
                    (position - origins[group], direction, faces))
        for child in node.get("children", []):
            visit(child, world)

    for root in gltf["scenes"][0]["nodes"]:
        visit(root, np.eye(4))

    names = list(PALETTE)
    out = {"asset": {"version": "2.0", "generator": "pack_starbase_pad2.py"}, "scene": 0,
           "scenes": [{"nodes": [0]}], "nodes": [{"name": "StarbasePad2", "children": []}],
           "materials": [{"name": n, "pbrMetallicRoughness": {"baseColorFactor": [0.5, 0.5, 0.5, 1.0]}} for n in names],
           "meshes": [], "accessors": [], "bufferViews": []}
    chunks = []
    offset = 0

    def write(array, target_kind, component, kind, bounds=False):
        nonlocal offset
        raw = array.tobytes()
        raw += b"\0" * (-len(raw) % 4)
        out["bufferViews"].append({"buffer": 0, "byteOffset": offset, "byteLength": len(raw), "target": target_kind})
        accessor = {"bufferView": len(out["bufferViews"]) - 1, "componentType": component,
                    "count": len(array) if kind != "SCALAR" else array.size, "type": kind}
        if bounds:
            accessor["min"], accessor["max"] = array.min(0).tolist(), array.max(0).tolist()
        out["accessors"].append(accessor)
        chunks.append(raw)
        offset += len(raw)
        return len(out["accessors"]) - 1

    triangles = 0
    for group, _, _ in GROUPS:
        primitives = []
        for material, pieces in sorted(parts[group].items()):
            base = np.cumsum([0] + [len(p[0]) for p in pieces[:-1]])
            position = np.concatenate([p[0] for p in pieces]).astype(np.float32)
            direction = np.concatenate([p[1] for p in pieces]).astype(np.float32)
            faces = np.concatenate([p[2] + b for p, b in zip(pieces, base)]).astype(np.uint32)
            triangles += len(faces)
            primitives.append({"attributes": {"POSITION": write(position, 34962, 5126, "VEC3", True),
                                              "NORMAL": write(direction, 34962, 5126, "VEC3")},
                               "indices": write(faces.reshape(-1), 34963, 5125, "SCALAR"),
                               "material": names.index(material)})
        out["meshes"].append({"name": group, "primitives": primitives})
        out["nodes"].append({"name": group, "mesh": len(out["meshes"]) - 1, "translation": origins[group].tolist()})
        out["nodes"][0]["children"].append(len(out["nodes"]) - 1)

    out["buffers"] = [{"byteLength": offset}]
    text = json.dumps(out, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    body = b"".join(chunks)
    with open(target, "wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, 28 + len(text) + len(body)))
        f.write(struct.pack("<II", len(text), 0x4E4F534A) + text)
        f.write(struct.pack("<II", len(body), 0x004E4942) + body)
    print(f"{len(GROUPS)} nodes, {sum(len(m['primitives']) for m in out['meshes'])} surfaces, {triangles} triangles")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
