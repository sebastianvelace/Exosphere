# Pad materials and near-ground transport

> **Corrected on 2026-12-24.** The benchmark below ran on a software renderer. On the integrated
> GPU the variable sample count of the atmosphere loop made the ascent view 2.5 ms slower per frame,
> not faster; the steel and tile changes cost nothing measurable. The loop is replaced, see
> [the measurements](flight15_pad_visuals_2026-12-24.md).

Steel roughness now varies by rolled sheet and across circumferential welds.
Unwrapped pixel footprints control the visibility of seams and grain. The TPS
grid uses half the rectangular lattice period on both axes, including √3/2
vertically. Its continuous footprint controls joint and replacement-tile detail.
Neither material adds a texture fetch, light or draw pass.

Short daylight camera-to-ground paths below 0.2 Mie scale heights and shorter
than a Rayleigh scale height use six midpoint samples. For a linear height
change of 240 m in an exponential atmosphere with H = 1200 m, the relative
density integral error is 1 − x/(2 sinh(x/2)) = 0.00463%, x = 240/(6 H).
This estimates density only. It does not bound LUT or final radiance errors.
Twilight, long paths and elevated views retain the original 24 samples.

## Pad measurement

Run `bash tools/perf/renderer_benchmark.sh --mode pad --run-id NAME --out-dir /tmp/NAME`
with no concurrent simulations. Each run used 50 samples at 1920×1080 under
Xvfb with the OpenGL compatibility renderer.

| Run | Median ms | p95 ms | p99 ms | Wall s |
| --- | ---: | ---: | ---: | ---: |
| windStatic17, original | 1829 | 2202 | 5485 | 116.40 |
| windVisual17, first changed run | 1358 | 4217 | 8018 | 94.50 |
| windWarm17, repeat | 1553 | 1939 | 5144 | 104.23 |

Both changed runs finished faster. Tail latency regressed on the first run.
These short software-rendered runs do not isolate compilation cost or predict
hardware GPU performance, other cameras, or full-mission frame pacing.
