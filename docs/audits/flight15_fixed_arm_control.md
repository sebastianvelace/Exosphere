# Flight 15 fixed-arm control audit

> **Current result:** [nine-cell qualification, 2026-12-24](flight15_nine_cell_qualification_2026-12-24.md).
> This page is the record of the work before it. Its tables describe older profiles, and the
> `held_start.json` fixture and the `held` and `fresh-held` campaigns were removed when the held
> start became the game's profile. Check out `88bea557` to repeat them.

## Plant prediction before changing guidance

At 148,000 kg and sea level the Flight 15 map gives 784 kN per engine at 28%. With g ≈ 9.81 m/s², upright net acceleration for 3/2/1 engines is +6.08/+0.78/−4.51 m/s². Two at minimum need about 22° tilt for vertical equilibrium. One can hover at about 52%. These are static values before propellant consumption, drag and pressure corrections. At 10°/s and 30°/s² a neutral-to-15° gimbal move with zero end rates takes 1.83 s. Even instantaneous ±0.24 rad/s² needs 2.95 s to turn 30° rest-to-rest. The flip can add roughly 16 m/s per second horizontally before drag and tilt losses.

At 100 m/s sink, 4 km to light gives about 29 s. Nose-axis acceleration at zero speed from the nominal inversion is +1.58 to −2.28 m/s² with about 10 s drag time constant. Even 29 s at the positive limit from rest closes only about 310 m. Heading shaping at 0.5°/s² and 4°/s takes 23 s to return from 60°. Waiting until 2.5 km leaves only 14 s. Check for earlier loss of control and heading reversals before adjusting the burn.

## Reproduction on b9e13847 with corrected event measurements

Run the profile and tank edit from `CandidateFlipWithSymmetricFlapsTurnsUprightAcrossTheIgnitionDispersion` with `GlideAimAltitudeM = 1500` through `Fly("game:N:U", hz, ...)`. N and U are shifts from the 136770 m upstream, 5100 m north candidate, not absolute coordinates. The 148000 kg trace uses header propellant and fixed arms. Only frame slicing changes. The controller still runs at 0.02 s. Upright is first tilt below 15°. Peak is the bench speed difference after 0.5 s and before pin contact. Times measure commanded engine transitions, not chamber extinction. A dash means no measured transition or nominal cutoff.

| Hz | N:U (m) | Caught | Range at light (m) | Upright (s) | Peak (m/s²) | 3→2 (s) | 2→1 (s) | Off (s) |
|---:|---|---|---:|---:|---:|---:|---:|---:|
| 50 | 1500:0 | True | 308.43 | 4.24 | 13.31 | 12.82 | 18.10 | 20.86 |
| 50 | 1200:0 | False | 1027.64 | 4.20 | 19.50 | — | — | — |
| 50 | 1800:0 | False | 90.32 | 4.18 | 21.01 | — | — | — |
| 50 | 1500:-350 | False | 117.82 | 6.08 | 33.75 | — | — | — |
| 50 | 1500:700 | True | 302.88 | 4.40 | 14.20 | 12.54 | 17.24 | 18.24 |
| 60 | 1500:0 | False | 64.88 | 4.72 | 15.12 | — | — | — |
| 60 | 1200:0 | False | 498.81 | 4.22 | 15.16 | — | — | — |
| 60 | 1800:0 | False | 57.74 | 5.26 | 15.72 | — | — | — |
| 60 | 1500:-350 | False | 441.87 | 4.38 | 25.75 | — | — | — |
| 60 | 1500:700 | False | 280.16 | 4.06 | 13.28 | 16.46 | — | — |
| 120 | 1500:0 | False | 317.77 | 4.44 | 13.53 | 13.84 | 27.14 | — |
| 120 | 1200:0 | False | 194.80 | 4.70 | 16.67 | 16.00 | — | — |
| 120 | 1800:0 | False | 305.50 | 4.76 | 15.03 | 14.54 | — | — |
| 120 | 1500:-350 | False | 1622.90 | 4.42 | 14.40 | — | — | — |
| 120 | 1500:700 | False | 301.53 | 4.84 | 15.15 | — | — | — |

Zero of 15 meet every band. The two 50 Hz catches rise in speed by 14.8 and 14.3 m/s during the flip, another discrepancy with the low-thrust start. Holding the existing 28% floor for 0.5, 0.8 or 1.2 s moved those two upright times into 5.06–5.82 s but lost all six catches. The published sources reviewed did not establish the three uncertain V3 inputs. Keep mass, slew and floor as estimates.

