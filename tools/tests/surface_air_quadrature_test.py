#!/usr/bin/env python3
"""The air in front of the ground: the shader's sampling rule against a converged integral.

Repeats surface_aerial_radiance (assets/shaders/surface_atmosphere.gdshaderinc) with Earth's profile from
data/bodies/earth.json, for rays from nadir to the horizon at several azimuths and heights of the Sun.
"""
import json
from pathlib import Path
import re
import unittest
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
SHADER = (ROOT / "assets/shaders/surface_atmosphere.gdshaderinc").read_text()
OPTICS = json.loads((ROOT / "data/bodies/earth.json").read_text())["atmosphere"]["optics"]
RADIUS = 6371000.0
RAYLEIGH = np.array(OPTICS["rayleigh_scattering"])
MIE = np.array(OPTICS["mie_scattering"])
MIE_EXTINCTION = MIE + np.array(OPTICS["mie_absorption"])
OZONE = np.array(OPTICS["ozone_absorption"])
H_R, H_M = OPTICS["rayleigh_scale_height"], OPTICS["mie_scale_height"]
OZONE_CENTRE, OZONE_HALF = OPTICS["ozone_center_altitude"], OPTICS["ozone_half_width"]
G = OPTICS["mie_anisotropy"]
NODE = np.sqrt(3.0) / 6.0


class View:
    """Rays from one altitude down to the ground, under one Sun."""

    def __init__(self, altitude, sun_degrees, azimuth, rays=28):
        horizon = -np.sqrt(1.0 - (RADIUS / (RADIUS + altitude)) ** 2)
        mu = np.maximum(horizon - (1.0 + horizon) * np.linspace(0, 1, rays) ** 3 - 1e-7, -1.0)
        b = (RADIUS + altitude) * mu
        self.length = -b - np.sqrt(np.maximum(b * b - ((RADIUS + altitude) ** 2 - RADIUS ** 2), 0.0))
        self.origin = np.array([0.0, RADIUS + altitude, 0.0])
        self.ray = np.stack([np.sqrt(1.0 - mu * mu), mu, np.zeros_like(mu)], -1)
        e, a = np.radians(sun_degrees), np.radians(azimuth)
        self.sun = np.array([np.cos(e) * np.cos(a), np.sin(e), np.cos(e) * np.sin(a)])
        m = self.ray @ self.sun
        self.phase_r = (3 * (1 + m * m) / (16 * np.pi))[:, None]
        self.phase_m = (3 * (1 - G * G) * (1 + m * m)
                        / (8 * np.pi * (2 + G * G) * np.maximum(1 + G * G - 2 * G * m, 1e-3) ** 1.5))[:, None]

    def medium(self, t):
        point = self.origin + self.ray * t[:, None]
        r = np.linalg.norm(point, axis=-1)
        h = np.maximum(r - RADIUS, 0.0)
        rho_r, rho_m = np.exp(-h / H_R)[:, None], np.exp(-h / H_M)[:, None]
        rho_o = np.maximum(1 - np.abs(h - OZONE_CENTRE) / OZONE_HALF, 0.0)[:, None]
        mu = point @ self.sun / r
        air_mass = np.minimum(1 / np.maximum(mu + 0.025 * np.exp(-11 * np.maximum(mu, 0)), 0.025), 40)[:, None]
        lit = mu > -np.sqrt(np.maximum(1 - (RADIUS / np.maximum(r, RADIUS)) ** 2, 0))
        solar = np.exp(-(RAYLEIGH * H_R * rho_r + MIE_EXTINCTION * H_M * rho_m + OZONE * OZONE_HALF * rho_o) * air_mass)
        return (RAYLEIGH * rho_r + MIE_EXTINCTION * rho_m + OZONE * rho_o,
                solar * lit[:, None] * (RAYLEIGH * rho_r * self.phase_r + MIE * rho_m * self.phase_m))

    def midpoints(self, count, warp):
        edges = [self.length * (1 - (1 - i / count) ** warp) for i in range(count + 1)]
        depth = np.zeros((len(self.length), 3))
        light = np.zeros_like(depth)
        for t0, t1 in zip(edges[:-1], edges[1:]):
            ds = (t1 - t0)[:, None]
            extinction, source = self.medium((t0 + t1) / 2)
            light += np.exp(-depth - extinction * ds / 2) * source * ds
            depth += extinction * ds
        return self.picture(depth, light)

    def gauss(self, segments):
        step = self.length / segments
        ds = step[:, None]
        depth = np.zeros((len(self.length), 3))
        light = np.zeros_like(depth)
        for i in range(segments):
            ea, sa = self.medium(step * (i + 0.5 - NODE))
            eb, sb = self.medium(step * (i + 0.5 + NODE))
            light += 0.5 * ds * (np.exp(-depth - ds * (ea * 0.25 + eb * (0.25 - NODE))) * sa
                                 + np.exp(-depth - ds * (ea * (0.25 + NODE) + eb * 0.25)) * sb)
            depth += 0.5 * ds * (ea + eb)
        return self.picture(depth, light)

    @staticmethod
    def picture(depth, light):
        return 0.9 * np.exp(-depth) + 20.0 * light  # a mid-grey ground seen through that air


def worst(altitudes, suns, rule):
    errors = []
    for altitude in altitudes:
        for sun in suns:
            for azimuth in (0, 90, 180):
                view = View(altitude, sun, azimuth)
                errors.append(np.abs(rule(view) / view.midpoints(600, 2) - 1).max())
    result = max(errors)
    assert np.isfinite(result)
    return result


class SurfaceAirQuadrature(unittest.TestCase):
    def check(self, altitudes, suns, segments, limit):
        gauss = worst(altitudes, suns, lambda v: v.gauss(segments))
        previous = worst(altitudes, suns, lambda v: v.midpoints(24, 2))
        self.assertLess(gauss, limit)
        self.assertLess(gauss, previous, "the short rule must not be worse than the 24 midpoints it replaced")

    def test_six_samples_below_ten_kilometres(self):
        self.check((5, 1200, 5000, 10000), (3, 12, 50), 3, 0.008)

    def test_ten_samples_below_twenty_five_kilometres(self):
        self.check((10000, 16000, 25000), (8.1, 28, 85), 5, 0.005)

    def test_the_shader_uses_those_rules_and_limits(self):
        for text in ("physical_camera_altitude_m < 10000.0 && sun_up > 0.05", "(end - start) / 3.0", "i < 3;",
                     "physical_camera_altitude_m < 25000.0 && sun_up > 0.14", "(end - start) / 5.0", "i < 5;",
                     "const float NODE = 0.28867513;", "i < 24;"):
            self.assertIn(text, SHADER)
        self.assertRegex(SHADER, re.compile(r"extinction_a \* 0\.25 \+ extinction_b \* \(0\.25 - NODE\)"))
        self.assertRegex(SHADER, re.compile(r"extinction_a \* \(0\.25 \+ NODE\) \+ extinction_b \* 0\.25"))


if __name__ == "__main__":
    unittest.main()
