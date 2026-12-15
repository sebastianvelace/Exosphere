# Flight 15 catch: braking handoff (2026-12-15)

State of ROADMAP "Objetivo Activo (2026-12-15)" item 3 (the braking catches from every aim
at 50 Hz). Items 1–2 are closed. Items 3–7 are open. The main branch flies the committed
legacy braking (b6f6293e). The experimental staged braking and its diagnostic traces are kept
out of main as a patch:

```bash
git apply docs/audits/flight15_catch_wip_2026-12-15.patch
dotnet build ExosphereSimulation.Tests/ExosphereSimulation.Tests.csproj -c Release --nologo -v quiet
SWEEP_DIR=/tmp/f15 SW_HZ=50 SW_TRACE=1 bash docs/audits/flight15_catch_sweep_2026-12-15.sh NAME \
  SW_CAP=game:1500:0 SW_ALIGN=0 "SW_SET=Prop=value;Prop2=value"
```

What the patch adds:
- `ExosphereSimulation.Tests/_SweepTmp8.cs`, a bench harness. It is temporary and must never be committed. It empties the main tanks, so the ship flies on its headers.
- The sweep harness reads these env vars:
  - `SW_HZ` (physics rate);
  - `SW_CAP=game:NORTH:UPSTREAM` (aim);
  - `SW_LEAD` (ignition lead, default 300);
  - `SW_SET` (definition properties set by reflection);
  - `SW_GRATE` (gimbal slew in deg/s; acceleration = 3×);
  - `SW_FLOOR`;
  - `SW_GIMBAL`;
  - `SW_TRACE`.
- Each run writes `$SWEEP_DIR/sw_NAME.txt.50.trace`. Burn rows carry tilt, vh, off, offArms, aimErr and cmdIn. GLIDE rows run below 4 km, once per second.
- `TowerCatchBurn` gains the `Staged*` braking options (all opt-in): a vertical three-engine / translation / final profile; a stopping-distance lateral law; a hull side-force estimate; a vertical-waits-for-lateral coupling; time-optimal pointing; an aim slew limit; and min-jerk replanning.

## Decisive finding (end of session)

**The legacy braking already catches at near-flown numbers when the glide delivers a good
ignition state.** Use the legacy profile from `CandidateFlipWithSymmetricFlapsTurnsUprightAcrossTheIgnitionDispersion` with `GlideAimAltitudeM=1500`, at 50 Hz:

| aim (north:upstream) | result | upright s | peak m/s² | engine steps (s) |
|---|---|---|---|---|
| 1500:0 | CAUGHT | 4.24 | 13.3 | 3→2 12.8, 2→1 18.1, off 20.9 |
| 1500:700 | CAUGHT | 4.40 | 14.2 | 3→2 12.5, 2→1 17.2, off 18.2 (flown: 17.25 / 18.6) |
| 1200:0 | missed | – | – | ignition 1028 m out |
| 1800:0 | missed | – | – | ignition 90 m out, nose away (noseIn −0.93), roll 15° |
| 1500:−350 | missed | – | – | ignition 118 m out, 34 m across, noseIn −0.07 |

The three failures come from **glide delivery, not braking**. Ignition at lead 300 should
be ~300 m along the arms, nose in, vh < 3 m/s. The glide instead reaches 1 km clearance:
- 1028 m out (1200:0: the glide never closes the along-arm range, flying at 16 m/s);
- or overshooting past the cradle with the nose pointing away (1800:0, −350).

`GlideHeadingCommandLimit=1.0` fixes the heading runaway but broke 1500:700 (it overshot). It is not the full answer.

## What was ruled out (do not retry blindly)

These were all tried on the bench at 50 Hz, with the staged braking on the +700-upstream seed family:
- lateral laws: lead compensation, a triple integrator, a velocity loop, min-jerk replanning, an aim slew limit;
- attitude: time-optimal envelope pointing;
- `ControlCalibrationGimbalRangeDeg` 10/15;
- `BrakingFlapCommandScale` 0/1;
- `FlipAimsRetrograde=false`;
- `FlipAttitudeDampingGain` 7/9/12 (12 → upright 7 s, outside the band);
- leads of 300–540;
- `StagedVerticalWaitsForLateral` (two engines at the floor climb, so the ship hovers high).

