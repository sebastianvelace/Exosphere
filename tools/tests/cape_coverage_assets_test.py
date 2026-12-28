#!/usr/bin/env python3
"""The Cape photographs: coverage of every pad, true proportions, and open sea left to the ocean."""
import json
from pathlib import Path
import sys
import unittest
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
from build_starbase_context_assets import metric_size  # noqa: E402

MANIFEST = json.loads((ROOT / "data/launch_sites/kennedy_terrain.json").read_text())


def mask_around(layer: str, bounds: str, latitude: float, longitude: float, radius: int = 6) -> np.ndarray:
    image = np.asarray(Image.open(ROOT / MANIFEST[layer]["mask_file"]))
    box = MANIFEST[bounds]
    x = int((longitude - box["west"]) / (box["east"] - box["west"]) * image.shape[1])
    y = int((box["north"] - latitude) / (box["north"] - box["south"]) * image.shape[0])
    return image[y - radius:y + radius + 1, x - radius:x + radius + 1]


class CapeCoverageTests(unittest.TestCase):
    def test_every_cape_pad_stands_on_the_wide_photograph(self):
        pads = sorted((ROOT / "data/launch_sites").glob("cape_canaveral_lc*.json"))
        self.assertGreaterEqual(len(pads), 4)
        for path in [*pads, ROOT / "data/launch_sites/kennedy.json"]:
            pad = json.loads(path.read_text())
            around = mask_around("macro_ortho", "macro_bbox_wgs84", pad["latitude"], pad["longitude"])
            self.assertEqual(255, around.min(), path.name)

    def test_kennedy_stands_on_the_fine_photograph(self):
        center = MANIFEST["center"]
        self.assertEqual(255, mask_around("ortho", "bbox_wgs84", center["latitude"], center["longitude"]).min())

    def test_open_sea_is_left_to_the_ocean_and_the_lagoon_is_not(self):
        self.assertEqual(0, mask_around("macro_ortho", "macro_bbox_wgs84", 28.60, -80.45).max())
        self.assertEqual(255, mask_around("macro_ortho", "macro_bbox_wgs84", 28.52, -80.76).min())  # Indian River

    def test_photographed_sea_ends_without_a_straight_edge(self):
        mask = np.asarray(Image.open(ROOT / MANIFEST["ortho"]["mask_file"])).astype(int)
        self.assertEqual(0, mask[-1, -1])
        # South-east of the tile, where the photographs stop 1 km from the beach.
        self.assertLessEqual(np.abs(np.diff(mask[3700:3900, 3600:], axis=1)).max(), 3)

    def test_rasters_keep_the_proportions_of_the_ground(self):
        for layer, bounds in (("ortho", "bbox_wgs84"), ("macro_ortho", "macro_bbox_wgs84")):
            self.assertEqual(metric_size(MANIFEST[bounds], MANIFEST["center"]["latitude"]),
                             MANIFEST[layer]["runtime_size_m"])


if __name__ == "__main__":
    unittest.main()
