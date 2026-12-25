# Flight 15 nine-cell qualification · 2026-12-24

The playable Flight 15 profile (`data/flight_profiles/starship_flight15_v3_catch.json`) catches at
least 99 of 100 ships in each of the nine cells, and every catch is inside every band. The seeds
were recorded before they were first flown.

## Result

100 flights per cell from the 70 km entry, November 12, 13 and 14 Brownsville soundings (12 UTC).

| Rate | Nov 12 | Nov 13 | Nov 14 |
|---:|---:|---:|---:|
| 50 Hz | 100/100 | 99/100 | 100/100 |
| 60 Hz | 100/100 | 99/100 | 99/100 |
| 120 Hz | 99/100 | 99/100 | 100/100 |

The seed is `31000000 + day × 10000 + rate` (31120050 to 31140120). 895 of 900
ships were caught and all 895 meet every band. One row per flight:
[flight15_qualification_2026-12-24.csv](flight15_qualification_2026-12-24.csv).

| Quantity | Band | Minimum | Median | Maximum | Flown |
|---|---|---:|---:|---:|---:|
| Low-thrust hold end (s) | 3.0–3.75 | 3.02 | 3.04 | 3.06 | 3.0–3.75 |
| Pitch-up start (s) | 3.0–3.75 | 3.04 | 3.14 | 3.36 | 3.0–3.75 |
| Upright (s) | 4.5–6.5 | 5.84 | 6.18 | 6.44 | ~5.5 |
| Surface speed rise (m/s) | ≤ 1 | 0.00 | 0.01 | 0.51 | — |
| Peak deceleration, skirt datum (m/s²) | ≤ 15 | 11.75 | 12.23 | 14.05 | 10.6–13.9 |
| Peak deceleration, centre of mass (m/s²) | ≤ 15 | 11.62 | 12.08 | 12.55 | 10.6–13.9 |
| 3→2 engines (s) | 9–14 | 9.08 | 10.60 | 10.62 | 10–11 |
| 2→1 engines (s) | 16–18.5 | 17.46 | 17.74 | 18.20 | 17.25 |
| Cutoff (s) | 17.6–19.6 | 18.28 | 18.66 | 18.80 | 18.6 |

### Misses

All five are blocked approaches, not late catches. Caught ships light 238–350 m from the cradle.
Three misses light 460–970 m away and one only 133 m away, all after a glide that did not converge.
The fifth lights 359 m away with a slow gimbal (8.3°/s) and stops short.

| Cell | Draw | Distance to the cradle at ignition (m) | Outcome |
|---|---:|---:|---|
| Nov 12, 120 Hz | 84 | 133 | missed approach |
| Nov 13, 50 Hz | 92 | 928 | missed approach |
| Nov 13, 60 Hz | 36 | 463 | missed approach |
| Nov 13, 120 Hz | 14 | 970 | missed approach |
| Nov 14, 60 Hz | 30 | 359 | engines unavailable |

### Still air

The chapter flies without a dated wind. With seeds 31100050, 31100060 and 31100120, also recorded
first, still air gives 100/100, 98/100 and 100/100 catches. One of them (120 Hz, draw 28) cuts off
at 19.96 s, outside the band. By the same strict rule that cell would not pass. Still air is not
one of the nine cells. The chapter's own entry, and the four around it in
`FixedArmEntryCatchesInsideFlight15Bands`, catch inside every band at 50, 60 and 120 Hz.

### In the game

`CAPTURE_MENU_MODAL=flight15catchverify` flies the chapter from the menu, headless, at a fixed
frame rate. The engine board steps 3→2→1→0 and the ship rests on both pins inside the load limits.

| Frames per second | Ignition clearance, speed | 3→2 (s) | 2→1 (s) | Off (s) | Held (s) | Contacts | Peak pin load (kN) |
|---:|---|---:|---:|---:|---:|---:|---:|
| 50 | 1328 m, 114.2 m/s | 10.6 | 17.7 | 18.6 | 19.9 | 2 | 1179 |
| 60 | 1328 m, 114.2 m/s | 10.6 | 17.7 | 18.6 | 20.8 | 2 | 1156 |
| 120 | 1329 m, 114.2 m/s | 10.6 | 17.7 | 18.6 | 19.6 | 2 | 1140 |

The first menu run crashed, although every bench flight had passed. The bench holds the Earth still
and the game moves it at 30 km/s; the entry predictor mixed the two frames.
`TheEntryPredictionDoesNotDependOnTheMotionOfTheEarth` now covers it. **A bench campaign alone does
not qualify the game: run the menu check as well.**

## Protocol

- Dispersion unchanged: entry ±2 km north and upstream, 140–156 t, throttle floor 25–32 %, gimbal
  slew 8–15°/s. The draw order is `Flight15DispersionTests.Samples`.
- Development used other seeds. The profile and the code were frozen, their hashes and the nine
  seeds were written down, and each cell flew once.
