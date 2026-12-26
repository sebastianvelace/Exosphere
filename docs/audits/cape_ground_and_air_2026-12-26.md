# Cape ground, smooth sky and cheaper air (2026-12-26)

Presentation only: no flight code changed. This closes the limits listed in the
[cameras and picture pass](visual_pass_2026-12-25.md).

![Before (left) and after (right): LC-5, LC-36 and LC-39A](cape_ground_2026-12-26.jpg)

## What changed

- **Real ground on every Cape pad.** LC-5, LC-14, LC-19 and LC-36 stood on plain white: the shader took an
  unbound coverage mask as full coverage. The 49 × 55 km NAIP photograph already in the repository covers all
  of them, so they now use it, with 3DEP heights, and the mask defaults to no coverage. `runtime_size_m` holds
  the true size of each raster. The masks were rebuilt from the surveyed height, so the sea belongs to the
  ocean and the lagoons to the photograph (`tools/build_cape_terrain_assets.py`).
- **The pad yard** is pale concrete that fades into the photograph. At LC-39A a dark green disc hid it.
- **No contour lines in the sky.** The bands seen through the telephoto were single 8-bit steps, not clouds.
  The viewport now dithers its output.
- **Air in front of the ground.** The haze between camera and ground used 24 samples per pixel above 1.2 km.
  A two-point Gauss rule needs six below 10 km and ten below 25 km by day, and lands closer to the converged
  integral. Higher up, and with the Sun near the horizon, the 24 samples remain.
- **The haze ends at the real surface.** The ground mesh sags under the sphere between vertices, so near the
  horizon its haze ran on for kilometres underground: up to 4 levels of 255 too bright or too dark.
- **Flight 14 display** in Spanish and English, with its controls in the left column like Flight 15. A button
  appears once it can do something.

## Measurements

AMD Radeon Graphics (RADV RENOIR), Vulkan, Forward+, 1920×1080, chase view, clock of the game stopped, versions
alternating in one process. The GPU halves its clock with load, so each pair shares its clock.

| Point | Clock | Main view, p50 ms | Cloud layer, p50 ms |
| --- | --- | ---: | ---: |
| T+34 s, 2.8 km, integrated | 2000 MHz | 28.5 → 21.6 | 7.6 → 6.9 |
| T+34 s, 2.8 km, integrated | 716 MHz | 73.1 → 54.3 | 21.1 → 19.4 |
| T+66 s, 10 km, integrated | 2000 MHz | 27.3 → 22.3 | 13.7 → 13.3 |

Distance to a converged integral (80 samples), 0–255 scale, vehicle and plume left out:

| Point | Before, mean / worst patch | After, mean / worst patch |
| --- | ---: | ---: |
| T+34 s | 0.105 / 4.0 | 0.001 / 0.5 |
| T+66 s | 0.144 / 5.9 | 0.012 / 4.9 |

The dither changed no frame time that could be measured. The quality preset takes 83 ms at T+34 s and 160 ms at
T+66 s at the higher clock: 31 and 107 ms of that are its full resolution cloud layer, 13 ms its screen effects
and 13 ms the sky. A layer at 70 % halves its cost but softens cloud edges (5 levels at the 99th percentile),
so it stays.

## Checks

- Both builds without warnings. All 68 commands of `tools/contract_checks.sh`, which now include the Cape
  terrain contract, both coverage tests and `surface_air_quadrature_test.py`.
- 456 unit tests: display, cameras, visual rules, atmosphere, provenance, fidelity gates and catch, without the
  slow classes. The full suite was not run.
- Scene loads, the launch cases of Flights 14 and 15, the Spanish menu, and the tower catch from the menu.

## Limits

- One GPU and one resolution. Cold shader compilation was not measured.
- The 13.5 m/px photograph is soft at walking distance from LC-5, LC-14, LC-19 and LC-36.
- The service towers of the conventional pads are plain slabs and their access road ends abruptly.
- The diagnostic codes that stop a guided flight are still shown as they are, in English.
