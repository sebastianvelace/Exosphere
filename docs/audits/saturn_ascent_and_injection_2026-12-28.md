# Saturn V ascent and translunar injection (2026-12-28)

Round 2 found that Apollo 11 could not reach the Moon in the game: the S-IVB turned at 0.4 to 0.6 rad/s during the
injection and ran out of oxygen. Both lunar missions now complete the burn, in the tests and in the game.

## Causes

1. **An unsourced limit on the J-2 gimbal.** The model allowed 6 deg/s² of angular acceleration. The engine answered so late
   that the attitude loop fed the oxygen slosh instead of damping it, and the stack tumbled. The Saturn V actuators now follow the
   measured second-order response of NASA TN D-5869, figure 28.
2. **Wrong mixture ratios.** The engine parts burned 5.0 where the S-II flew 5.5. The S-II dropped 13.6 t of oxygen, and
   the S-IVB used its own propellant to make up the speed.
3. **Loads, weights and times that were not the flown ones**, listed in `docs/physics/PHYSICS_MODEL.md`: stage weights, start
   sequences, 6.7 s of thrust before release, growth of the F-1 flow, and the late mixture step of the S-II.

## Flight against simulation

Flight values: NASA SP-4029, Ascent Data, Launch Vehicle Propellant Usage and Ground Ignition Weights. Test:
`SaturnVFlownAscentTests`, on each mission's date and winds.

| | AS-506 flight | AS-506 sim | AS-503 flight | AS-503 sim |
|---|---|---|---|---|
| Mach 1 (s) | 66.3 | 66.8 | 61.5 | 61.1 |
| Maximum q (kPa) | 35.2 | 34.1 | 37.2 | 36.9 |
| Maximum q (s) | 83.0 | 78.6 | 78.9 | 73.8 |
| S-IC cutoff (s) | 161.6 | 163.0 | 153.8 | 154.7 |
| S-IC speed over the ground (m/s) | 2,403 | 2,402 | 2,355 | 2,345 |
| S-II cutoff (s) | 548.2 | 548.2 | 524.0 | 524.0 |
| S-II speed over the ground (m/s) | 6,516 | 6,506 | 6,422 | 6,382 |
| S-II cutoff altitude (km) | 187.3 | 191.2 | 191.5 | 191.4 |
| S-IVB first cutoff (s) | 699.3 | 701.8 | 685.0 | 691.3 |
| S-IVB propellant in orbit (t) | 75.7 | 75.4 | 73.9 | 72.4 |
| Injection burn (s) | 346.8 | 341.3 | 317.7 | 319.0 |

Fitted to the flight: the F-1 flow growth (from the largest S-IC acceleration), the S-IC cutoff residuals and the event
times of the schedule. The pitch-over of each vehicle was calibrated earlier. The other rows are results.

In the game the injection burned 340.6 s on Apollo 11 and 318.6 s on Apollo 8, both to the planned cutoff. The count lights
the F-1s 6.4 s (Apollo 11) or 6.6 s (Apollo 8) before zero, and the arms let go 0.3 s after it.

## Free flight

The generic [G] lost every Saturn V: it knew neither the event times nor the mixture step, and the stack hit the ground at 6.3 km/s.
`SaturnVAscentController` now flies the sequence for the mission director, for [G] and [L] in free flight, and for the tests.
In the game both vehicles reach 196 x 180 km with one key. A mission saved at T+260 s and resumed from the menu
reaches its parking orbit and its injection plan.

## Open

- Maximum q comes 4.4 s (AS-506) and 5.1 s (AS-503) early, near 11 km instead of 13.5 km. The goal allows 5 s, so `ascent-1` stays open.
- AS-503 leaves the S-II 40 m/s slow with 2.7 t more aboard, and enters orbit 6 s late.
- The second S-IVB start uses the 3 s fuel lead of the first; the flight used 8 s. Hydrogen boil-off in orbit (about 1.1 t) is not modelled.
- Other engines, Raptors included, still use an acceleration-limited gimbal. Changing it requires a new Flight 15 catch qualification.
- An autopilot engaged after more than 35 s of vertical climb by hand does not reach orbit: the turn starts too late.
- Redstone, Atlas and Titan in free flight crash under the generic [G].