- After the qualification the code changed in five places: the entry guidance was extended to still
  air, the frame error above was fixed, the accelerometer reads the catch pins, the burn returns the
  actuator settings it changed, and mounts of failed engines are left out of the predicted offset.
  The final code then flew the same 900 seeds and the 300 still-air ones again: all 1200 flights
  equal the recorded ones in every column of the CSV. This is a regression check, not a second
  qualification.
- To repeat them: `EXOSPHERE_VERIFY_FLIGHT15=qualification dotnet test -c Release --filter
  FullyQualifiedName~DatedWindCatchesAtLeast95`, or `tools/flight15_campaign.sh`. These seeds are
  now used. A profile changed because of them needs new ones.

## What limited the earlier profiles

The [2026-12-19 handoff](flight15_handoff_2026-12-19.md) blamed the attitude bandwidth of two
engines. That was wrong. The same engines brake the ship in time; the losses came from the control
law and from errors in what it assumed.

1. **Steered point.** Turning the ship toward the cradle first pushes its centre of mass away. The
   braking now steers the centre of percussion, `I/(m·l)` above the centre of mass, which feels no
   such push (`TowerCatchTerminalSteering`).
2. **Plan with the real limits.** `LeanTrajectoryPlanner` solves one quadratic programme per axis
   every 0.1 s: rest over the cradle at 16.2 s, inside the lean, deflection and slew the engines
   have, including what is left after the next shutdown.
3. **Last engine.** The engine that stayed lit was on the line of the catch pins. Its steady lean
   held one pin about 0.4 m above the other. `engineSelectionOrder` now keeps the engine off that
   line, so the lean runs along the rails.
4. **Two-engine authority without roll.** Two engines of the centre trio give 0.8 of their own
   pitch and yaw envelope if they must not roll the ship, about half of what three give. The plan
   now uses that figure, and roll may use only 15 % of the gimbal range.
5. **Open-loop entry.** `TowerCatchEntryPredictor` flies the rest of the entry forward with the
   vehicle's force coefficients, the wind and the glide law, and corrects the lift from 56 km to
   200 m/s. The ship comes in against the surface wind, so the flip does not gain speed.
6. **Flip thrust.** When the start hold ends, the distance left and the speed gained set the flip
   thrust (±2.5 m/s², never below the engine floor). Ships with a slow gimbal no longer arrive at
   the braking too far or too short.
7. **Flaps.** Symmetric pairs averaged targets that were already saturated and lost most of the
   nose-up moment. The allocation now shares the moment between the pairs.
8. **Accelerometer.** `Vessel.GetProperAcceleration` read the aggregate drag map while the ship
   flew the distributed model, up to 40 % too much at 60° angle of attack. It now reads the force
   that is flown, and the pins that hold the ship after the catch. The older reduced-order entry law keeps the map it was tuned with, on purpose.

## Assumptions and limits

- **The guidance knows the wind.** Its forecast is the same sounding the ship flies in. A real
  vehicle has a forecast with errors. Sensitivity to forecast error has not been measured.
- **The guidance knows the vehicle.** Mass, inertia, engine thrust and floor, gimbal range and
  slew are those of the simulated ship, and the state is read without sensor noise.
- **The braking model is approximate.** An independent review of the control code found four
  simplifications. They were flown in the qualification and left as they are, because changing them
  means qualifying again. (1) The lean acceleration read from the gimbals leaves out a cos² of the
  lean, 3 % at 10° and 19 % at the 26° limit. (2) The plan does not carry the constant part of the
  side force of the air near retrograde, an estimated 0.1–0.2 m/s² at 70–90 m/s. (3) The command
  limit applies to the plan plus the air moment, so a rare large air moment leaves gimbal travel
  unused. (4) The entry prediction starts from the centre of mass and the glide law from the skirt,
  about 20 m apart. They are errors of the guidance's own model, not of the simulated physics.
- **The entry is suborbital.** The chapter starts at 70 km and 1.8 km/s, falling steeply, so the load
  peaks at 5.8 g near 28 km. An orbital return spreads the braking over a longer and gentler entry.
- **Ignition is higher and faster than flown.** Median 1.26 km of pin clearance at 111 m/s, against
  0.9–1.1 km and 94–102 m/s on Flights 11–15. The ship is upright 0.7 s later than the broadcast.
- **The skirt speeds up during the flip.** The surface-speed band uses the centre of mass. The
  skirt datum gains 7.9–12.6 m/s because the tail swings down as the ship turns.
- **The lit engine is a choice.** The broadcast overlay shows how many engines burn, not which.
- **Engine geometry.** The centre engines sit 0.55 m from the axis, tighter than 1.3 m nozzle exits
  allow. This was not changed here. More spacing would alter the two- and one-engine figures.
- The profile is a simulator calibration, not SpaceX's control law. Each value has a record in
  `data/provenance/flight15_v3_drift_guidance.json`.
