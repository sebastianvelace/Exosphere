#!/usr/bin/env python3
"""Puts the equipment of the SpaceX-Blender launch site model on the mapped positions of Starbase.

Usage: python3 -I tools/assets/pack_starbase_site.py <site.glb> <starbase_openmap.json> <out.glb>

The model (the LS_* objects of the author's pad2_complex_assembly.blend converted to glTF, metres, Y up)
keeps the real order of the site.
An affine fit over the seven features below, known in the model and in OpenStreetMap, gives the place of
everything else. Pieces that the map has are moved onto it. Output axes: x east, y up, z south, from the
origin of the map. Colours travel as vertex colours, so each node needs two materials at most.
"""
import json
import os
import re
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import glb  # noqa: E402  (the isolated mode of python leaves this folder out of the path)

# Model nodes (their mean centre) and the mapped feature they are. Tanks are counted from the west.
ANCHORS = [
    (r"LS_GSE_LOX_Pump_0[1-8]", "Pad 2 LOX GSE"),
    (r"LS_GSE_CH4_Pump_0[1-8]", "Pad 2 CH4 GSE"),
    (r"LS_TF_LOX_H01", "tank 0"),
    (r"LS_TF_LOX_H08", "tank 7"),
    (r"LS_TF_LCH4_H0[12]", "liquid methane"),
    (r"LS_BLD_PowerComms_Pad2$", "Pad 2 Power & Comms"),
    (r"LS_WTR_Balsa_SW_Pad2", "Pad-2 Deluge Runoff Pond"),
]
# Node in the output, nodes of the model, and how they are placed:
#   a mapped name = as one rigid piece on that feature; "piece" = each one rigid at its fitted centre;
#   "group" = all as one rigid piece; "stretch" = every vertex through the fit (long runs that meet others).
RULES = [
    ("Farm", r"LS_RACK_Main_0(0\d|1\d|20)|LS_RACK_West_|LS_RACK_Tank_Laterals|LS_TF_Muro_Sur", "stretch"),
    ("Farm", r"LS_VAP_|LS_TF_LN2_V|LS_OFFLOAD_|LS_PER_Cryo_Valve_Skids_Pad1", "piece"),
    ("Pumps", r"LS_GSE_LOX_(Pump|Manifolds)", "Pad 2 LOX GSE"),
    ("Pumps", r"LS_GSE_CH4_(Pump|Manifolds)", "Pad 2 CH4 GSE"),
    ("Pumps", r"LS_GSE_LOX_(Subcooler|Aux)", "group"),
    ("Pumps", r"LS_GSE_CH4_(Subcooler|Buffer)", "piece"),
    ("Deluge", r"LS_DLG_(?!Zanja)", "group"),
    ("Buildings", r"LS_BLD_PowerComms_Pad2$", "Pad 2 Power & Comms"),
    ("Buildings", r"LS_BLD_New_GSE_Bunker", "Megabunker"),
    ("Buildings", r"LS_BLD_GSE_Control_North", "Power Bunker"),
    ("Buildings", r"LS_BLD_(Shed|Transformers|PowerComms)_Pad2|LS_PER_Mast_|LS_SH_Starhopper", "piece"),
]
TANKS = {"liquid oxygen": "LS_TF_LOX_H01", "liquid nitrogen": "LS_TF_LN2_H01", "liquid methane": "LS_TF_LCH4_H01"}
TANK_HEADING_DEG = 13.0
# sRGB colours of the model's materials, and whether they shine as metal.
COLOURS = {
    "LS_tank_white": (236, 236, 232), "LS_insul": (232, 232, 230), "LS_roof_white": (226, 226, 222),
    "LS_light": (240, 236, 222), "LS_tank_cream": (222, 214, 190), "LS_tank_ln2": (228, 224, 208),
    "LS_concrete": (172, 167, 157), "LS_concrete_dark": (128, 125, 119), "LS_wall_gray": (150, 152, 154),
    "LS_roof_gray": (96, 101, 108), "LS_yellow": (214, 160, 32), "LS_blue": (36, 72, 140), "LS_red": (150, 32, 26),
    "LS_rubber": (28, 28, 28), "LS_glass": (30, 36, 42), "LS_starhopper": (158, 151, 140),
    "LS_stainless": (190, 193, 198), "LS_alu_fins": (204, 207, 210), "LS_galv": (140, 145, 148),
    "LS_steel_dark": (44, 47, 51),
}
METAL = {"LS_stainless", "LS_alu_fins", "LS_galv", "LS_starhopper"}


def polygon_centre(feature):
    if "x" in feature:
        return np.array([feature["x"], -feature["z"]])
    p = np.array(feature["points"], float)
    return np.array([(p[:, 0].min() + p[:, 0].max()) / 2, -(p[:, 1].min() + p[:, 1].max()) / 2])


