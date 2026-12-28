"""Reads and writes the small subset of binary glTF that the asset packers of this folder need."""
import json
import struct

import numpy as np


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


def placed_primitives(gltf, blob, node, world):
    """Yields (material name, positions, normals, faces) of a node after its world matrix."""
    normal = np.linalg.inv(world[:3, :3]).T
    for primitive in gltf["meshes"][node["mesh"]]["primitives"]:
        position = read(gltf, blob, primitive["attributes"]["POSITION"]) @ world[:3, :3].T + world[:3, 3]
        direction = read(gltf, blob, primitive["attributes"]["NORMAL"]) @ normal.T
        direction /= np.maximum(np.linalg.norm(direction, axis=1, keepdims=True), 1e-9)
        faces = read(gltf, blob, primitive["indices"]).reshape(-1, 3).astype(np.uint32)
        if np.linalg.det(world[:3, :3]) < 0:
            faces = faces[:, ::-1]
        yield gltf["materials"][primitive["material"]]["name"], position, direction, faces


def write(target, root, materials, groups, extras=None):
    """Writes groups {name: (origin, {material: [(positions, normals, faces[, colours])]})} as one mesh node each."""
    out = {"asset": {"version": "2.0", "generator": "exosphere tools/assets"}, "scene": 0, "scenes": [{"nodes": [0]}],
           "nodes": [{"name": root, "children": []}],
           "materials": [{"name": n, "pbrMetallicRoughness": {"baseColorFactor": [0.5, 0.5, 0.5, 1.0]}} for n in materials],
           "meshes": [], "accessors": [], "bufferViews": []}
    if extras:
        out["nodes"][0]["extras"] = extras
    chunks = []
    offset = 0

    def put(array, target_kind, component, kind, bounds=False, normalized=False):
        nonlocal offset
        raw = array.tobytes()
        raw += b"\0" * (-len(raw) % 4)
        out["bufferViews"].append({"buffer": 0, "byteOffset": offset, "byteLength": len(raw), "target": target_kind})
        accessor = {"bufferView": len(out["bufferViews"]) - 1, "componentType": component,
                    "count": len(array) if kind != "SCALAR" else array.size, "type": kind}
        if bounds:
            accessor["min"], accessor["max"] = array.min(0).tolist(), array.max(0).tolist()
        if normalized:
            accessor["normalized"] = True
        out["accessors"].append(accessor)
        chunks.append(raw)
        offset += len(raw)
        return len(out["accessors"]) - 1

    triangles = 0
    for name, (origin, surfaces) in groups.items():
        primitives = []
        for material, pieces in sorted(surfaces.items()):
            base = np.cumsum([0] + [len(p[0]) for p in pieces[:-1]])
            faces = np.concatenate([p[2] + b for p, b in zip(pieces, base)]).astype(np.uint32)
            triangles += len(faces)
            attributes = {"POSITION": put(np.concatenate([p[0] for p in pieces]).astype(np.float32), 34962, 5126, "VEC3", True),
                          "NORMAL": put(np.concatenate([p[1] for p in pieces]).astype(np.float32), 34962, 5126, "VEC3")}
            if len(pieces[0]) > 3:
                attributes["COLOR_0"] = put(np.concatenate([p[3] for p in pieces]).astype(np.uint8), 34962, 5121, "VEC4",
                                            normalized=True)
            primitives.append({"attributes": attributes, "indices": put(faces.reshape(-1), 34963, 5125, "SCALAR"),
                               "material": materials.index(material)})
        out["meshes"].append({"name": name, "primitives": primitives})
        out["nodes"].append({"name": name, "mesh": len(out["meshes"]) - 1, "translation": [float(v) for v in origin]})
        out["nodes"][0]["children"].append(len(out["nodes"]) - 1)

    out["buffers"] = [{"byteLength": offset}]
    text = json.dumps(out, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    body = b"".join(chunks)
    with open(target, "wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, 28 + len(text) + len(body)))
        f.write(struct.pack("<II", len(text), 0x4E4F534A) + text)
        f.write(struct.pack("<II", len(body), 0x004E4942) + body)
    print(f"{len(groups)} nodes, {sum(len(m['primitives']) for m in out['meshes'])} surfaces, {triangles} triangles, "
          f"{(28 + len(text) + len(body)) / 1e6:.1f} MB")
