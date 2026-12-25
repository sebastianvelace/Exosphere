# Flight 15 pad: visible slabs, sharper ground, cheaper atmosphere

Presentation only. No flight code, data or tolerance changes with it.

![Pad before (left) and after (right), same cameras](flight15_pad_visuals_2026-12-24.jpg)

## What was wrong

| Seen from the pad and catch cameras | Cause | Change |
| --- | --- | --- |
| Slabs torn into triangles, tanks and road marks floating on the aerial photograph | The ground overlay was pulled 1.5 m towards the camera to win over the globe. Looking down, that lifts it above everything built at grade. | The overlay lies a constant 5 cm above the globe, at least 5·10⁻⁵ of the camera altitude so the depth buffer separates them. |
| Roads and aprons covered by the ground | Their shader wrote `ALPHA`, which put them in the transparent pass without depth. | An opaque shader. The one skirt that dissolves keeps the transparent variant, `launch_surface_fade.gdshader`. |
| Streaked asphalt | The grain used render world coordinates. Their origin follows the vessel and their Y axis is not the local vertical. | The grain is fixed to the plane of each slab. |
| Corrugated cladding used as ground | The support fills had the wall material. | A graded caliche surface as bright as the yard in the NAIP photograph. |
| Highway marks beside the road | The road turns 5°, the marks did not. | The marks follow the road. |
| Fine stripes on every sunlit face | Shadow acne: normal bias 0.45. | Bias 1.0. Contact shadows stay attached. |
| Kennedy and LC-36: apron, road and pad deck buried in green | The wetland skirt was 20 cm above the apron. | The skirt lies 5 cm under it. |
| Blurred ground | The photograph resolves 2.4 m per pixel. | Procedural grain at 2.6 and 0.7 m. It averages to the photograph and fades before it is finer than two pixels. **It is not measured detail.** |

## Cost

Two changes pay for the rest:

- `surface_atmosphere.gdshaderinc` integrates 6 samples by day for cameras below 1200 m and paths up to
  28 km, and 24 elsewhere, each in a loop of constant length. The variable count introduced on
  2026-12-17 was slower than the 24 samples it replaced.
- `earth_ground.gdshader` skips thirteen noise fields where imagery covers the ground completely.

Against 4000 samples in double precision, six stay within 0.16 % of the converged radiance of a sunlit
ground (sun above 2.9°, camera up to 1200 m, path up to 30 km). One step of an 8-bit display is 0.4 %.
In the ascent view 99.98 % of the pixels change by at most one step.

## Measurements

AMD Radeon Graphics (RADV RENOIR), Vulkan Forward+, 1920×1080, Integrated GPU preset, native X11,
nothing else running. `tools/perf/shader_ab_probe.gd` freezes one scene and alternates the two versions
in one process, in the order a b, b a. 90 samples after 30 warm-up frames per turn.

| Scene | Compared | Samples | GPU p50 (ms) | p95 | p99 |
| --- | --- | ---: | ---: | ---: | ---: |
| Ascent, T+10 s | Same version twice (noise) | 720 | 46.33 → 46.30 | 48.03 → 48.06 | 48.68 → 48.73 |
| Ascent, T+10 s | **Whole change** | 720 | **49.62 → 27.51** | 56.71 → 30.86 | 58.86 → 32.67 |
| Ascent, T+10 s | Ground and slab shaders only | 720 | 31.91 → 29.56 | 33.90 → 31.57 | 35.56 → 33.88 |
| Ascent, T+10 s | Atmosphere only | 720 | 46.30 → 27.40 | 47.95 → 28.45 | 48.54 → 28.74 |
| Ascent, T+60 s, 8.6 km | Whole change | 540 | 164.61 → 161.82 | 171.13 → 167.85 | 175.95 → 171.14 |
| Catch, ship on the arms | Whole change | 540 | 33.68 → 30.97 | 34.83 → 31.55 | 36.03 → 32.56 |

The change of 2026-12-17, each part alone at T+10 s: steel 46.51 → 46.55, tiles 46.58 → 46.54,
atmosphere 44.36 → 46.90 ms.

Compare the two columns of one row, not the rows: the base level moves with the temperature of the chip.
Draw calls differ by at most 21 in about 3000. The materials, colours and shadow bias set from C# are the
same in both columns, so their own cost is not in the table.

Cold compilation, with the Godot and Mesa caches empty: the two frames that first use the shaders take
2454 ms with the old ones and 2157 ms with the new ones, one run each. Later switches take 100–330 ms.
Those runs swap which version belongs to the tree, and the gap stays: 46.78 against 26.07 ms at p50.

## Limits

- One GPU and one resolution. No claim for others.
- At 8.6 km the volumetric clouds take the frame to 165 ms, with or without this change. Addressed later in
  [cloud_layer_2026-12-25.md](cloud_layer_2026-12-25.md).
- On Kennedy and LC-36 the skirt still covers the photograph from low cameras. LC-36 has no imagery of
  its own and its ground is white. Both were so before.
- The deluge steam shows square tiles up close, as before.
- The slabs follow `LaunchComplexSpec`, not the photograph under them, so the two layouts do not
  coincide. One support building stands on the access road.