def main(source, map_path, target):
    gltf, blob = glb.load(source)
    with open(map_path) as f:
        features = json.load(f)["features"]
    tanks = sorted((f for f in features if f["kind"] == "tank"), key=lambda f: f["x"])
    pieces = {}

    def visit(index, parent):
        node = gltf["nodes"][index]
        world = parent @ glb.local_matrix(node)
        if "mesh" in node:
            pieces[node["name"]] = list(glb.placed_primitives(gltf, blob, node, world)), world
        for child in node.get("children", []):
            visit(child, world)

    for root in gltf["scenes"][0]["nodes"]:
        visit(root, np.eye(4))

    def centre(names):
        p = np.concatenate([s[1] for n in names for s in pieces[n][0]])
        return ((p.min(0) + p.max(0)) / 2)[[0, 2]]

    def mapped(name):
        if name.startswith("tank "):
            return polygon_centre(tanks[int(name[5:])])
        return np.mean([polygon_centre(f) for f in features if f.get("name") == name], axis=0)

    a, b = [], []
    for pattern, name in ANCHORS:
        x, z = np.mean([centre([n]) for n in pieces if re.match(pattern, n)], axis=0)
        a += [[x, z, 1, 0, 0, 0], [0, 0, 0, x, z, 1]]
        b += list(mapped(name))
    fit = np.linalg.lstsq(np.array(a), np.array(b), rcond=None)[0].reshape(2, 3)
    error = np.linalg.norm((np.array(a) @ fit.ravel() - np.array(b)).reshape(-1, 2), axis=1)
    print("fit error (m): " + ", ".join(f"{n} {e:.1f}" for (_, n), e in zip(ANCHORS, error)))

    # The long axis of the model's tanks, turned a quarter turn, must lie along the heading of the map.
    axis = pieces["LS_TF_LOX_H01"][1][:3, 2][[0, 2]]
    axis = axis / np.linalg.norm(axis) * (1 if axis[0] < 0 else -1)          # model -x is north
    heading = np.radians(TANK_HEADING_DEG)
    north = np.array([np.sin(heading), -np.cos(heading)])
    turn = np.arctan2(north[1], north[0]) - np.arctan2(axis[1], axis[0])
    rotation = np.array([[np.cos(turn), -np.sin(turn)], [np.sin(turn), np.cos(turn)]])

    groups = {}

    def add(group, name, move, flat):
        for material, position, direction, faces in pieces[name][0]:
            position, direction = position.copy(), direction.copy()
            position[:, [0, 2]] = move(position[:, [0, 2]])
            direction[:, [0, 2]] = direction[:, [0, 2]] @ flat.T
            colour = np.tile(np.array(COLOURS[material] + (255,), np.uint8), (len(position), 1))
            groups.setdefault(group, ((0, 0, 0), {}))[1].setdefault(
                "metal" if material in METAL else "matte", []).append((position, direction, faces, colour))

    def rigid(about, to):
        return lambda p: (p - about) @ rotation.T + to

    fitted = lambda p: p @ fit[:, :2].T + fit[:, 2]
    done = set()
    for group, pattern, mode in RULES:
        names = [n for n in pieces if n not in done and re.match(pattern, n)]
        assert names, pattern
        done.update(names)
        for name in names:
            about = centre([name] if mode == "piece" else names)
            if mode == "stretch":
                add(group, name, fitted, rotation)
            else:
                add(group, name, rigid(about, fitted(about) if mode in ("piece", "group") else mapped(mode)), rotation)
    # Tanks: the shell of the model takes the length, diameter and height that the map gives.
    for tank in tanks:
        name = TANKS[tank["name"]]
        parts, world = pieces[name]
        shell = np.concatenate([p for m, p, _, _ in parts if m.startswith("LS_tank_")]) @ world[:3, :3]
        size = shell.max(0) - shell.min(0)
        about = ((shell.max(0) + shell.min(0)) / 2)
        scale = np.array([tank["diameterM"] / size[0], tank["heightM"] / shell[:, 1].max(), tank["lengthM"] / size[2]])
        angle = np.radians(tank["longAxisHeadingDeg"])
        # Local z runs along the tank. The pipes are at its negative end, which faces north to the rack.
        frame = np.array([[np.cos(angle), 0, -np.sin(angle)], [0, 1, 0], [np.sin(angle), 0, np.cos(angle)]])
        place = np.array([tank["x"], 0, -tank["z"]])
        for material, position, direction, faces in parts:
            local = (position @ world[:3, :3] - [about[0], 0, about[2]]) * scale
            normal = (direction @ world[:3, :3]) / scale
            normal /= np.linalg.norm(normal, axis=1, keepdims=True)
            colour = np.tile(np.array(COLOURS[material] + (255,), np.uint8), (len(position), 1))
            groups.setdefault("Tanks", ((0, 0, 0), {}))[1].setdefault(
                "metal" if material in METAL else "matte", []).append(
                    (local @ frame.T + place, normal @ frame.T, faces, colour))
    glb.write(target, "StarbaseSite", ["matte", "metal"], groups, {"tanks": [t["id"] for t in tanks]})


if __name__ == "__main__":
    main(*sys.argv[1:4])