## Separating arrival from powered flight

- For 1200:0 at 50 Hz, heading relative to the arms goes from −89° at 18 km clearance to 178° at 13.44 km. At 4021 m clearance the ship is 1379 m short, 356 m across and closing along the arms at 13.4 m/s. Closing the remaining 1079 m to the lead point in roughly 30 s would require 36 m/s on average. The nose-axis plant above predicts only about 16 m/s steady at 100 m/s sink. This is an estimate of lost authority, not a proof of infeasibility from entry.
- A counterexample to clean arrival being sufficient came from steering the nose line along the projected residual (offset + horizontal velocity × speed/g) with the closer of the two headings clamped to the cone. Keep the original acceleration inversion, set heading frequency 0.25 rad/s, command limit 1, arrival velocity weight 1 and flip damping 6. At 1200:0, 50 Hz the ship lit 300.7 m out at 1030 m clearance, 0.12 m/s inward, 1° off the arm line, near zero roll. At +5.46 s it was 123 m out closing at 53.8 m/s. At +10.14 s it was 49 m past the cradle. At +16.38 s it was still 24 m off at 5 m clearance. Two engines lifted it back up, 2→1 came at 21.8 s and it reached 36 m before coming back down. Catch took 30.26 s with peak 15.60 m/s².
- A second experiment held the original 2000 m aim down to 12 km altitude, then requested lift acceleration −0.06 × residual / (speed/g), subtracting horizontal velocity / (speed/g) to obtain net acceleration. Align with the arms within 40 m residual or below 18 s estimated time to aim. With flip damping 6, 1200:0 caught at 24.36 s, upright 4.66 s, peak 14.23, 3→2 at 11.68 s. Only that aim met the bands. The +700 case caught at 26.30 s. The other three missed.
- The trim limiter accepts a feasible 102° request but searches only 45–95° on failure. Extending the 1° search up to the requested angle admitted tail-low solutions above 95° on a static 4 km, 110 m/s vertical descent check. With the original 2000 m glide aim, 1800:0 and −350 horizontal speeds at light fell from 19.1 and 20.2 to 6.9 and 7.4 m/s, but ignition ranges shrank from 236 and 240 to 104 and 49 m. Do not change the shared limiter without revalidating the glide gates.

At the end of the baseline study no experimental guidance had been adopted. Next isolate the powered phase using the clean-arrival trace. Predict distance to first horizontal stop including the flip and gimbal lag, then compare it to actual range at light. The inferred first stop near 350 m explains why nominal 300 m delivery can still miss. Moving the lead to 350 m throughout entry also changes heading history and missed all five in the damping-6 trial. Keep the early glide target independent from the powered stopping prediction.


## Common V3 profile from 70 km

The terminal controller estimates horizontal drift to rest as velocity × speed/g. It removes crossrange before aligning with the fixed arms and adds 50 m to the 300 m lead only for the powered handoff. Moving both targets together changes the earlier heading history. The 340 m/s takeover worked at 50 Hz but lost two cases at 120 Hz. The final calibration transfers attitude control at 310 m/s, caps braking tilt at 28.5° and allows the one-engine transition at up to 3 m/s lateral speed. That last threshold decides when to stop fighting the two-engine floor. It does not change the pin capture envelope.

Run `bash tools/ci_quick.sh 'FullyQualifiedName~FixedArmEntryCatchesInsideFlight15Bands'`. Same columns and aim labels as the baseline, plus clearance and speed at ignition. The matrix uses the chapter environment without a dated sounding. These are calibration cases.

