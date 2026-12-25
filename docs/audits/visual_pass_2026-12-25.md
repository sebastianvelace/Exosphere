# Cameras, picture and interface pass (2026-12-25)

The game got new cameras with an automatic director, a warmer and cleaner picture, a rebuilt cabin, and one
visual language for the flight display and the main menu. Presentation only: the vehicle flies as before. The
one change in `ExosphereSimulation` besides the camera and vapour rules is how the display reads the propellant reserve.

![Before (left) and after (right): main menu, ascent, entry, cabin](visual_pass_2026-12-25.jpg)

## Cameras

`[C]` steps through five views: chase, ground, hull, cabin and automatic direction. A caption names each one.

- **Ground**: a tracking telephoto 1.9 km from the pad, on the sunlit side. Its lens follows the apparent
  length of the vehicle, so the framing holds while it flies away, up to 60 km of range.
- **Hull**: bolted to the vehicle, looking down at the flaps, the engines and the ground.
- **Cabin**: new shell, window and one curved console with instruments that can be read from the seat.
- **Automatic direction**: cuts between chase, ground and hull by altitude, climb or descent, and staging. A
  shot lasts at least 7 s unless the vehicle leaves the range of the ground camera, or stages or deploys
  payload, which always go to the chase view. Guided explorations and the catch chapter start with it, and any
  camera input hands the view to the player.

Globe, ground patch and sky are computed before the camera moves, and the sky only 12 times per second. That
lag is invisible while the camera glides, but a cut showed one frame of ground at the old place and up to 83 ms
of the old horizon. On the frame of a cut they are now computed again once the camera is in place.

The chase lens went from 75° to 50°, which keeps the proportions of the vehicle, and the frame leaves room for
the instrument band. The rules are in `BroadcastCamera` (no Godot dependency, unit tested) and the optics in
`CameraController.Views.cs`. The tracking sway is off with the reduced motion setting.

## Picture

- Flames have a warm core in dense air. A lone engine in a landing burn was almost invisible at 28 % throttle,
  because its opacity fell in proportion to throttle.
- Bloom in daylight comes only from flames and glints, with a light contrast grade in the tonemap pass.
- A cone of condensed vapour forms behind the shoulder of the vehicle near Mach 1 in the humid lower
  atmosphere. When it forms and its shape are estimated by eye from what launch footage shows, not from a
  condensation model (`VaporCone`, unit tested). It costs one draw call and no measurable GPU time.
- The cloud layer marches with sixteen offsets in a 4×4 pattern and averages them when it is read. That
  removes the stripes that long steps drew beside the vehicle.

## Interface

- Text sits on soft shades instead of boxes. Player-facing flight text is in English and neutral Spanish.
- The descent display has an altimeter, speeds, load and heat shield in the same two columns as the ascent
  one. Before, the thermal panel overlapped the systems panel.
- The main menu gives the mission the left half and the Earth the right one. Secondary actions are rows.

## Defects found on the way

- **Navball heading.** The ball measured north from the +Y axis instead of the rotation axis of the body, so
  it disagreed with the heading in the panels.
- **False fuel alarm.** On the way to the tower the display compared the landing propellant with the full main
  tanks, and showed a critical reserve at 1 %. In a controlled descent the reserve is now measured against
  the header tanks. The alarm still works at the same 12 % limit.
- **Glowing ring on the pad.** The old condensation ring used the speed about the centre of the Earth, which
  the rotation alone raises above its threshold. Every vehicle stood on the pad inside a bright ring. The
  vapour cone that replaces it reads the air data of the flight display.
- **Mission clock in the event log.** Lift-off is now logged at 00:00:00.
- **Spent stage.** A discarded booster showed its engines as failed. They now show as off.

## Measurements

AMD Radeon Graphics (RADV RENOIR), Vulkan, Forward+, 1920×1080, integrated preset, against `95fe265`. GPU
time of the main view plus the cloud layer, clock of the game stopped at each point, blocks of 40 frames.
This GPU changes its own clock with load and heat, which doubles the time of the same scene, so only the
blocks that ran at 2000 MHz from start to end count. Each value has one to eight of them: p50 is their median,
p95 and p99 the worst. T+10 and T+30 s come from two runs per version in alternating order, the rest from one.

Same chase camera and lens in both versions:

| Point | p50 ms | p95 ms | p99 ms |
| --- | ---: | ---: | ---: |
| T+10 s, 0.3 km | 22.6 → 22.9 | 23.0 → 23.4 | 23.2 → 23.4 |
| T+30 s, 2.0 km | 34.8 → 35.1 | 35.2 → 35.7 | 35.4 → 35.7 |
| T+60 s, 8.5 km | 47.0 → 40.9 | 48.0 → 41.3 | 48.1 → 41.4 |
| T+76 s, 14.0 km | 53.1 → 49.5 | 54.0 → 50.5 | 54.1 → 50.5 |

What the game shows by itself at that moment. The cameras differ, so this compares what the player pays, not
the same picture:

| Point | View now | p50 ms | p95 ms | p99 ms |
| --- | --- | ---: | ---: | ---: |
| T+10 s | Chase | 15.3 → 16.1 | 15.7 → 16.5 | 15.7 → 16.5 |
| T+60 s | Ground | 46.1 → 33.1 | 47.2 → 33.2 | 47.4 → 33.2 |
| Caught on the tower | Chase | 18.6 → 23.5 | 19.1 → 24.0 | 19.1 → 24.2 |

The tower view costs more because the new framing is wider and shows the arms, the horizon and more of the
site. Before, it cut the ship at the arms.

First frame after a cut at T+60 s, against the next one, for ground, chase, hull and cabin in turn: mean
difference 0.07–0.78 on the 0–255 scale. The old ground and horizon no longer show.

## Checks

- Both builds: 0 warnings, 0 errors. All 64 commands of `tools/contract_checks.sh` pass.
- 319 unit tests pass: display, cameras, visual rules, provenance, fidelity gates and catch, without the slow
  classes. The full suite was not run, because the flight code did not change.
- Scene loads: main menu, flight and construction, without errors.
- `tools/menu_quick_check.py`: menu, pause, training and launch cases, and the flight display of the ten
  launchers. Two expectations were out of date and also failed on `95fe265`: the number of Gemini 8 stage
  boards, and the restart path of Flight 14, which now asks for confirmation.
- `CAPTURE_MENU_MODAL=flight15catchverify` at 60 frames per second: caught on both pins, limits not exceeded.
- The vapour cone, on the same paused frame at T+53 s: 44.3 ms with and without it.
- Not measured: cold shader compilation, and the quality preset after this pass.

## Limits

- One GPU and one resolution. No claim for others.
- The sky draws its own clouds at a quarter of the resolution. Through the ground telephoto they show faint
  horizontal bands.
- The quality preset is still too slow for this integrated GPU.
- Some texts of the Flight 14 exploration remain in English.
- LC-36 has no ground imagery.
- Up to T+30 s the same picture costs about 1 % more at p50.
- From T+30 s on, the chase view still takes 35–50 ms on this GPU, below 30 frames per second.
