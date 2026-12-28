#!/usr/bin/env python3
"""Rebuild the Cape Canaveral coverage masks and raster sizes from the shipped NAIP images.

No downloads. The first masks were wide blurs that hid most of the measured coast, and the rasters
were drawn as squares although half a degree of longitude is shorter than half a degree of latitude.
"""
from __future__ import annotations
import argparse
import json
from pathlib import Path
import numpy as np
from PIL import Image
from scipy.ndimage import binary_dilation, binary_erosion, binary_propagation, label
from build_starbase_context_assets import metric_size, rebuild_mask

LAYERS = [("ortho", "elevation", "bbox_wgs84", 12), ("macro_ortho", "macro_elevation", "macro_bbox_wgs84", 24)]
SEA_LEVEL_M = 0.45      # still water in the 3DEP rasters, with its waves and noise
SEA_EDGE_M = 1000.0      # width over which a strip of photographed sea ends
CHANNEL_M = 150.0       # inlets narrower than this do not turn the lagoons into sea


def border_fill(image: Path) -> np.ndarray:
    """The provider paints missing photographs with one flat colour, the commonest one on the border."""
    rgb = np.array(Image.open(image).convert("RGB"))
    colours, counts = np.unique(
        np.concatenate([rgb[0], rgb[-1], rgb[:, 0], rgb[:, -1]]), axis=0, return_counts=True)
    return colours[counts.argmax()]


def open_sea(elevation: dict, root: Path, size_m: list[float]) -> np.ndarray:
    """Atlantic pixels: at sea level, or never surveyed, and connected to the eastern border."""
    raw = np.array(Image.open(root / elevation["file"])).astype(float) / 65535.0
    low, high = elevation["height_min_m"], elevation["height_max_m"]
    height = low + (high - low) * raw
    water = (height < SEA_LEVEL_M) | (np.abs(height - elevation["reference_m"]) < 0.002)
    specks, _ = label(~water)
    water |= np.bincount(specks.ravel())[specks] < 60
    radius = max(1, round(0.5 * CHANNEL_M / (size_m[0] / water.shape[1])))
    # The erosion also retires the border, or the sea would walk along it around the barrier island.
    core = binary_erosion(water, iterations=radius)
    seed = np.zeros_like(core)
    seed[:, -1 - radius] = core[:, -1 - radius]
    # A square step reaches the corner that the erosion retired, or it would count as a shore.
    return binary_dilation(binary_propagation(seed, mask=core), np.ones((3, 3)), iterations=radius) & water


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    root = parser.parse_args().root
    path = root / "data/launch_sites/kennedy_terrain.json"
    manifest = json.loads(path.read_text())
    for key, elevation, bounds, feather in LAYERS:
        entry = manifest[key]
        entry["runtime_size_m"] = metric_size(manifest[bounds], manifest["center"]["latitude"])
        # Open sea hands over to the continuous ocean by distance from the shore, so the straight
        # edges of the photographed strips do not show.
        size = Image.open(root / entry["file"]).size
        sea = np.array(Image.fromarray(open_sea(manifest[elevation], root, entry["runtime_size_m"])).resize(size))
        entry["mask_preparation"] = rebuild_mask(
            root / entry["file"], root / entry["mask_file"], feather, entry["runtime_size_m"], sea,
            border_fill(root / entry["file"]), tolerance=4, sea_edge_m=SEA_EDGE_M)
    note = "runtime_size_m is the raster georeference; runtime_extent_m is retained for compatibility only."
    if note not in manifest["notes"]:
        manifest["notes"].append(note)
    path.write_text(json.dumps(manifest, indent=2) + "\n")


if __name__ == "__main__":
    main()