| Hz | N:U (m) | Caught | Range (m) | Clearance (m) | Speed (m/s) | Upright (s) | Peak (m/s²) | 3→2 (s) | 2→1 (s) | Off (s) |
|---:|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 50 | 1500:0 | True | 347.06 | 1001.38 | 105.05 | 4.70 | 13.88 | 12.16 | 17.62 | 20.96 |
| 50 | 1200:0 | True | 346.94 | 993.53 | 104.51 | 4.72 | 14.11 | 12.20 | 17.74 | 21.02 |
| 50 | 1800:0 | True | 344.81 | 1005.89 | 105.29 | 4.72 | 13.93 | 12.02 | 17.94 | 21.56 |
| 50 | 1500:-350 | True | 341.74 | 1004.63 | 105.29 | 4.70 | 13.98 | 12.00 | 18.28 | 22.10 |
| 50 | 1500:700 | True | 351.46 | 993.38 | 104.42 | 4.70 | 13.98 | 12.24 | 17.60 | 20.88 |
| 60 | 1500:0 | True | 349.68 | 996.93 | 104.70 | 4.70 | 13.82 | 12.18 | 18.64 | 22.68 |
| 60 | 1200:0 | True | 349.66 | 996.64 | 104.64 | 4.70 | 13.83 | 12.12 | 18.22 | 22.06 |
| 60 | 1800:0 | True | 349.14 | 997.38 | 104.77 | 4.70 | 13.86 | 12.16 | 18.44 | 22.34 |
| 60 | 1500:-350 | True | 346.65 | 1002.14 | 105.11 | 4.68 | 13.74 | 11.94 | 17.90 | 21.42 |
| 60 | 1500:700 | True | 363.98 | 990.55 | 104.18 | 4.64 | 12.87 | 12.90 | 17.32 | 22.36 |
| 120 | 1500:0 | True | 348.79 | 997.63 | 104.77 | 4.70 | 13.76 | 12.06 | 17.88 | 21.28 |
| 120 | 1200:0 | True | 351.85 | 995.33 | 104.58 | 4.64 | 12.85 | 12.62 | 17.56 | 22.44 |
| 120 | 1800:0 | True | 348.74 | 1001.05 | 104.97 | 4.70 | 13.73 | 11.96 | 17.82 | 21.28 |
| 120 | 1500:-350 | True | 321.11 | 1008.56 | 105.59 | 4.68 | 13.31 | 11.48 | 17.74 | 22.12 |
| 120 | 1500:700 | True | 359.81 | 994.28 | 104.50 | 4.58 | 12.75 | 12.84 | 17.38 | 21.00 |

All 15 satisfy the required gates. The tighter 2→1 window passes 14/15 and the 17.6–19.6 s cutoff window passes 0/15. A 29.25° tilt cap still caught all 15 but one cutoff took 25.20 s. This sensitivity limits extrapolation. The initial speed rise also remains larger than on the webcast.

## Chapter migration

The menu loads `starship_flight15_v3_2026.json` for the single burn and selects the V3 catch profile only for Flight 15. The central case uses the chapter's 136770 m upstream and 6600 m north seed, with 148000 kg on full headers. The other four cases shift that seed. The 70 km capture is checked against chapter mass. The opt-out keeps the old vehicle and long descent.

- Migrated `TowerCatchEngineSequenceTests` to the V3 entry so its last-engine clearance check covers the active mission.
- Retired `SingleBurnCatchesFromTheGameChapterIgnitionState`. Its imposed 215 t ignition geometry and velocity no longer represent the chapter. The matrix flies through ignition.
- Retired `TheGlideReachesTheIgnitionPointFromPerturbedEntries`, including its skipped case. Its 150 m lead tested an obsolete target. The matrix tests five full arrivals through pin capture.
- Kept isolated legacy ignition, flip, crossrange and settling fixtures for controller regressions. The historical comparisons and flap response tests use a frozen legacy entry so changing the active seed cannot change their initial conditions. They provide no V3 acceptance evidence.

## Menu verification

Run `CAPTURE_MENU_MODAL=flight15catchverify "$GODOT_BIN" --headless --path . --fixed-fps 60 --script tools/capture_menu.gd` after building the game. Godot 4.6.3 loaded the V3 vehicle with 148000 kg and 0% main tanks. Commands stepped 3→2→1→0 at +0.0, +12.3, +17.1 and +20.7 s. The HUD's running indicators independently reported the same sequence. This checks board state headlessly, without a pixel capture.

At +23.4 s the mission reported CAUGHT with two contacts, zero relights, 133755 kg, 0.414 m peak compression, 1257508 N peak pin load and no limit violation. The menu and isolated 60 Hz bench have different cutoff times (20.7 and 22.68 s). Both meet the primary band. The bench repositions a saved entry about an Earth held at the origin, so these runs do not establish trajectory identity.

## Dispersion and controls

**Pre-revision baseline, failed stretch gate.** Of [100 trials](flight15_dispersion.csv), two caught and zero met every required band. Trial 48 cut off at 31.56 s with peak 15.91 m/s² and 3→2 at 16.22 s. Trial 94 cut off at 35.12 s. The median horizontal range at ignition was 2213 m. In 81 trials it exceeded 1 km. The matrix delivered 321–364 m. Missing transitions are NaN. The outcome string includes the bench's end-state diagnostic, separate from range at ignition.

