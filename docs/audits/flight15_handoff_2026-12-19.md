# Flight 15 handoff · 2026-12-19

> **Closed on 2026-12-24.** The nine cells passed on fresh seeds and the profile is in the game:
> [qualification](flight15_nine_cell_qualification_2026-12-24.md). The `held_start.json` fixture and
> the `held`, `fresh` and `fresh-held` campaigns named below were removed; check out `88bea557` to
> repeat them.

**Status: open.** No verified cell passed. The playable profile still uses the
original immediate start. The projected approach and pressure schedule are
opt-in through the bench fixture `ExosphereSimulation.Tests/Fixtures/flight15_catch/held_start.json`.
Do not promote this fixture to the game based on a development regression.

Read [the control audit](flight15_fixed_arm_control.md#projected-arm-approach)
for the model, trial history and an example outside the reachable braking range.
The earlier held campaign CSV belongs to commit `982c03e7`. The new fixture
uses the same filename. Do not compare those rows as if the controller and
draws were identical.

## Evidence recovered before interruption

November 2026 Brownsville 12 UTC soundings. Each completed cell has 100
independent entries. The seed varies by day and physics rate. These winds
were used in development, so this tests new arrivals under familiar weather.
The table transcribes observed summaries. The raw log was lost across the
interruption. There is no verified result for the last two cells. A dash
means unknown. Do not infer their values from other frequencies.

| Day | Hz | Seed | Caught | Five | All | Late off | Rise >1 | Upright outside | Pitch outside |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 12 | 50 | 17132050 | 87 | 85 | 85 | 2 | 0 | 0 | 0 |
| 12 | 60 | 17132060 | 80 | 73 | 71 | 7 | 2 | 0 | 0 |
| 12 | 120 | 17132120 | 81 | 75 | 75 | 6 | 0 | 0 | 0 |
| 13 | 50 | 17133050 | 61 | — | 46 | — | — | — | — |
| 13 | 60 | 17133060 | 66 | 56 | 53 | 6 | 5 | 5 | 0 |
| 13 | 120 | 17133120 | 73 | — | 55 | — | — | — | — |
| 14 | 50 | 17134050 | 51 | 33 | 17 | 15 | 27 | 7 | 1 |
| 14 | 60 | 17134060 | 47 | 27 | 10 | 17 | 28 | 7 | 1 |
| 14 | 120 | 17134120 | 44 | 25 | 10 | 17 | 25 | 5 | 3 |

Of 700 observed flights, 456 caught and 321 met every check. Violations
overlap and apply only to physical catches. The hold end itself was inside
the gate on the observed catches. November 14 had 80 speed violations and
49 late cutoffs among 142 catches. November 12 had only two speed violations
and 15 late cutoffs among 248 catches. Do not attribute rate differences to
integration without paired arrivals.

### Input fingerprints at handoff

SHA-256 of the fixture and encoded products in the checkout. Check these
before interpreting any differences. These hashes cover the files on disk,
not the lost run log.

```text
34ea0de48c4d67babebe00d1f114b5d6c1c8e10bcce9ee587620120bfbc6f14b  held_start.json
01f635049c080586ead89f1bc13b0ce0e3dd6120ca9c7bfa39771773a2333a50  brownsville_20261112_12z.envbin
d94ca14e7d4c4322cea2f057886542be2c7ab70599105c5b322d5b508d72c2af  brownsville_20261113_12z.envbin
fd0b849ccc47b6db2915e1f2a274ffc1e409c6715823612758417d4a93a938c8  brownsville_20261114_12z.envbin
```

### Reproduction on 88bea557 (2026-12-19)

The full matrix was rerun from a detached worktree of `88bea557` with the
fixture hashes above. All seven recovered cells reproduced exactly. The two
missing cells are now measured (rows above): November 13 caught 61 at 50 Hz
and 73 at 120 Hz, with 46 and 55 inside every band. All 900 rows, with the
per-flight classification, are in [flight15_fresh_held_88bea557.csv](flight15_fresh_held_88bea557.csv).

Across the matrix, 422 flights met every band. The misses were 140 engines
unavailable, 112 missed approaches, 38 losses or unsettled ends and 8 pins
that did not settle. The out-of-band catches were mostly speed rise and late
cutoff. "Engines unavailable" is not an engine fault here: the ship reaches
pin height with the fittings off the rails (along-arm error beyond the
±9.5 m zone or residual lateral speed), hovers on one engine and exhausts
its header propellant. The speed rise correlates with the low-level wind
along the nose at hold end. With 2 m/s or more of tailwind, 47–96% of catches
rose more than 1 m/s. With a headwind, none did.

### Experiment runner

`Flight15CampaignRunner.RunConfiguredCampaign` flies the same draws, sampling
and bands with a read-only recorder. It writes one row per flight as each
completes, plus arm-frame state at fixed glide altitudes and burn events, and
optional dense traces. Rerunning the matrix with the recorder reproduced every
outcome of the plain campaign. Example:

```bash
EXOSPHERE_F15_EXPERIMENT=1 EXOSPHERE_F15_OUT="$out" EXOSPHERE_F15_PROFILE=held \
EXOSPHERE_F15_CELLS="14:17134060:60" EXOSPHERE_F15_INDICES=0-99 \
dotnet test ExosphereSimulation.Tests -c Release --filter FullyQualifiedName~Flight15CampaignRunner
```

## Diagnosis after reproduction (2026-12-19, second session)

Status is unchanged: **no cell passes**, the playable profile is untouched and
the held fixture is still experimental. This section records what the per-flight
telemetry showed and which hypotheses were tested, so the next agent starts
from evidence instead of repeating trials.

### Where the 900 flights fail

Read with `python3 tools/flight15_campaign_report.py <out> --events`. Medians
are centre-of-mass state relative to the cradle, `along` on the arm axis and
`across` on up × arm.

- **Nominal catches are already marginal.** At upright the ship is about
  230 m out with 38 m/s of horizontal speed. At +16 s it is still 4 m and
  5.3 m/s off, 18 m above the pins. The failures are the tail of the same
  distribution, not a separate mode.
- **The flip throw dominates the braking burden.** The held thrust and the
  pitch-up add 25–50 m/s along the nose. The braking must remove it with
  about 6 m/s² of lateral authority (19° cone) on 3 then 2 engines. The
  attitude loop on two engines (about 0.24 rad/s² transverse) cannot reverse
  the tilt fast enough. Traces show achieved lateral acceleration with the
  opposite sign of the command for over a second near +16 s.
- **Engines unavailable (140) is a terminal lateral failure.** The ship arrives
  at pin height with the along-arm error outside the ±9.5 m rail zone or
  with residual lateral speed. It then hovers on one engine until the header
  propellant runs out. At +17 s the failed cases span −28 to +48 m along on
  November 13 against −3 to +4 m for catches.
- **Missed approaches (112) are glide-delivery failures.** Those flights ignite
  hundreds of metres to kilometres from the lead point. November 12 also
  ignites with a systematic 90–230 m cross-arm error. Below the 5.4 km final
  alignment the nose holds the arm axis and the drift has no cross-arm
  authority, while a 9 m/s crosswind keeps acting.
- **Speed rise follows the surface-layer wind along the nose.** Speed rises
  during mainstage between +3.2 and +4.4 s, while the axis is still within
  about 15° of horizontal and the thrust adds horizontal ground speed along
  the nose. Catches with 2 m/s or more of tailwind along the nose at hold end
  violated the 1 m/s limit in 47–96 % of cases. With a headwind, none did.
  The model is consistent with
  rise ≈ [(v₀ + Δv_h)² − v₀²] / (2V) − Δv_down, where v₀ is the ground speed
  along the nose when mainstage starts.
- Do not use `GetProperAcceleration` to split aerodynamic and thrust terms.
  Its drag term does not equal the integrated aerodynamic force (the residual
  did not close by about 25 m/s²). Use the measured acceleration minus gravity
  minus thrust instead.

### Hypotheses tested this session (all on development seeds, 60 Hz)

| Change | Nov 12 caught/all | Nov 13 | Nov 14 | Verdict |
|---|---:|---:|---:|---|
| Baseline held fixture | 80/71 | 66/53 | 47/10 | reference |
| Approach side into the 0–1.5 km wind ([patch](flight15_patches/intowind-side.patch)) | 80/71 | 65/56 | 5/0 | rejected as is |
| `maximumTiltDegrees` 26 | 57/38 | 33/4 | 44/10 | rejected |
| `maximumTiltDegrees` 32 (game value) | 43/31 | 29/5 | 43/10 | rejected |

With the side into the wind, November 14 reached the other side correctly
(ignition −223 m along, 15 m across, nose aligned). Only 2 of 100 catches
then violated the speed rise limit. But the flip threw the ship at about
50 m/s and it overran the cradle, because ignition lead and throw are
calibrated for the reverse side only. The tilt ablations show the held
burn is a coupled calibration. Changing one limit breaks the others.
**Stop tuning this controller one knob at a time.**

### Recommended architecture for the next agent

The data point to an energy-management problem across the glide/burn
boundary rather than a missing gain:

1. **Choose the approach side into the surface-layer wind.** The patch above
   implements the selector. The rest of the chain must then be side-symmetric.
   No calibration may exist only for one side (`reverse*` fields today).
2. **Target a full ignition state, not a point.** Arrive drifting *away* from
   the cradle along the nose, so the hold and flip throw first cancels that
   velocity. This lowers both the speed rise and the throw the braking must
   remove. Choose the lead from a predicted throw (mass, floor, slew, wind)
   instead of the fixed `ignitionLeadM` plus side-specific offsets. A
   reduced-order predictor-corrector below the tracking altitude fits the
   problem. Model the belly-flop drift along the nose as a first-order lag
   (τ ≈ V/g) driven by the angle-of-attack offset, plus the forecast wind
   integral (`TowerCatchWindEntry.Drift`). Solve two segments of commanded
   drift for position **and** velocity at ignition, and recompute each step.
   Keep cross-arm authority (a bounded heading offset) below 5.4 km, and
   release it only as late as the heading dynamics allow.
3. **Then re-derive the braking with a smaller throw.** Fix the terminal time
   from the vertical profile and keep the existing identified lateral planner
   (`TowerCatchLateralPlanner`). Check its feasibility against the
   upright state before tuning any gain.
4. Validate every step with paired ablations on the development seeds. Only
   then freeze, record nine new seeds and qualify.

### Third session (2026-12-21): structural trials

All on development seeds at 60 Hz, same draws as the baseline row above.

| Change | Nov 12 caught/all | Nov 13 | Nov 14 | Verdict |
|---|---:|---:|---:|---|
| `lateralMinimumHorizonPerZeroTime` 3.5 (base 4.5) | — | 34/5 | 29/5 | rejected |
| `lateralMinimumHorizonPerZeroTime` 6 | — | 26/4 | 21/4 | rejected |
| Same value 4.5 set through the edit path | — | 66/53 | — | edit path is exact |
| 3→2 at 12.3 s (earliest 11.8 s, inside the 9–14 s band) | — | 68/46 | 45/10 | neutral |
| Playable profile (no hold, 32° cone) | 16/0 | 94/0 | 10/0 | fits Nov 13 only; fails the hold bands by design |
| Ignition drift target −8 m/s ([patch](flight15_patches/ignition-drift-target.patch)) | — | 45/22 | 3/0 | rejected |
| Same, flown only below 3 km | — | 60/20 | 35/4 | rejected |
| Ignition drift target +8 m/s | — | 56/15 | 29/0 | rejected |
| Rate limit on the braking side command, 3 m/s³ ([patch](flight15_patches/lateral-rate-limit.patch)) | 42/30 | 23/6 | 31/4 | rejected |
| Same, 6 m/s³ | 69/55 | 53/30 | 52/11 | rejected |

Findings:

- **The held calibration is a narrow local optimum.** A ±25 % change of the
  planner horizon halves the catches, and no structural change tried here
  survived without retuning the rest. Treat its ~200 numbers as one coupled
  fit, not as independent knobs.
- **The upright state decides the braking.** Catches inside every band fall
  from 75 % at 35 m/s of closing speed at upright (tilt below 15°) to 12 % at
  44 m/s. Even with closing speed below 37.5 m/s and cross-arm error below
  60 m, only 82 % catch inside every band.
- **Correction (2026-12-24): the next conclusion is wrong.** The same two engines brake the ship in
  time. The limit was the control law and its model. See
  [what limited the earlier profiles](flight15_nine_cell_qualification_2026-12-24.md#what-limited-the-earlier-profiles).
  The original text stays as the record of that session.
- **Two-engine attitude bandwidth is the braking limit.** In failures from good
  upright states (for example Nov 12, seed 17132050, 50 Hz, draw 90), the
  planner's command swings with a period of about 3 s. Meanwhile the axis turns
  at most about 10°/s and needs about 3.5 s to reverse a 17° lean. The ship
  over-brakes, stops 14–17 m short of the cradle outside the ±9.5 m rail
  zone, and hovers on one engine until the header propellant is exhausted. The
  identified linear plant (`lateralPlantByEngines`) does not carry this tilt
  rate and acceleration saturation.
- **Drifting away from the cradle at ignition can lower the throw, but not
  reliably.** In one variant, 10 m/s more backward drift lowered the upright
  closing speed from 38.9 to 34.7 m/s. In another it did not (40.8 m/s),
  because the throw also depends on the angle of attack and position at
  ignition. The glide's tail drift saturates at the 100° angle-of-attack limit,
  and the low-level wind opposes it on Nov 13.

Next step (done on 2026-12-24, see the [qualification](flight15_nine_cell_qualification_2026-12-24.md)): replace the linear lateral plan in the braking with
one that plans the tilt itself, with the measured tilt rate and acceleration
limits per engine count. It should reach zero offset and velocity before the
2→1 step and never command a lean reversal it cannot fly. Then target the
ignition state from the glide and recalibrate glide and burn as one system on
development seeds before any qualification.

### Evidence and bookkeeping

- Raw run directories live outside the repository in
  `~/exosphere-runs/results/` (rows, events, traces, diffs, input hashes).
  `~/exosphere-runs/WORKLOG.md` lists every run. In the repository,
  `bash tools/flight15_campaign.sh <label> <cells> [indices] [profile] [edits] [trace]`
  runs the experiment runner and keeps the evidence, for example
  `bash tools/flight15_campaign.sh tilt26 "14:17134060:60" 0-99 held "MaximumTiltDegrees=26"`.
  For frozen comparisons, build a detached worktree (`git worktree add --detach`)
  and run from it while editing the main checkout. Each
  100-flight cell takes about 80 s with ten threads on 12 cores, so a
  nine-cell matrix takes about 13 min.
- Development seeds (never use them for qualification): 151215, 261112,
  261114, and every `fresh` seed 17132050–17134120 above. The three soundings
  are development weather as well.
- The secondary rendering task (see below) was not started in this session.

## Acceptance contract

Pass **each** of the nine cells only when Caught ≥ 95 and All = Caught.
A single off-band catch fails a cell even if 99 other catches pass. Count
misses, blocked approaches, losses and unsettled pins in the denominator.
Use `Flight15FlownLandingBurnTests.Fly`, `AssertFlownBands` and
`Flight15DispersionTests.AssertStart` as the executable definitions.

- Five requires upright at 4.5–6.5 s, datum peak deceleration 0–15 m/s²,
  3→2 at 9–14 s, 2→1 at 16–18.5 s and cutoff at 17.6–19.6 s.
- All also requires both hold end and pitch onset at 3–3.75 s, surface speed
  rise 0–1 m/s and surface peak deceleration 0–15 m/s². Pitch onset is the
  first tilt decrease exceeding 5° from light. Upright is the 15° crossing.
  Compute rise from initial center-of-mass surface speed through upright.
  Measure both peaks after 0.5 s and before first pin contact.
- Report ignition altitude and speed, and residuals against the narrower
  flight references separately. The gates alone do not demonstrate agreement
  with every recorded value. Reject nonfinite required metrics on catches.
  Use the original unrounded assertions at boundaries.

## Reproduce before changing guidance

Run at repository root under .NET 8. The single opt-in command below runs
all 900 flights. It is expected to exit nonzero on this revision. Preserve
the exit status. An interrupted host or truncated log is an incomplete run.

```bash
out="$HOME/exosphere-runs/$(git rev-parse --short HEAD)-$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "$out"
git rev-parse HEAD > "$out/revision"
git status --short > "$out/status"
dotnet --info > "$out/runtime"
sha256sum ExosphereSimulation.Tests/Fixtures/flight15_catch/{held_start.json,brownsville_202611{12,13,14}_12z.envbin} > "$out/inputs"
EXOSPHERE_VERIFY_FLIGHT15=fresh-held dotnet test ExosphereSimulation.Tests -c Release \
  --filter FullyQualifiedName~DatedWindCatchesAtLeast95 \
  --logger 'console;verbosity=detailed' --logger 'trx;LogFileName=campaign.trx' \
  --results-directory "$out" > "$out/campaign.log" 2>&1
status=$?
printf '%s\n' "$status" > "$out/exit-code"
rg '^ +day=.*caught=' "$out/campaign.log"
```

Use a persistent writable location outside the checkout. Avoid relying on
temporary storage. Each theory emits 21 comma-separated fields in the order of
[the historical CSV header](flight15_held_campaign.csv). xUnit may repeat the
same output on failure. Deduplicate by day, seed, Hz and index only after
checking that repeats agree. Require exactly nine groups, indices 0–99 once
per group, and 900 distinct five-input tuples. Check the seven counts above.
Archive a new CSV including failures, the summary, fixture hashes and revision.
If interrupted, inspect `dotnet test --list-tests` under the same environment
before selecting an individual theory. Confirm the intended cell actually ran.

Campaign names are fixed. Unset runs the original game regression at 60 Hz.
`1` and `held` use the historical paired schedule with the current game and
fixture respectively. `fresh` and `fresh-held` use the nine fixed seeds above.
Repeating a command does **not** create new seeds. For the next qualification
introduce a distinct recorded seed schedule before the run.

## Work plan and decision gates

1. **Make failure attribution reproducible.** Add an opt-in per-flight
   observer to the existing control callback, preserving its measurements.
   Emit one file per key or deterministic ordered rows. At the bank handoff,
   14.5 km, 5.4 km, 3 km, ignition, hold release, upright, stage transitions
   and cutoff, record signed position and ground velocity along the arm and
   along up × arm, wind on both axes, predicted drift, selected side,
   heading error, angle of attack, pitch rate, gimbal and flap saturation,
   actual thrust, both pin gaps and rail slack. Mark datum versus center of
   mass explicitly. Replay with tracing on and off and require identical
   outcomes and event times. Check the actual control interval separately
   from the requested physics step.
2. **Bound the glide problem first.** Use seed 151215, indices 0–11, 31,
   44 and 75 across all three winds at 60 Hz. Keep November 13 draws 7, 44
   and 75 as regression guards. Start with November 14 draw 11 and November
   12 draw 0. In `TowerCatchPhysicalGlide.Command`, `TowerCatchWindEntry`
   and `TowerCatchDriftGuidance.Steer`, compare predicted and actual
   two-axis displacement at each handoff. Estimate a reachable ignition
   region from position **and** velocity using available bank, turn rate,
   flap travel and time to descend. Log saturation duration and heading
   reversals. Compare earlier bank release, later release and projected
   side selection one factor at a time. Reject improvements in average
   range that worsen the tail or leave crossrange uncorrectable.
3. **Separate startup from range control.** On matched full-entry draws
   compare fixed hold against the drift-dependent pressure and steering
   adjustments in `TowerCatchBurn.Advance`. At 20 ms control samples or the
   actual interval, decompose the speed derivative along center-of-mass
   velocity into gravity, aerodynamic and thrust contributions in the same
   frame. Check the integrated derivative against measured speed change.
   Investigate the 3–5 s interval on November 14 first. Vary trim, hold
   impulse and steering onset independently. Reject any improvement bought
   with a late pitch or loss of upright authority. Do not reuse the
   rotating datum as HUD speed.
4. **Diagnose late cutoff physically.** At 16 s and 18 s record the first
   unsatisfied condition in `TowerCatchCutoff.Decide`, approach speed,
   roll, rail slack, remaining height, thrust floor and actual engine count.
   Separate rail alignment from vertical braking and pressure lag. Compare
   planned versus measured lateral acceleration through each engine change
   in `TowerCatchLateralPlanner`. Keep pin geometry and contact decisions
   unchanged. A timer that suppresses a late catch cannot fix this gate.
5. **Validate without tuning the holdout.** Use paired draws for ablations
   at all rates. Keep arrival dispersions and draw order from `Samples`
   unchanged. Freeze a single controller and its data hashes. Record nine
   previously unused independent seeds, one per cell, before inspecting
   results. Run 100 complete entries per cell. If any cell fails, retain
   all rows, move those seeds to development and reserve a new matrix.
   For a claim of generalization beyond these winds, add untouched dated
   soundings with source and validation records. Report counts per cell.
6. **Promote only with evidence.** Keep the game profile separate until
   qualification. Move accepted values to the production data profile with
   provenance, regenerate the estimates register and rerun the matrix
   through the actual game loader. Run the menu verification with
   `CAPTURE_MENU_MODAL=flight15catchverify` and check both pins and the HUD
   sequence 3→2→1→off. Add xUnit coverage and register F6 traits in
   `docs/physics/fidelity_gates.md`. Update the control audit, roadmap and
   model comparison. Run the local project checks below before pushing.

Never branch on date, seed or draw, assign vehicle state, add fictitious
forces, relax the bands, change the dispersion, or discard failures.

```bash
python3 tools/provenance_register.py --check
bash tools/contract_checks.sh
bash tools/ci_quick.sh 'FullyQualifiedName~Flight15DispersionTests|FullyQualifiedName~FixedArmEntryCatchesInsideFlight15Bands|FullyQualifiedName~FidelityGateRegistryTests|FullyQualifiedName~TowerCatchPhysicalGlideTests|FullyQualifiedName~Flight15MissionTests'
```

## Separate rendering work

Commit `d3aca0b6` changes steel, tile filtering and short daylight surface
transport. See [the benchmark](pad_materials_2026-12-17.md). Warm software
rendering improved, but first-run p95 increased from 2202 to 4217 ms.
Hardware GPU performance is unknown. Compare the parent and that commit
with identical cameras and settings on the same GPU. Alternate at least
three cold and warm runs, isolate shader compilation, and compare p50,
p95, p99, GPU time, draw calls and matched close-up frames at the pad,
in flight and during reentry. Check joint shimmer, horizon transitions and
twilight. Do not claim performance parity from the pad smoke test alone.
