# Shared cloud layer (2026-12-25)

During the ascent the volumetric clouds took most of the frame on an integrated GPU. From T+30 to T+76 s the
GPU now needs 28–39 % of the time it needed before, and the picture stays the same to the eye. Presentation
only: no simulation code changed.

![Before (left) and after (right) at T+10, 30, 60 and 76 s](cloud_layer_2026-12-25.jpg)

## Where the time went

Main view, p50 GPU ms with one part switched off at a time:

| Part off | T+30 s, 1.9 km | T+60 s, 8.3 km | T+90 s, 19.4 km |
| --- | ---: | ---: | ---: |
| None | 103.96 | 139.41 | 84.25 |
| Clouds, air and cloud shadow of the globe | 73.51 | 88.66 | 22.25 |
| The same three on the local ground patch | 60.44 | 72.83 | 84.49 |
| Sky | 88.41 | 132.03 | 74.63 |
| Clouds in front of the hull | 103.89 | 139.50 | 84.16 |

The globe and the ground patch each integrated the same clouds at every pixel. Below 12 km the patch is
opaque, so nearly all of the globe's work was hidden.

## What changed

- `CloudLayer` draws the clouds in front of the Earth once per frame into a linear HDR texture, and the
  globe and the patch read it. The side of the layer is 0.5 of the 3D buffer in the integrated preset and
  1.0 in the quality preset (`GraphicsSettings.CloudLayerScale`). The integral is the one the surfaces used.
- The globe skips clouds, air and cloud shadow where the opaque patch covers it
  (`ground_cover_radius_m`, 0 unless the patch is fully opaque). It draws those pixels 1 % farther away:
  near the horizon the rounding of depth would otherwise let bare globe through in patches.
- The sky skips clouds more than 0.025 below the limb (in sine of elevation), behind the globe.
- `cloud_field.gdshaderinc` evaluates the local cloud top first and stops when nothing is left.

The Compatibility renderer has no layer and keeps the integral in each material. So does any material until
the layer holds its first image, and any `cloud_amount` below 1.

## Measurements

AMD Radeon Graphics (RADV RENOIR), Vulkan, Forward+, 1920×1080, clock stopped at each point. GPU time of the
main view plus the layer, integrated preset, 25–30 frames per value, one run:

| Point | p50 ms | p95 ms | p99 ms | Layer, p50 ms |
| --- | ---: | ---: | ---: | ---: |
| T+10 s, 0.2 km | 20.51 → 15.51 | 20.79 → 15.83 | 20.80 → 16.00 | 0.46 |
| T+30 s, 1.9 km | 86.93 → 33.71 | 88.97 → 34.66 | 89.18 → 34.72 | 7.27 |
| T+60 s, 8.3 km | 133.84 → **40.12** | 138.08 → 40.54 | 138.17 → 40.96 | 12.97 |
| T+76 s, 13.7 km | 175.18 → **48.76** | 180.62 → 49.92 | 180.86 → 50.02 | 17.49 |

At T+95 s (21.6 km) the whole frame went from 86.77 to 39.77 ms at p50. That run came before the 1 % depth
step, which does not act above 12 km.

Whole frame from fixed cameras above the pad, 12 frames per value:

| Camera | Integrated, ms | Quality, ms |
| --- | ---: | ---: |
| 0.3 km away | 47.2 → 41.8 | – |
| 5.6 km away | 124.9 → 60.4 | 289.3 → 172.4 |
| 34 km away | 59.8 → 40.4 | – |
| 420 km away | 154.8 → 70.4 | 368.3 → 323.8 |
| 5.6 km away, Kennedy | 188.6 → 75.1 | – |

Cold start with empty Godot and Mesa caches, first 40 frames: 8.90 s before and 8.97 s after, one run each.

## Picture

Difference between both versions on the 0–255 scale, largest channel of each pixel:

| View | Mean | p99 |
| --- | ---: | ---: |
| Ascent, T+10 / 30 / 60 / 76 s | 0.00 / 0.35 / 0.34 / 0.39 | 0 / 5 / 7 / 8 |
| 420 km away, integrated / quality | 1.36 / 0.40 | 16 / 4 |
| Low camera towards the horizon, Starbase / Kennedy | 0.00 / 0.00 | 0 / 0 |
| Compatibility renderer | 0.00 | 0 |

A camera that turns 4° per frame gives the same image as a still one, so the layer does not lag.

## Limits

- One GPU and one resolution. No claim for others.
- In the integrated preset clouds a few pixels wide look softer, mostly from orbital distances. Their dotted
  edges near the horizon are smoother too.
- The tables above come from a virtual display, because the monitor was off. The GPU drew every frame, but
  whole-frame times include a copy of about 14 ms. The GPU times at T+60 s are within 4 % of the
  ones taken on the monitor.
- The quality preset still takes 172–324 ms on this integrated GPU.
- The catch view was not measured again. The patch is opaque there, as in the views near the pad.
- `tools/tests/cloud_layer_contract_test.sh` guards the structure, not the times.