At 60 Hz, draw independent uniform inputs in row order using .NET 8 `Random(151215)`, each as centre + (2 × NextDouble() − 1) × half width. Draw north label 1500 ± 2000 m, upstream shift 0 ± 2000 m, entry mass 148000 ± 8000 kg, floor 0.285 ± 0.035 and slew 11.5 ± 3.5°/s. The north label is relative to 5100 m. Apply mass differences proportionally to V3 dry parts at full header fill. Scale both minimum-thrust points linearly at fixed Isp and set the part and model minimum. Keep the nominal 3:1 numerical acceleration-to-rate ratio. The acceleration thus varies with slew. This is a sensitivity study, with no probability model for hardware or weather.

Use the [NOAA IGRA Brownsville archive](https://www.ncei.noaa.gov/data/integrated-global-radiosonde-archive/access/data-y2d/USM00072250-data-beg2026.txt.zip), record `#USM00072250 2026 11 13 12`, for every trial. This is a nearby 12 UTC sounding, not pad telemetry. Parse with `tools/envdata/products/wind_profile.py`, keep the last row at duplicate geopotential height 20400 m (300°, 13.9 m/s), and encode with `envfile.encode`. The original 245 levels violate ProfileWind's strict ordering. The 244-level payload SHA-256 is `34be4faaddb66d6876751c06573cad8299cd9340edb72f88ea0e83acd470814d`. Assign ProfileWind to the bench Earth before the first tick.

[Control rows](flight15_controls.csv) 0–9 repeat the first ten draws without the sounding (3 catches versus 0). Rows 10–19 use the same entries with the sounding and nominal mass, floor and slew (1 catch). Row 20 uses the central seed and nominal hardware with wind. It misses after lighting 632 m out versus 350 m without the sounding. The samples isolate sensitivity, without establishing an upper bound on achievable success.

The original residual assumed horizontal velocity decays toward zero. In a steady horizontal wind w, with no lift and constant drag time τ, displacement over T is wT + (v₀ − w)τ(1 − exp(−T/τ)). Even 8 m/s over 40 s with τ = 10 s shifts the prediction by 241 m. The sounding changes direction and reaches 26.1 m/s near 14 km. The next experiment should integrate the wind through the descent and correct crossrange before the 14.5 km tracking transition. Merely changing the last-engine threshold cannot correct a kilometre-scale arrival error.

## Timed return

The original matrix and dispersion study above are the baseline. The new F6 gates retain
the same arms, actuator limits, sampling, event definitions and pin checks. Neither the
glide nor the burn consumes an aim label, trial index, random seed or frame rate.

### What changed

- Wind changes the relative flow used for trim as well as tower-relative displacement.
  The wind profile activates a bank and angle-of-attack schedule at 52 km. The initial
  range estimate includes mass and the loss of downrange from banking. The schedule
  interpolates the commanded entry angle over 7.5 km and releases below 450 m/s.
  The terminal controller integrates wind over height with a linear sink estimate and
  a signed correction to the 1100 m reference level. It retains the velocity × drag-time
  term for the transient drift. Crossing to the other side of the arms reverses both
  the axis and turn sense. Reversing only the axis previously steered north and left
  kilometre-scale crossrange at light.
- At a high throttle floor the ship removes more sink during its flip and travels farther
  horizontally. Guidance increases the lead and delays light according to the initial
  three-engine minimum thrust divided by mass. It derives that thrust from the installed
  sea-level engine model. The pitch reference uses rate preview and extra damping for
  high minimum acceleration and slow gimbals.
- The descent now solves for a cubic clearance curve with zero final height and velocity.
  For positive downward speed v, clearance h and remaining time T, commanded net upward
  acceleration is 4v/T − 6h/T². A filtered residual from measured centre-of-mass acceleration,
  gravity and thrust compensates vertical disturbances. Inside 1.2 s a bounded sink law
  replaces the cubic. Braking thrust ramps in and has a 21.4 m/s² specific thrust limit.
  The peak speed derivative in several high-floor trials occurred near +8 s, before
  engine staging. Moving the first step alone could not remove it.
- Scheduled engine reductions are requests. The monotone selector checks force and
  gimbal authority and can retain an engine. The last step also waits for
  clearance ≤2 m or descent ≤0.5 m/s. Without that check a nominal entry changed
  to one engine at 3.9 m and 5.0 m/s, despite meeting the time bands. The actual stop still requires the pin
  predictor to approve the drop. A target time cannot issue cutoff. These are commanded
  engine counts, not measured chamber flameout times.

### Nominal matrix after the change

| Hz | North:upstream (m) | Range (m) | Clearance (m) | Speed (m/s) | Upright (s) | Peak (m/s²) | 3→2 (s) | 2→1 (s) | Off (s) |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 50 | 1500:0 | 347.06 | 1001.38 | 105.05 | 4.72 | 14.00 | 10.60 | 17.00 | 18.00 |
| 50 | 1200:0 | 346.94 | 993.53 | 104.51 | 4.72 | 14.17 | 10.60 | 16.96 | 17.96 |
| 50 | 1800:0 | 344.81 | 1005.89 | 105.29 | 4.72 | 13.96 | 10.60 | 17.02 | 18.00 |
| 50 | 1500:-350 | 341.74 | 1004.63 | 105.29 | 4.72 | 13.99 | 10.60 | 17.00 | 18.68 |
| 50 | 1500:700 | 351.46 | 993.38 | 104.42 | 4.72 | 14.03 | 10.60 | 16.98 | 18.00 |
| 60 | 1500:0 | 349.68 | 996.93 | 104.70 | 4.68 | 13.30 | 10.62 | 17.10 | 18.04 |
| 60 | 1200:0 | 349.66 | 996.64 | 104.64 | 4.56 | 13.09 | 10.62 | 17.10 | 18.06 |
| 60 | 1800:0 | 349.14 | 997.38 | 104.77 | 4.72 | 14.01 | 10.62 | 17.00 | 17.98 |
| 60 | 1500:-350 | 346.65 | 1002.14 | 105.11 | 4.70 | 13.91 | 10.62 | 17.02 | 18.74 |
| 60 | 1500:700 | 363.98 | 990.55 | 104.18 | 4.66 | 13.19 | 10.62 | 17.10 | 18.04 |
| 120 | 1500:0 | 348.79 | 997.63 | 104.77 | 4.70 | 14.01 | 10.62 | 17.02 | 17.98 |
| 120 | 1200:0 | 351.85 | 995.33 | 104.58 | 4.62 | 13.12 | 10.62 | 17.10 | 18.04 |
| 120 | 1800:0 | 348.74 | 1001.05 | 104.97 | 4.70 | 13.91 | 10.62 | 17.02 | 18.00 |
| 120 | 1500:-350 | 321.11 | 1008.56 | 105.59 | 4.72 | 14.06 | 10.62 | 16.96 | 18.86 |
| 120 | 1500:700 | 359.81 | 994.28 | 104.50 | 4.70 | 13.92 | 10.62 | 17.02 | 18.02 |

The Godot menu run lit at 995 m upright pin clearance and 104.6 m/s descent. The HUD
showed 3→2→1→0 at +0.0/+10.6/+17.1/+18.0 s. The ship reached CAUGHT at +21.1 s with
both contacts, zero relights, peak compression 0.290 m and peak pin load 809560 N.
The logged flip completion at +6.9 s marks handover to braking. The bench times the
first crossing below 15° tilt, a different event. The low-thrust start remains a
separate discrepancy. The model still gains speed during pitch-up.

### Dated dispersion after the change

Run `dotnet test ExosphereSimulation.Tests -c Release --filter FullyQualifiedName~Flight15DispersionTests --logger 'console;verbosity=detailed'`.
The [100 rows](flight15_timed_dispersion.csv) retain the exact first six columns of the baseline.
The checked-in wind fixture contains the 244 levels described above. Of 100 entries,
**97 caught**. All 97 passed the five limits, evaluated before formatting the output.

| Metric | Acceptance | Caught range |
|---|---:|---:|
| Upright (s) | 4.5–6.5 | 4.50–4.86 |
| Peak (m/s²) | ≤15 | 11.64–14.93 |
| 3→2 (s) | 9–14 | 9.10–10.62 |
| 2→1 (s) | 16–18.5 | 16.80–17.42 |
| Off (s) | 17.6–19.6 | 17.96–19.44 |

Rows 7 and 75 ended with engines unavailable before an approved cutoff.
Row 44 reached cutoff at +18.52 s without reaching CAUGHT. All three count as
misses. The reported miss in the outcome is the maximum horizontal offset during
the burn, not the position at failure. The diagnostic does not isolate a cause.

The same 100 draws and one sounding informed calibration. The measured fraction describes
this fixed 60 Hz regression sample only. The independent study below evaluates the subsequent revisions. The 50/60/120 Hz matrix uses the chapter atmosphere.

## Held start and independent weather

### What the speed trace measures

The old bench used the velocity of the vessel datum relative to the moving tower.
The flight HUD uses `Vessel.GetSurfaceVelocity`, evaluated at the center of mass
relative to the rotating Earth. During pitch the two points differ by the angular
velocity crossed with their separation. Even a 25 m arm at 25°/s contributes
10.9 m/s of local velocity. In draw 7 at 60 Hz the original 13.02 m/s rise at the
datum corresponds to about 2.72 m/s at the center of mass. This explains much of
the discrepancy. The physical speed rise still exceeds 1 m/s.

Keep the original five assertions, including the old peak, for comparability.
Record the center-of-mass peak separately, using the same control samples and
pre-contact window. Compare the rise from first light to the first crossing of
15° tilt against the HUD series. The low-pressure interval ends when the engine
startup timers expire. Pitch onset means the first 5° reduction in tilt from light.
A hold that delays pitch but leaves the braking controller too little time fails.

### Development trials

A held thrust fraction of 0.075 on three engines gives roughly 4 m/s² along
the nearly horizontal axis. Over 2.65 s that adds about 10 m/s before drag.
A few degrees of nose-up trim in the last several seconds of the glide changes
both the initial drift and the vertical component of thrust. Starting the gimbal
command during the pressure hold lets the actuators slew before mainstage.
Only the pitch reference clock shifts. The staging and terminal guidance clocks
continue to count from light. These are calibration hypotheses, without measured
chamber-pressure data.

The lower tilt limit alone failed to stabilize the approach. At 26° with an
18.18 s descent target the original 100 draws produced 93 catches and one late
cutoff among them. A 0.36 s lateral disturbance filter with the previous tilt and
descent settings recovered draws 7, 44 and 75, but lost 31 and 37. Draws 20
and 74 shut down at 20.12 and 19.78 s. The 98 physical catches therefore fail
the requirement. The disturbance filter controls how quickly the lateral planner
reacts to discrepancies between modeled and measured acceleration.

### Independent campaign protocol

Use the same NOAA archive and parser as above for station USM00072250, 12 UTC.
Keep the last record at each duplicate altitude, in ascending height order.
The fixtures are adjacent-day soundings, not independent pad measurements.
Pair identical arrival draws across rates within each sounding to expose rate
sensitivity. Seeds differ between soundings and from the development seed.
The six cells each require at least 95 catches in 100 full entries, with every
physical catch in band. A failed catch remains in the denominator. An outlying
catch fails its cell even if the other 99 are in band.

| November 2026 | Seed | SHA-256 of encoded fixture |
|---|---:|---|
| 12 | 261112 | `01f635049c080586ead89f1bc13b0ce0e3dd6120ca9c7bfa39771773a2333a50` |
| 14 | 261114 | `fd0b849ccc47b6db2915e1f2a274ffc1e409c6715823612758417d4a93a938c8` |

Run the extended gate with

```sh
EXOSPHERE_VERIFY_FLIGHT15=held dotnet test ExosphereSimulation.Tests -c Release \
  --filter FullyQualifiedName~DatedWindCatchesAtLeast95 --logger 'console;verbosity=detailed'
```

The default invocation runs the shipped profile on the original sample. Setting
the switch to `held` selects the frozen `held_start.json` test fixture and all
seven cells. Setting it to `1` requests those same strict checks on the game
profile. The extended gate fails on any violation. The regression suite also
checks the held candidate on the three original misses individually.

### Held-start results

The test fixture freezes the V3 profile before the observer change. The trim rises
by 7° from 1850 to 1610 m. Flip lead is 5.7 s. Gimbal steering starts at +1.4 s,
during the 2.65 s engine hold at 7.5% thrust. The controller limits braking tilt
to 19°, uses flip damping 5.55 with a slow-slew correction of 0.125 per deg/s,
and leads by 7 m along the ignition axis. These values were developed on the
November 13 sample. Adjacent dates did not enter the fit.

| Draw | Hold end (s) | Pitch onset (s) | Upright (s) | Surface rise (m/s) | Peak at datum (m/s²) | Off (s) |
|---|---:|---:|---:|---:|---:|---:|
| 7 | 3.04 | 3.36 | 6.36 | 0.000 | 12.65 | 18.60 |
| 44 | 3.04 | 3.38 | 6.48 | 0.000 | 13.48 | 18.50 |
| 75 | 3.04 | 3.46 | 6.34 | 0.029 | 12.60 | 18.48 |

All three caught with a single calibration. Across the original 100 flights,
100 met both startup times, 96 met the surface speed rise limit and 95 reached
upright in time. Only 67 caught. Of those, 59 passed the original five checks
and 58 passed every check. In particular, 23 entries exhausted engine
availability and four lost the vehicle. The held calibration remains experimental.

### Wind-entry observer

The game continues to use the standard start. During powered braking the lateral
planner estimates the acceleration that its plant model misses. The 0.5 s
residual filter cancels that force late when gimbal motion is slow. At flip
handover the controller now chooses a filter from the same slew and staging
conditions used in pitch damping and engine selection. With wind entry enabled,
a slew below the profile nominal 10.8°/s selects 0.33 s. If slow slew also
advances the first engine cut, the filter takes 0.28 s. Latch this choice
before mass depletion changes the projected cut time. Calm entry and nominal
or faster actuators retain the 0.5 s filter. Pin geometry, engine limits, the
physical cutoff predictor and the outcome classification are unchanged.

On the original sample, using 0.33 s for both slow regimes caught 98 but missed
37 and 64. Using 0.28 s for both caught 97 but missed 30, 36 and 53. The
combined rule caught **100/100** with all five bounds satisfied. Upright was
4.50–4.86 s, datum peak 11.64–14.95 m/s², 3→2 at 9.10–10.62 s, 2→1 at
16.80–17.42 s and cutoff at 17.96–19.56 s. The margins are small. These
same arrivals informed the rule, so this is a regression result only.
Surface speed rose 1.92–4.11 m/s through upright.

### Paired results

[Game profile rows](flight15_game_campaign.csv) and [held profile rows](flight15_held_campaign.csv)
each contain 700 flights. The two profiles share the five input values in every
corresponding row. The three rates on each independent date share those inputs.
The November 13 rows preserve the previous study's draws. The standard game
regression and extended run agreed on all 100 November 13 outcomes.

Each row below contains 100 attempts per profile. Five means caught within all
five original bounds. All additionally requires hold end and pitch onset at
3–3.75 s, surface speed rise ≤1 m/s and pre-contact surface peak ≤15 m/s².
The game profile has no hold and therefore cannot pass All. The extended gate
failed for both profiles in every cell. The ordinary game regression and three
individual held-start regression tests passed.

| Nov | Hz | Game caught | Five | All | Held caught | Five | All |
|---|---:|---:|---:|---:|---:|---:|---:|
| 12 | 50 | 16 | 3 | 0 | 26 | 14 | 11 |
| 12 | 60 | 15 | 2 | 0 | 21 | 13 | 10 |
| 12 | 120 | 8 | 3 | 0 | 25 | 17 | 14 |
| 13 | 60 | 100 | 100 | 0 | 67 | 59 | 58 |
| 14 | 50 | 5 | 2 | 0 | 11 | 2 | 2 |
| 14 | 60 | 4 | 2 | 0 | 7 | 3 | 3 |
| 14 | 120 | 7 | 4 | 0 | 12 | 2 | 2 |

The middle 90% of held-start ignition ranges spans 365–404 m on November 13,
155–514 m on November 12 and 97–756 m on November 14, pooling rates within each
date. On November 14 the held runs logged 154 missed approaches and 105 cases of
engines unavailable in 300 attempts. These are terminal symptoms. The horizontal
range alone cannot distinguish aim direction, crossrange error or closing speed.

Further work needs to constrain the position **and velocity** delivered by the
glide. The wind transport integral currently shifts the lead point, but the
terminal guidance still aligns the nose with the arms below a fixed altitude,
losing crossrange authority. Log the signed along-arm and cross-arm components
and air-relative attitude at alignment and ignition before revising the turn
law. Treat these two dates as development data if they inform any change and
reserve new soundings for validation.


## Projected arm approach

See the [December 19 handoff](flight15_handoff_2026-12-19.md) for the reproduced
nine-cell matrix, the per-flight failure diagnosis, rejected ablations and the
recommended redesign.

The paired held rows above describe the earlier fixture at 982c03e7.
The revised experimental fixture leaves the game profile unchanged. It uses the
same dated winds, thrust model, actuators, capture geometry and sampling rules.

At 150 m/s the horizontal drag model has a lag of about 15 s. A 20 m/s
ground velocity can therefore change predicted range by 300 m. The remaining
wind column can add kilometres. At the tracking handoff the controller selects
the side of the arms from the sign of the projected displacement along the arms

    r + v_ground |v_air| / g + integral(wind dh / estimated_sink).

The sign is latched for the rest of the glide. The forecast uses the existing
profile. Ground velocity is required here because the integral of first-order
drag gives displacement plus the change of velocity times the lag. No wind
force is added to the plant.

The acquisition turn removes positive crossrange. On the reverse approach,
the target includes three seconds of positive crosswind at predicted ignition.
The braking planner includes a one-second lead in that direction. Reverse trim
decreases by up to 0.6° in a headwind. The held pressure command increases
from 7.5% to 9.5% over 5–11 m/s of outward motion along the horizontal nose
axis. At approximately 53 m/s² rated acceleration the additional 2% contributes
at most about 2.8 m/s over 2.65 s before aerodynamic losses. Steering starts
up to 80 ms later to account for the stronger gimbal response. These are
experimental controller settings, with no measured engine pressure series.

### Development evidence

Seed 151215, 60 Hz, draws 0, 1, 2, 7, 11, 31, 44 and 75 on each date.
The three soundings are development weather. New seeds test new arrivals
under those winds. The counts below are too small to estimate reliability.

| November day | Previous catches | Projected catches | Projected inside all bounds |
| --- | ---: | ---: | ---: |
| 12 | 1 | 6 | 6 |
| 13 | 6 | 6 | 5 |
| 14 | 1 | 4 | 1 |

On November 12 draw 0, the old nose heading was −123.6° at 5.5 km against
a 0° target. The new heading was −117.8° against a 180° target. At light the
signed along-arm offset changed from −404.5 to +289.6 m. The new approach
caught at 18.60 s with 0.442 m/s speed rise. November 14 draw 11 remained
2107 m along and 930 m across at 5.5 km. At light it was still 1667 m along
and 674 m across. Even eliminating the cross error would leave roughly 1300 m
beyond a normal lead distance. Closing that over 18.6 s would require 70 m/s
average additional horizontal speed. This case requires earlier range control.

At +7.26 s the same flight was 1363 m along the arms with 64.8 m/s of
closing speed at the center of mass. Even treating the datum and center of mass
as coincident and ignoring crossrange, the ship would need to cover about
1354 m in at most 12.34 s. In a one-axis model starting at speed v and ending
at rest, acceleration bounded by a can cover at most

    D = a T²/4 + v T/2 − v²/(4a)

by accelerating first and then braking. This requires a ≈ 26 m/s². The
19° commanded braking cone at 21.4 m/s² gives about 7 m/s² laterally before
gimbal and aerodynamic effects. This estimate diagnoses the late handoff.
It does not prove a bound for the six-degree-of-freedom vehicle.

### Isolated follow-up trials

The following exploratory runs used seed 151215 at 60 Hz on draws 0–11,
31, 44 and 75. They were separate from the frozen independent campaign.
Delaying the reverse bank handoff to 330 m/s, aiming down the projected miss
earlier, increasing long-range drift authority, and advancing steering in a
tailwind together yielded 15, 13 and 11 physical catches out of 15 on
November 12, 13 and 14 respectively. Only 14, 11 and 4 respectively cleared
the timing, datum peak and rise screen. The screen did not check surface peak.
On November 14, adding 5° of common flap deflection at +1.3 to +4.25 s and
adjusting the steering advance yielded 10 catches and six screen passes.
Increasing the deflection to 8° with a larger advance yielded ten catches
and four screen passes. The flap bias competed with pitch authority. None
of these exploratory changes is enabled in the benchmark or the game.

### Independent arrivals

Run from the repository root with the test environment variable scoped to this command.

```sh
EXOSPHERE_VERIFY_FLIGHT15=fresh-held dotnet test ExosphereSimulation.Tests -c Release --filter FullyQualifiedName~DatedWindCatchesAtLeast95 --logger 'console;verbosity=detailed'
```

Each cell uses seed 17120000 + 1000 × day + rate. All 100 draws are materialized
before flight. A catch outside any limit fails that cell regardless of its catch
count. The independent draws do not support draw-by-draw rate comparisons.
