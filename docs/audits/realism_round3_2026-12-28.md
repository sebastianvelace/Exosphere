# Realism round 3 (2026-12-28)

Three work trees: Cape missions, numerics, and sky and lunar ground. The weekly quota ran out before the second half of each track, so
parachutes and entry, and power and radio, are written but not compiled; they are not in the repository.
The dated flights of Apollo 8 and Apollo 11 are in [`apollo_lunar_targets_2026-12-28.md`](apollo_lunar_targets_2026-12-28.md).

## Flight and time

| Criterion | Before | Now | Test |
| --- | --- | --- | --- |
| Same flight at 30, 60 and 144 frames per second (`numerics-3`) | 1,658 m apart after 480 s | identical | `FrameRateIndependenceTests` |
| Translunar coast at x1 and x100 for 30 min (`orbit-1`) | 50 to 200 m apart | 0.5 mm | `WarpForceParityTests` |
| Map burn centred on its node (`numerics-4`) | 78 min early on a near-circular orbit | 1.0 s, the start-up of the engine | `ManeuverBurnTests` |
| 100 m/s burn at x1 and x10 (`numerics-5`) | 1.4 km of apoapsis apart | 0.02 m/s, 0.08 km | `ManeuverBurnTests` |
| Destroyed craft (`numerics-7`) | stopped in space | within 4.5 m of a fall with drag over 583 km | `WreckFallTests` |

- The game simulates whole frames of 1/60 s whatever the display shows. There is no interpolation between them.
- A burn of 1,500 m/s differs by 0.56 km between x1 and x10. The criterion names 100 m/s.
- An idle craft in orbit with SAS on warps to x100, with a pointing hold to x50. `numerics-6` asks x100 for both and stays open.
- The turn rate, the settling time and the pointing limits of `ManeuverBurn` are choices of this project, not data.

## Mercury and Gemini

Redstone, Atlas and Titan fly with one controller, `FlownAscentController`, in their missions and in free flight. Before, [G] and [L] lost
all three in free flight.

Flown in the game with [L] and no other input:

| Event | Flown | Game |
| --- | --- | --- |
| Freedom 7 apogee | 187.5 km | 185.9 km |
| Freedom 7 cutoff, separation, retros, pack off | 142.0, 152.5, 315, 375 s | 142.0, 152.5, 315.0, 375.0 s |
| Freedom 7 splashdown | 922 s | 962.6 s, 21 km away |
| Friendship 7 orbit | 161 × 261 km | 160.7 × 264.7 km (bench), apogee 256.5 km |
| Friendship 7 splashdown | 17,723 s | 17,780 s, 77 km away |
| Gemini 8 cutoff | 337.5 s | 335.4 s |
| Gemini 8 docking | 23,596 s | 23,626 s |
| Gemini 8 splashdown | 38,486 s | about 80 s late, 514 km away |

- **Fitted values.** The final pitch of Redstone was fitted to its apogee, the pitch-over of Atlas and Titan to the propellant left at cutoff, the
  heading of LC-5 to the landing bearing, the retro impulse of Mercury to the landing of MA-6, and the distance of the Agena to the
  hour of the rendezvous. Those results are not independent evidence. All of them have records in
  `data/provenance/mercury_gemini_ascents_2026.json`.
- **Retrofire of Friendship 7 (`missions-5`).** The criterion asks for 550 ft/s. The published weights allow at most 448 ft/s and the motors gave
  1,000 lbf for 10 s each, so the three numbers cannot all be right. The simulation flies 434 ft/s and the criterion stays open until a primary
  source settles it.
- The Agena still starts in orbit at the liftoff of Gemini 8. The failures of Friendship 7 are still text.
- Some event times come from secondary sources, because the NTRS reports did not open.

## Names and events on the display

`FlightEventObserver` reads ignitions, cutoffs, separations, jettisons and the peak of dynamic pressure from the vehicle; the log and the
phase label use the `callout_name` of its parts. Before, every rocket flew an ASCENT / SUPER HEAVY, Freedom 7 announced a SHIP
IGNITION with no engine lit, and max-Q was a threshold of 30 kPa. The ten events of Apollo 11 appear within 2 s of NASA SP-4029
(`FlightEventObserverTests`). Seven vehicles were read in the game, and none shows the name of another. The caution for dynamic
pressure still uses 35 kPa for every vehicle and sounds on a nominal Atlas (`crew-5`).

## Sky and ground

| Criterion | Before | Now | Evidence |
| --- | --- | --- | --- |
| Stars at their catalogue places (`space-5`) | mirrored and 96° off | 18 bright stars within 0.083° | `StarMapTests` |
| Night side of the Earth (`space-9`) | land at 12 to 33 % of its colour | 0.78 % of daylight under a full Moon | `NightIlluminationTests` |
| Lunar ground (`space-7`) | smooth | craters from 0.25 m with the published size law, shadows right within 1.5 m | `LunarReliefTests` |
| Lunar dust (`effects-9`) | burned to white | brightest pixel 151 of 255; starts at 43.5 m, ends with the engine | `SurfaceDustTests` |
| Size of the Earth from 5,000 to 372,600 km (`space-1`) | not measured | within 0.62 % | measured in pictures |
| Mars sky and sunset (`space-8`) | not measured | red over blue at least 2.6 by day; blue only within 6.2° of the setting Sun | measured in pictures |
| Drawn Sun (`space-3`, open) | 28° high at every hour | 0.004° off above 60 km; blended with the pad light below | `PadDaylightTests` |

- The physics still sees a smooth Moon. The drawn craters leave the touchdown point free.
- One factor of 3,600 stands for the long exposure of a night picture. It is a choice.
- The three measurements in pictures were made on the integrated GPU; their script is not in the repository.

## Defects found while integrating

- Controllers state their phase in every step, and each statement went into the save. A flight to the Moon left a file of 8.7 MB, and the entry sound
  started again in every step. Only a change counts now.
- After separation the game lit the retros of a free Mercury as if they were the next stage.
- The thrust of the Titan second stage at sea level did not match its propellant flow.

## Checks

2,422 fast tests, the slow physics and lunar classes, the Flight 14 segments and 72 contracts pass on the merged tree. The Flight 15 catch
flown from the menu is verified. The ten launchers of the free-flight menu, each with [L] and no other input:

| Vehicle | Result |
| --- | --- |
| Falcon 9, standard and extended fairing | 152.9 × 192 km |
| New Glenn | 152.9 × 203 km |
| Saturn V AS-503 and AS-506 | 183 × 195 and 185 × 196 km |
| Starship Flight 7 and Flight 12 | 149 × 166 and 147 × 165 km |
| Titan II with Gemini 8 | 162.6 × 271.7 km |
| Atlas with Friendship 7 | 162.4 × 267.5 km |
| Redstone with Freedom 7 | its arc: 188 km high, down under parachutes |

Heights are above a sphere of 6,371 km. On the Moon, at the landing place of Eagle, the integrated GPU needs 39.1 ms per frame on the virtual
screen, against 38.7 ms before the new ground.