The best staged run converged monotonically (219 → 2 m) but took 32 s and ran out of header
propellant.

Physical facts measured:
- Gimbal-limited attitude bandwidth is ~0.45 rad/s² on 3 engines and 0.24 on 2. A 30° tilt change takes 4–5 s.
- Net acceleration at 148 t at the 28 % floor:
  - 3 engines: +6.1 m/s²;
  - 2 engines: +0.8 m/s² (the ship cannot hover upright on 2);
  - 1 engine: −4.5 m/s².
- Hull crossflow drag is ~4 m/s² at 45 m/s side speed.
- The flip throws ~50 m/s horizontal along the nose.

No published Raptor gimbal slew rate was found. The 10°/s value stays an estimate. The 28 % floor stays calibrated.

## Tasks for the next agent (stretch goals)

1. **Glide delivery that is invariant to the aim (unblocks item 3).** Rework `TowerCatchPhysicalGlide` below 4 km into a terminal guidance with a real target state. At 1 km clearance it must deliver all five aims (1500:0, 1200:0, 1800:0, 1500:−350, 1500:700) to the same ignition state:
   - lead ± 15 m along the arms;
   - < 5 m across;
   - nose in within 5°;
   - vh < 3 m/s;
   - roll < 3°.
   Candidates:
   - a ZEM/ZEV law on the predicted drift with the identified lateral plant (`LateralPlantIdentification`);
   - an S-turn energy bleed for the 1200:0 range deficit;
   - dynamic `GlideAimAltitudeM` scheduled on range-to-go;
   - a heading command limit only below the final alignment.
   Gate: a five-aim theory in `Flight15FlownLandingBurnTests` (replace `CandidateGlideFromTheGameEntryReachesTheIgnitionPointOnTheArmLine` with the tighter band).
2. **Five-aim catch with the legacy braking inside the flown bands.** The bands are:
   - upright 4.5–6.5 s;
   - peak ≤ 15 m/s²;
   - 3→2 at 9–14 s;
   - 2→1 at 16–18.5 s;
   - all off ≤ 25 s (stretch: 18.6 ± 1 s from every aim).
   The present 4.2–4.4 s upright is slightly fast. Tune `FlipAttitudeDampingGain` around 6. Keep the staged patch only if the legacy braking cannot close it, and delete the dead options in that case (aim slew, min-jerk, time-optimal pointing, `GlideInvertsAlongHeldAxis`).
3. **Rate invariance.** The same five aims at 60 and 120 Hz, with bands identical to 50 Hz. Stretch: the burn time differs by < 0.5 s across rates.
4. **Monte Carlo robustness (stretch).** Run 100 seeded dispersions:
   - entry ±2 km;
   - wind from HWM14/measured profiles;
   - mass 140–156 t;
   - floor 0.25–0.32;
   - gimbal slew 8–15°/s.
   Stretch target: ≥ 95 % catch rate, with every caught case inside the flown bands.
5. **Adopt the 148 t candidate in the game (item 5).**
   - `Flight15Mission.VehicleFile = "starship_flight15_v3_2026.json"`;
   - the entry seed plus a 1.5 km north shift;
   - `catchEntryMassKg` 148000;
   - the profile keys in the mission JSON.
   Migrate or retire with reasons the ~30 legacy 215 t tests.
6. **Godot verification (item 6).** Run `CAPTURE_MENU_MODAL=flight15catchverify $GODOT --headless --path . --fixed-fps 60 --script tools/capture_menu.gd`. It must catch from the menu, with the HUD engine board showing 3→2→1. Stretch: an xvfb screenshot sequence compared frame by frame with the Flight 15 catch video (light at ~1.1 km, upright at +5.5 s).
7. **Sources (item 7).**
   - Find a published Raptor 3 minimum throttle and gimbal slew rate (SpaceX updates, FAA/EIS documents, conference talks).
   - Record every new profile value in `data/provenance`.
   - Regenerate `docs/physics/estimates_register.md`.
