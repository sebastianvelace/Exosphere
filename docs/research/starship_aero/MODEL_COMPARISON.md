# Exosphere against the Starship aerodynamics data

Status on 2026-11-23. The model measurements come from the Flight 15 glide bench
(`Flight15CatchBench`, game state saved at 4 km, 215 t, X_cg ≈ 0.55 L from the nose), unless
noted. The measurement history is in
[../../audits/flight15_capture_and_gpu_2026-11-19.md](../../audits/flight15_capture_and_gpu_2026-11-19.md).

## Agreement

| Quantity | Data | Model | Note |
| --- | --- | --- | --- |
| Subsonic belly-flop attitude | near 90° (Li 2022; Chen 2025) | descent law flies 80° | inside the trim range |
| Subsonic trim range | Ma 0.8, X_cg 0.58: 65–89° on the forward pair, up to 120° with the aft pair (Li) | ≈ 71–77° with full deflection, beyond 100° at the other end | consistent within the geometry and X_cg differences |
| Lift near 90° | C_L ≈ 0 at 90–95° (Li Ma 0.8; Chen S31) | +0.35 m/s² along the nose at 80°, −1.1 at 90° | crosses zero between 80° and 90° |
| Roll versus sideslip | C_lβ < 0, roll-stable (Li) | restoring, 2.2 rad/s² per radian; natural frequency 1.47 rad/s | sign agrees |
| Sideslip side force | not reported | ±0.2 m/s² at ±15° | expected for a round hull |
| Broadside drag regime | transcritical crossflow C_d ≈ 0.5–0.7 (Achenbach; Re ≈ 6–8 × 10⁷) | Jorgensen transcritical | Li's C_D ≈ 10 on base area (≈ 640 m²) does not state its Re |
| Flight 14 terminal speed | 363 km/h at 1.2 km | 101.7 m/s scaled to 1.2 km (historical gate) | agrees |
| Terminal ballistic ratio m/(C_D S) | IFT-4/5/6, steady 2–12 km: 491–649 kg/m², with flight means 520–614 (webcast OCR) | ≈ 600 kg/m² (215 t, drag area ≈ 358 m² at 4 km) | inside the flown range |
| Landing-burn duration, about 93 m/s to below 8 m/s | 11.7, 15.9 and 14.5 s (IFT-4/5/6 ocean landings); Flight 15 catch about 18 s from ignition | single-burn catch about 38 s from ignition, including a 6 s flip | the catch spends its extra time on the side overshoot |

## Discrepancies and open items

### 1. Forward-flap hinge geometry (applied 2026-11-24)

- **Data:** [data/v3_ship_geometry_photogrammetry.json](data/v3_ship_geometry_photogrammetry.json),
  ±0.6 m and ±5°. The V3 forward flaps sit on the ogive: hinge line z 43.3–48.6 m (r 4.0–2.2 m),
  leaning about 19° toward the axis, at azimuth 98°/262°, planes turned 14° leeward, swept
  trapezoid of 13.5 m². Li 2022 also hinges the forward pair along the nose-cone generatrix.
- **Before:** hinges parallel to the axis at 90°/270°, centre 1.75 m below the nose base
  (about 9 m too far aft), 5.7 × 2.55 m rectangle. Each flap's moment about the belly normal
  was second order, so turning about body X (heading, and the X share of a bank about the
  flow at α 60°) had almost no authority.
- **Model now:** `hinge_tilt_deg` 18.8 (`BodyFlapGeometry.HingeDirection`), hinge radius
  3.47 m, and a rectangle (4.3 × 3.14 m) with the measured trapezoid's area and centroid,
  7.23 m below the tip. The ~3 t of hinge hardware moved with the flaps (dry centre −2.07 →
  −1.40 m). Provenance in `data/provenance/rigid_body_fidelity_2026.json`.
- **Not modelled yet:** the 98°/262° hinge azimuth, the 14° leeward plate turn and the
  trapezoid's sweep. The 54.0 m model stack against the published 52.1 m is unresolved.
- **Effect on Flight 14:** see item 2. The bank now follows its reference within about 1°
  through the hypersonic entry, with no flap saturation.

### 2. Trim-feasibility check (bug, fixed 2026-11-24)

- **Bug:** `Flight14DescentController.TrimFeasibleAngleOfAttack` tested the moment about
  body X. In a belly-first −X attitude the angle-of-attack moment acts about body Z, and
  the X moment is exactly zero up to rounding, so feasibility was decided on the sign of
  rounding noise.
- **Fix:** use the moment about body axis × flow.
- **Why the Flight 14 gate first failed (+6 to +12 km):** the old limiter returned a
  random angle between about 52° and 67° almost every step. That jitter kept disturbing the
  attitude and hid a missing control channel. With the fix the commanded angle stays at the
  scheduled 59.5°, and at T+10060 s (85 km, q ≈ 220 Pa) the corridor guidance asked for a
  bank of −99°. The forward flaps saturated in differential (90°/0°), yet the bank drifted
  back toward 0° at about 0.1°/s: with parallel hinges they could not turn the body about
  X. The ship flew lift-up for about 380 s at 81–85 km and stayed 6–12 km high.
- **With the measured flaps (item 1):** the bank tracks the reference and the anchors fall
  inside the 3 km band (see the historical gate output in the commit).
- **Regression tests:** `Flight14TrimLimiterTests` (insensitive to a 1e-9 rad change of the
  lift reference; the limited angle is itself trimmable) and
  `BodyFlapAerodynamicsTests.ATiltedForwardHingeTurnsTheBodyAboutTheBellyNormal`.

### 3. Reference angle of attack in the terminal glide

- **Problem:** the EDL catch glide used the hypersonic 70°, which cannot be trimmed at catch
  mass. The game's demonstration attitude hid this by writing the orientation
  kinematically.
- **Data:** a terminal phase near 85–90° with C_L ≈ 0 (Li; Chen).
- **Work:** fly the terminal glide on the physical descent law.

### 4. Heading guidance architecture

- **Data:** heading is turned by bank-to-turn about the velocity vector at higher speed
  (Li). Near 90° there is little lift, so the terminal phase is nearly ballistic.
- **Model:** the catch glide steers by pointing the nose toward a heading, using the
  weakest axis.
- **Work:**
  1. Do the lateral targeting while lift exists (α 60–70°, faster flight).
  2. Predict a near-ballistic terminal phase.
  3. Use heading only to point the nose at the tower before the flip.

### 5. Catch-burn ignition altitude

- **Data:** the SpaceX-supplied landing profile in the FAA LC-39A EIS applies thrust over
  about the last 550 m. Flown ocean landings take 11.7–15.9 s from about 93 m/s (IFT
  telemetry). Flight 15's catch took about 18 s. Integrating the IFT speeds
  (`scripts/ift_terminal_descent.py`): 440–564 m flown from the first sharp deceleration to
  below 30 km/h, a mean 9.7–10.2 m/s² over the first 7 s, and no rise in speed during the
  first 3 s.
- **Model:** the single-burn catch lights at about 1,425 m of pin clearance at about
  115 m/s and takes about 38 s.
- **Why the model's catch is marginal (2026-11-24 trace, 60 Hz ignition replay):**
  - It lights 1,124 m short of the cradle, and the flip throws the ship toward it: the
    horizontal speed goes from 33 to 87 m/s by flip end, 790 m above the pins.
  - Upright at 50–85 m/s sideways and 30–85 m/s down, the hull meets the air at roughly
    45–70° of crossflow. Holding the tilt the braking needs (about 28°) takes more moment
    than the Raptors give. From two engines on, both gimbals sit at their 8.5° limit (6° per
    axis), the attitude command saturates, and the tilt stays at 10–15° while the aim error
    grows to 55°. The ship crosses the cradle at about 33 m/s some 200 m above it.
  - A 15° gimbal is not a drop-in fix: with the attitude gains tuned for 6° the loop gain
    rises 2.5× and the ship tumbled (97° tilt at 15 s) in all four replays.
  - The flown profile avoids the problem rather than overpowering it: thrust only over the
    last ~550 m, igniting nearly over the cradle, so little sideways speed has to be
    removed upright.
- **Flown flip shape (IFT-4/5/6 webcast speeds):** total speed rises only 0–9 m/s as the
  flip starts, then falls at about 10–11 m/s² for 6–7 s (from about 93 to 17 m/s). In the
  model it stays at 120–135 m/s through the whole 6 s flip: three Raptors idle at their
  40 % floor while the axis still lies across the fall, which throws the ship about
  54 m/s sideways and brakes nothing.
- **Flip experiments (2026-11-24, stashed, not merged):**
  - Throttling up as the axis nears retrograde changes nothing: the flip ends near vertical,
    while the retrograde direction leans 30–45° away from the tower because of the throw.
  - Pitching up on the flaps first and lighting the engines at 70° from vertical cuts the
    throw from about 54 to 22 m/s (87 → 55 m/s sideways at flip end on the replays). The
    flaps alone cannot bring the axis below about 55–70° from every state; below that the
    flip stalls.
  - Attitude gains and roll damping only reshuffle which replay catches; none holds the aim
    (errors of 30–80° in every case).
- **The glide is the bottleneck:** on the physical belly flop from 4 km
  (`glide_4km`, Flight 15 descent law) the glide guidance's closing speed and ignition lead
  change nothing. The ship reaches ignition about 1,290 m from the cradle with the nose 36°
  off the tower line in every run. There is too little lift at that height to move it
  1.3 km.
- **Physical flight from the chapter's 70 km entry (2026-11-24):** the game seed (171.7 km
  upstream, 2.1 km south, 1.8 km/s) is calibrated to the kinematic glide. Flown on the
  physical Flight 15 descent law, the ship reaches 4 km 28.6 km short and 5.2 km south of
  the cradle. From this suborbital state the entry is nearly ballistic. A fixed bank of
  0–150° for the whole entry moves the 4 km point by only about ±1–2 km, and the
  footprint guidance does no better than a fixed bank. A seed of 143.1 km upstream and
  3.1 km north reaches 4 km within 0.1 km downrange and 0.5 km crossrange, nearly at rest
  horizontally; a 2 km seed error stays a 2 km miss.
- **Terminal attitude is the next blocker:** with that seed and ignition armed below
  4 km, the ship lights 290–880 m from the cradle depending on the frame rate. The nose
  points anywhere (cosine to the tower line from −0.54 to 0.94), so the flip takes 12–17 s
  instead of 6, and the flap-first flip stalls. The physical belly flop does not hold the
  heading and belly-down roll that a pitch-plane flip needs.
- **Physical terminal glide prototype (2026-11-24, `stash` "physical catch glide
  prototype", not merged).** Measured on the full chain from the 70 km entry:
  - **Trim and roll.** At catch mass the flaps cannot trim below about 83°. The descent
    schedule's 76–81° drove them to their stops, and the hinge-lean coupling then rolled
    the ship 20–45° off belly-down. Flying the model's zero-lift angle (about 83–85°, lower
    than the 85–95° of Li 2022 and Chen 2025) keeps the roll near 0°.
  - **Heading.** The descent's single 6° reference-lead limit is shared by all axes. An
    uncorrectable pitch error used all of it and dragged the heading reference along with
    the ship, so the nose wandered through 180°. Allowing 45° of lead in the terminal glide
    holds the heading to a cosine of −1.00 with the roll near 0°.
  - **Along-track authority.** Between the zero-lift angle and about 100° the angle of
    attack acts as a throttle toward the tail. That gives a steady drift of 13–15 m/s
    (L/D ≈ 0.1), about 1–1.5 km of reach from 13 km. Toward the nose there is almost no
    authority, because the trim floor is close to the zero-lift angle.
  - **Entry seed.** 143.1 km upstream and 0.05 km south reaches 12 km within about 50 m of
    the cradle.
  - **Dispersion.** The ignition point is chaotic. Shifting the seed by 250 m, or changing
    from 50 to 60 Hz, moves it by 40–1,170 m, more than the terminal reach can absorb.
    A robust catch needs footprint guidance with real authority (a predictor-corrector in
    the supersonic phase), not seed tuning.
  - **Flip on the flaps alone.** It cannot complete: the aerodynamic trim reaches only
    about 100–120° (tilt 70–80°), and a pitch command on the flaps excites the
    1.5 rad/s roll/sideslip mode.
  - **15° gimbal with the catch gains scaled by 6/15** (same loop, more headroom):
    - the flip takes 4.4 s at both frame rates;
    - the braking removes the 46–58 m/s throw in about 5 s, close to the flown
      10–11 m/s²;
    - with a lateral-vertical timing coupling (the descent slowed until the bang-bang
      lateral time fits), 3–4 of 8 configurations catch, in 70–120 s.

    Applied globally, the range breaks the Flight 14 landing burn, whose gains are not
    scaled, and the two game ignition replays.
- **Footprint guidance (2026-11-24, prototype v2 in `stash`, not merged).**
  - **Where the dispersion comes from.** With the recalibrated seed the ship is within
    about 50 m of the cradle at 12 km at both frame rates. The 40–1,170 m ignition
    dispersion is made by the terminal glide law itself, not by the supersonic phase.
  - **The actuator acts one way and turns slowly.** Real side force exists only toward
    the tail. The ship gets about 1 m/s² once the flaps actually trim 97–103°; between
    6 and 10 km they reach only 85–96°, so the authority there is a fraction of that.
    The descent's reference slew of 0.05 rad/s takes about 50 s to swing the nose round.
  - **Designs tried:**

    | Design | Result |
    | --- | --- |
    | 2D, tail along the wanted acceleration, with an integral on the measured tailward acceleration | Diverges when the wanted direction reverses, because the nose must turn 180° |
    | Nose kept in a ±30° cone about the axis, aim biased beyond the ignition point | Catches 4 of 6, in 60–117 s |
    | Axis from cradle to ship, ignition on the far side, faster slew | Catches 0 of 6 |
- **Terminal-glide identification (2026-11-24).** Full record in
  [the Flight 15 audit](../../audits/flight15_capture_and_gpu_2026-11-19.md#terminal-glide-identification-bench-2026-11-24).
  - **Drift plant.** The angle of attack sets a drift speed along the nose (the belly
    flop glides like a sailplane): about 2.4 m/s per degree around 88.5°, lag about 8 s,
    from −15 m/s at 83° to +29 m/s at 101°.
  - **Guidance and its limit.** Drift-speed guidance designed on that plant misses by
    40–640 m from dispersed 12 km states. The limit is the inner attitude loop: 10–15 s of
    angle-of-attack lag, about 8 s of heading delay, and ±20–40° roll excursions.
- **Terminal attitude loop and drift guidance (2026-11-24, in `TowerCatchPhysicalGlide`).**
  Full record in
  [the Flight 15 audit](../../audits/flight15_capture_and_gpu_2026-11-19.md#terminal-attitude-loop-and-drift-guidance-2026-11-24).
  - **Static plant.** At 12 km the flaps trim from 80° to 104°, with margins of about
    ±0.08–0.1 rad/s² in angle of attack, ±0.04 in heading and ±0.8 in roll. The descent
    law's oscillations came from two things:
    - the torque-space flap allocation, which gives up roll first under saturation;
    - step references beyond that margin.

    Neither was a limit of the plant.
  - **Loop.**
    - Allocation in angular acceleration with roll first.
    - Angle and heading references shaped inside the margin, with feedforward.
    - A conditional integral on the angle error.

    Steps of 3–5° settle inside 1° in 1.1–2.5 s at 50, 60 and 120 Hz, with the roll under
    4.4°. The first steps after takeover still take 3.4–5.7 s.
  - **Drift plant with this loop.** α₀ ≈ 89.0°, and τ ≈ 13 s ≈ V/g. It is an acceleration
    along the nose of c (α − α₀) − v g/V, with c ≈ 0.175 m/s² per degree, usable from 80° to
    102°.
  - **Guidance.** Zero-effort miss to the ignition point on the lead circle, with the approach
    axis following the bearing to the cradle and the far side chosen when it is faster. From
    ±600 m / ±300 m at 12.5 km it misses the ignition point by at most 29 m at 50 Hz and
    22 m at 60 Hz, across 15 states each. At 120 Hz 14 of 15 are inside 50 m (the
    largest miss is 84 m).
  - **Not yet done.** The ship arrives with up to 26 m/s of horizontal speed. The game chapter
    still writes the glide attitude.
- **Work:**
  1. Retune every Raptor 3 ship controller for a 15° gimbal (item 6), then adopt it.
  2. Light near overhead, nose toward the cradle; brake the throw on the 15° gimbal.
  3. Lower the ignition toward the flown profile (this item), then move the pins (item 8).
  4. Fly the physical glide in the game chapter and recalibrate the entry seed.

### 6. Raptor gimbal range (all variants)

- **Data:** ±15° on two axes. Several secondary sources agree, and SpaceX footage shows a
  15° firing. It is not SpaceX-published as a specification, and no source gives a rate.
- **Model:** every Raptor variant gimbals 6–7° (Raptor 3 ship: 6° at 10°/s), provenance
  `estimated` (±2°).
- **Effect:** the catch burn saturates the gimbals (8.5° combined is 6° on each axis), so
  the flip and braking authority may be understated by more than half.
- **Primary evidence found (2026-11-25):** a SpaceX post (Aug 2023), "Long duration test fire
  of Raptor while gimbaled 15 degrees". It confirms a 15° firing but gives no Raptor version
  and does not say whether 15° is the limit.
- **Trial with 15° in the data (2026-11-25):**
  - The controls now declare the 6° envelope they were calibrated on
    (`controlCalibrationGimbalRangeDeg`) and rescale their gains to the real range.
  - With that, the Flight 14 chain passes. So does the landing, once two engines are kept
    while drift remains (one off-axis Raptor at 10–12° spins the roll to 56°/s).
  - The catch still fails because the flip carries its rotation into the braking.
  - Full record:
    [the Flight 15 audit](../../audits/flight15_capture_and_gpu_2026-11-19.md#raptor-gimbal-15-adoption-trial-2026-11-25).
- **Gimbal rate (2026-11-25):**
  - Identification on the powered bench shows the catch burn's attitude bandwidth is set by
    the gimbal rate. At 20°/s the tilt loop settles in 24 of 24 cases; at 10°/s with the
    same gain it does not.
  - No Raptor rate is published. The heavy-engine analogs found, F-1 at 5°/s and the SSME at
    5°/s observed on STS-51L and the J-2 at a published 8°/s (see [SOURCES](SOURCES.md#raptor-figures-compendium-and-gimbal-evidence)),
    sit below the model's 10°/s.
  - So the model keeps 10°/s (the J-2 at 8°/s is the fastest published analog), and the catch has to reach its ~18 s within that bandwidth.
- **Work:** fly the catch on 15° within a 10°/s gimbal, then adopt 15° in the data.
- **Data:** [data/raptor3_reference.json](data/raptor3_reference.json).
- **Engine layout (open):** the model's centre trio at 0.55 m is too tight for 1.3 m exits
  (minimum 0.75 m). The booster's centre trio is estimated at 1.1 ± 0.1 m.

### 7. Super Heavy descent drag

- **Data:** IFT-4/5/6 give an unpowered ratio m/(C_D S) of 2,200–2,800 kg/m² between 20
  and 2 km, with a peak of 4.5–5 g. With the about 250 t catch mass Musk quoted, that
  implies C_D ≈ 1.4–1.8 on the base area.
- **Model:** `super_heavy_v3_booster_flight12.json` flies an axial C_D of 1.00
  (calibrated estimate) and has no explicit grid fins. At 250 t that gives about
  3,900 kg/m², a booster that brakes less than observed, unless its return mass is higher.
- **Work:**
  1. Measure the model's ratio on the booster return bench.
  2. Compare with the flown band.
  3. Consider grid fins (NASA Orion grid-fin data) if the drag deficit is real.

### 7b. Subsonic belly-flop drag: Reynolds crisis against the IFT profile (2026-12-06)

- **Identification** (physical glide from the Flight 15 chapter entry, 215 t, effective
  C_D·S from the measured acceleration):
  - at α 88–90°, C_D·S falls from 580 m² at 11 km (Mach 0.52) to 291 m² at 2 km (Mach 0.37);
  - m/(C_D S) therefore rises from 370 to 738 kg/m².
- **Data.** The IFT-4/5/6 ratio stays nearly flat, 491–649 kg/m², from 12 km down to 1 km.
- **Cause.** `CrossflowDrag` applies Jorgensen's smooth-cylinder drag crisis. At
  Re_n > 10⁷ and M_n < 0.35, C_dn is about 0.6; it blends to 1.33 at M_n 0.5. A hull with
  chines, raceway, tiles and flaps fixes separation and should not show it.
- **Trial without the crisis** (subcritical Mach curve at all Reynolds numbers):
  - Flight 15: m/(C_D S) flat at 415–474 kg/m² below 10 km, 146 m/s at 10 km and 99 m/s at
    2 km, in line with the IFTs.
  - Flight 14: `Flight14DescentHistoricalTests` drops the 1.2 km belly-flop speed to 77 m/s
    against the broadcast's 100.8 m/s.
  - Scaling C_dn by 0.5–0.6 to recover that point breaks the gate's altitude anchors
    (residual −3.5 km).
- **Open conflict.** The Flight 14 broadcast's altitude anchors and its 1.2 km speed together
  want drag that falls only low down, which is what the crisis gives. The three IFTs want it
  flat. Resolve the broadcast's speed frame and datum (listed as open in
  `docs/physics/historical_recalibration.md`) before changing the crossflow law. Not
  changed.
- **Resolved: it is the mass, not the drag law (same day).**
  - The Flight 14 ship reaches 3 km at 144 t with m/(C_D S) = 541 kg/m² under the current
    law, inside the IFT band. The Flight 15 chapter's 740 kg/m² near the ground is the same
    C_D·S carrying 215 t.
  - The 215 t is the single-burn bench assumption: 67 t is still in the main tank. A V3
    landing on its headers, as the model's Flight 14 does after venting the main tank,
    weighs about 148 t (115 t dry plus 30 t of headers).
  - At 148 t, with the seed recalibrated in game (136.77 km upstream, 8.36 km north), the
    belly flop falls at 100.6 m/s at 2 km (IFT 98–111; Flight 14 broadcast 101 m/s at
    1.2 km). The burn lights at 1,278 m (1,042 m with the IFT braking of 10 m/s²); Flight 15
    lit at about 1.2 km.
  - The burn as calibrated for 215 t then fails. Three Raptors at their floor give
    T/W ≈ 2.3, so the ship stops 260–525 m up. The flip throw grows to 72 m/s, the ship
    overshoots the cradle by 170 m, and it hovers on one engine until the headers run out
    (`engines-unavailable`).
  - Adopting the realistic mass therefore needs the catch burn redesigned for it (engine
    count and throttle profile, and the throw). It is not adopted.
- **Game trials toward that redesign at 148 t (same day, not adopted).**
  - *Lead.* The flip carries the ship about 290 m toward the cradle and leaves 72 m/s
    sideways. Braking that takes about 320 m at a 30° tilt on two engines, so the lead must
    be about 600 m, not 380.
  - *Engines.* The two-engine clearance hold (tuned at 215 t) stops the ship 280 m up,
    because two Raptors at their floor give T/W ≈ 1.6. Without it one Raptor, spanning
    0.77–1.93 g, flies a continuous plateau of 15–10 m/s, the shape of the IFT plateau.
  - *Profile.* The IFT descent shape is a hard brake to about 15 m/s, a plateau of about
    100 m and a short flare. A terminal segment of 110 m at 0.9 m/s² reproduces it. The
    ship then reaches 3.5 m of miss at 59 m of clearance.
  - *Propellant.* Every one of these runs ends `engines-unavailable` after about 20 t of
    header propellant, 32–35 s into the burn. At realistic mass the header budget itself
    requires a burn near Flight 15's 18 s.
  - *Ignition.* Lighting lower (flip lead 2.5 s) left the side channel unable to stop the
    throw, and the ship tumbled sideways.
  - The burn needs a bench redesign at 148 t: ignition states captured from the game, then
    the engine sequence, the profile and the throw identified together.
- **Bench at 148 t (ignition states captured from the game, 50/60/120 Hz).**
  - The bench reproduces the game: every run ends `engines-unavailable` at about 20 t, and
    the flip leaves 73–78 m/s sideways.
  - On the ±15° gimbal the flip takes 4.5–4.7 s, and 3.5–3.8 s aimed at the vertical with
    roll-priority flaps (Chen 2025: at most 2.4 s for a 120–135 t ship). The throw drops to
    61–70 m/s.
  - Lighting lower (726–929 m, flip lead 1.5–2.5 s) ends in a missed approach: the ship is
    still about 400 m from the cradle at 150 m of clearance.
- **The geometry closes only with a small throw.**
  - Flown burns cover about 550 m vertically in about 16 s (IFT path; FAA EIS).
  - Braking a 60–70 m/s throw needs about 600 m and 8–10 s sideways. Both cannot fit, so the
    flown throw must be about 20 m/s or less, consistent with the IFT total speed hardly
    rising through the flip.
  - In the model the throw comes from three Raptors at 40 % (about 23 m/s² at 148 t) acting
    along a still-horizontal axis.
  - The data needed to fix it are the flown flip's attitude history (IFT or Flight 15 video,
    frame by frame) or the Raptor 3 minimum throttle. Neither is in hand.
- **Flip on fewer Raptors (2026-12-06).**
  - *Data.* SpaceX's IFT-4/5/6 timelines, as tabulated on Wikipedia, put the landing flip
    3–5 s before the landing burn: IFT-4 +01:05:36 → +01:05:39, IFT-5 +01:05:15 →
    +01:05:20, IFT-6 +01:04:56 → +01:05:01. Splashdown follows 17–23 s after the burn starts.
    SN8 lit one Raptor, then two, while horizontal. Only secondary mirrors give the Raptor 3
    throttle range (40–100 %).
  - *Bench* (148 t game states, 15° gimbal, flip aimed at the vertical):

    | Raptors in the flip | Flip | Throw | Speed rise during flip |
    |---|---|---|---|
    | 3 | 3.4–3.9 s | 61–67 m/s | about 20 m/s |
    | 2 | 4.0–4.6 s | 47–60 m/s | 14–18 m/s |
    | 1 | 5.4–6.1 s | 33–45 m/s | 14–16 m/s |

    The IFT total speed rises only about 2 m/s.
  - No combination of lead (300–600 m) and flip lead (4–5 s) from 4 km glide states caught:
    every run was a missed approach or exhausted the headers after about 20 t.
  - A one-engine flip halves the throw, but the flip is then longer than flown and the speed
    still rises seven times more than in the data. The flip's attitude history is still
    needed. The option was not kept.
- **Frame-by-frame video (2026-12-07,
  [data/landing_flip_video_timing.json](data/landing_flip_video_timing.json)).**
  - Flight 13 lights its Raptors in the belly flop and runs short, low-thrust plumes for about
    5 s before full thrust. It reaches vertical about 10 s after first light and burns about
    17 s.
  - The model reaches its 40 % floor 0.17 s after ignition (`engine_startup_seconds` 0.42,
    `calibrated`).
  - Bench at 148 t with a 5 s ignition ramp (15° gimbal, flip aimed at the vertical): the
    speed rise through the flip falls from about 20 to 12–14 m/s and the throw from 61–65 to
    48–59 m/s, but the flip stretches to 5.8 s and no run catches (missed approach, or the
    headers run out).
  - The ramp moves the model toward the data but is not enough on its own. The video does
    not give the true pitch angle, because the camera looks steeply up. A side view with the
    horizon in frame through the whole flip is still needed. Not adopted.
- **Flight 15 telemetry overlay and side views (2026-12-08,
  [data/landing_flip_video_timing.json](data/landing_flip_video_timing.json), clips
  `flight15_*`).** These are the first primary terminal numbers for a tower catch, and they
  correct two assumptions above.

  | Quantity | Flight 15 (overlay) | Model (single burn, 2026-11-24 trace) |
  |---|---|---|
  | Descent rate before light | about 100 m/s (3.5→1 km) | about 115 m/s |
  | Altitude at first light | about 1.1 km (about 1 km above the catch) | about 1,425 m of pin clearance |
  | First light → vertical | 5.5 s (rotation itself about 2 s, about 25°/s) | about 6 s |
  | After vertical | 25–30° retrograde lean (apparent) held about 4 s, then straightens | tilt saturates at 10–15° |
  | Engines | 3 lit about 0.5 s apart; 3→2 at L+11 s (about 0.3 km, about 50 m/s); 2→1 at L+17.25 s; off at L+18.6 s | 3→2→1; one engine only within 2.5 m |
  | Path / duration | about 1 km in 18.6 s | about 1.4 km in about 38 s |

  - *The catch is not the ocean profile.* The IFT ocean burns cover about 550 m. The catch
    burn covers about 1 km from about 1.1 km. The "throw ≤ 20 m/s" bound above came from the
    550 m path and does not hold for the catch.
  - *The flown flip has a throw, and it is braked by a lean.* The drone shows the ship
    overshooting vertical into a 25–30° retrograde lean. It holds that lean on full plumes for
    about 4 s, then straightens onto the tower. The model cannot hold more than 10–15° (item 5),
    and that, not the throw itself, is the missing piece.
  - *Engine schedule.* The step to two engines comes at about 0.3 km and 50 m/s, well before the
    model's step. The single engine runs for only the last 1.4 s.
  - *Next model step:* fly a timed flip (about 2 s) to a commanded retrograde lean, with the
    lean authority the 15° gimbal gives. Gate the result against the rows of this table: light
    at about 1 km, vertical within about 6 s, three engines down to about 0.3 km, and a burn of
    about 19 s.
  - *Model on 2026-12-24* (895 catches from 70 km in dated winds,
    [qualification](../../audits/flight15_nine_cell_qualification_2026-12-24.md)): light at 1.26 km
    of pin clearance and 111 m/s, vertical at 6.2 s, 3→2 at 10.6 s, 2→1 at 17.7 s, off at 18.7 s
    (medians), one engine alone for 0.9 s. The order and the timing now follow the broadcast. The
    ship still lights higher and faster than flown and turns upright 0.7 s later.
  - *Not observable:* the overlay counts burning engines without telling which mount stays lit. The
    model keeps the one off the pin line, so that its steady lean runs along the rails.
- **Seven flights on the SpaceX overlays (2026-12-08, `webcast_telemetry` in the same
  dataset).**

  | | IFT-6 | F11 | F12 (V3) | F13 | F14 | F15 (catch) |
  |---|---|---|---|---|---|---|
  | Speed at first light (m/s) | 84 | 94 | 102 | 101 | 100 | about 100 |
  | Altitude at first light (km) | < 0.5 | 1.0 | 0.95 | 1.1 | 1.0 | 1.1 |
  | Light → pitch-up start (s) | 2.0 | 3.0 | 3.5 | 3.75 | 3.0 | about 3.3 |
  | Light → vertical (s) | 4.75 | 5.0 | 5.5 | 6.0 | 5.0 | 5.5 |
  | Speed rise in the flip (m/s) | 9.4 | 0.6 | 0 | 0.3 | 0.8 | — |
  | Peak deceleration (m/s²) | 13.9 | 10.6 | 13.6 | 12.2 | 12.2 | — |
  | 3→2 after light (s) | 10.0 | 11.75 | (2 lit) | 10.5 | about 12 | 11.0 |
  | Burn (s) | > 20 | 17.25 | about 20 | 20.25 | > 18 | 18.6 |

  - *Evolution.* The engines now light about 1 km up, 3–4 s before the pitch-up starts, and
    the pitch-up adds no speed. IFT-6 lit lower, only 2 s ahead, and still threw about 9 m/s.
    Holding the low-thrust light longer before rotating is what removed the throw. Only
    secondary sources give the low-thrust phase's throttle: 40 % minimum.
  - *Model gap.* The model lights and rotates together, then throws 33–67 m/s (item 7b bench).
    The flown sequence is: three engines lit at about 1 km with the axis still across the fall;
    3–4 s of low thrust; a 2–3 s rotation; a 10–20° post-vertical lean; three engines to about
    10 s; then two.
  - *Candidate gates* (all flights above):
    - first light at 0.9–1.1 km and 94–102 m/s;
    - vertical 4.75–6 s after first light;
    - speed rise ≤ 1 m/s through the flip;
    - peak deceleration 10–14 m/s²;
    - 3→2 at 10–12 s;
    - burn 17–21 s.
- **The low-thrust start in the model (2026-12-08).**
  - *What was built.* A Raptor start hold (`Part.StartHoldSeconds`/`StartHoldThrottle`): a
    lit engine stays at a low chamber pressure, below the 40 % running floor, before its
    ramp. The catch burn holds the belly-flop attitude during it and can keep the engines
    held into the pitch-up until a release tilt (`ignitionHoldSeconds`,
    `ignitionHoldThrottle`, `ignitionHoldReleaseTiltDegrees` in the catch-burn profile). It
    ships off.
  - *The hold itself matches.* From the game's 50/60/120 Hz ignition states, a 3 s hold at
    10 % ends 3.4 s after ignition, the pitch-up starts 5.1–5.3 s after it, and the attitude
    stays within 5° of the belly flop. The speed rises 1.2–1.4 m/s against the flown < 1 m/s;
    most of it is the 11 m/s sideways push of the held engines along the horizontal axis.
    Gate: `Flight15FlownLandingBurnTests`.
  - *The flip after it does not.* At the 40 % floor on the 6° gimbal the rotation takes
    4–6 s (flown: 1.75 s on the Flight 15 icon, 2–3.25 s on the other flights). Vertical
    comes 9.3–9.8 s after first light at 420–450 m (flown 5.5 s, about 0.6 km). The throw
    is 98–107 m/s, the speed rise through the flip 25 m/s, and the 50/60 Hz ignition states
    end in a missed approach.
  - *Gimbal ±15° (reported) shortens the rotation to 3–4 s* on the chapter bench. Vertical
    then comes about 7.3 s after first light at about 690 m, and the ship holds a 30–36°
    retrograde lean for about 4 s afterwards, as the Flight 15 drone shows. The throw
    stays 57–90 m/s. A 30°/s gimbal rate does not help.
  - *A release tilt (mainstage half way through the rotation, as the Flight 15 plumes
    suggest) cuts the throw to 40–45 m/s and the speed rise to about 4 m/s.* But the held
    engines cannot turn the ship. At 10 % thrust the rotation stalls or takes 5 s or more.
  - *Aerodynamic pitch-up.* With the forward flaps deployed and the aft flaps folded, the
    model's moment trims the belly flop near α 110°. Chen 2025's CFD with the same flap set
    trims above 100° (C_M crossing zero between 100° and 130°), so the shape agrees. At
    100 m/s and 215 t the model's moment at α 90° is 4.7 MN·m, about 0.1 rad/s² on
    4.8 × 10⁷ kg·m², and it fades to zero by α 110°. That cannot start a 25°/s pitch-up on low
    thrust. Chen's absolute magnitude is unknown because the paper does not state its
    reference area.
  - *Geometry.* The game lights 1.1–1.3 km short of the tower horizontally and reaches the
    cradle only through an 80–100 m/s throw. On the chapter bench a 148 t ship (main tank
    empty, landing on the headers) still falls at about 120 m/s at 2 km. The 215 t seed puts
    it 7 km off, so the glide needs re-seeding before that mass can be flown.
  - *Next.* The flown sequence needs a rotation of about 2 s with little thrust along the
    still-horizontal axis. The model has neither the aerodynamic pitch authority nor the
    low-thrust gimbal authority for it. The data that would settle which one is missing are
    a flap-deflection C_M with its reference area (Chen 2025 or Li 2022 figures), and the
    landing mass and pitch inertia (Chen gives 1.25–3.2 × 10⁷ kg·m² at 120–135 t; the model
    has 4.2 × 10⁷ at 148 t).

- **Mass properties decide the flip (2026-12-08).**
  - *Three independent CFD/optimal-control models agree; the model sits outside all three.*
    Pitch inertia: Chen 2025 1.25–3.2 × 10⁷ kg·m² (120–135 t); Chen et al. 2023 (MDPI
    Mathematics 11(2) 288) a uniform cylinder, (1/12)·m·(6r² + l²) ≈ 2.6 × 10⁷ at 120 t;
    Li 2022 I_y/I_x = 7 at 140 t, about 2 × 10⁷. The model has 4.2 × 10⁷ at 148 t. Centre of
    mass: Li 0.58 L and Chen 2025 0.60 L from the nose; Chen 2023 puts it 2.5 m aft of the
    centre of pressure (l_cg 20 m, l_cp 22.5 m on 50 m). The model has about 0.52 L, ahead of
    the planform centroid, so its body alone is stable in the belly flop.
  - *Why it matters.* Three Raptors at the 40 % floor (3.2 MN) on a ±15° gimbal with a 20 m
    arm give about 1.7 × 10⁷ N·m. On 4.2 × 10⁷ the bang-bang 90° rotation takes at least
    4 s, so the flip spends about 4 s at the floor and adds about 85 m/s: 35 m/s off the
    descent and a 75 m/s throw. The flown flip (2–3 s, no speed rise) needs about half that
    inertia or an aerodynamic pitch-up the forward-centred model cannot produce.
  - *What that does to the catch at the data-backed 148 t.* With ±15° and a 2 s start hold,
    the bench timing matches the flown one: pitch-up 3.4 s and vertical 6.2 s after light,
    at 610 m. But the ship arrives vertical at 68 m/s down with 75 m/s sideways, against
    about 80–87 m/s down and about 40 m/s sideways flown. Two Raptors at their floor
    (1.54 g at 148 t) then over-brake the descent: it stops 340 m above the cradle, crawls
    down on one engine, and runs the 20 t of header propellant dry about 35 s after light.
    Nothing below the flip fixes this. Tried and rejected on the chapter bench: ignition
    leads 200–1100 m, braking decelerations 9–12 m/s² (they move the ignition below the
    flown 0.9–1.1 km), retrograde steering, the approach-velocity schedule, a retrograde
    flip, and a fixed-final-time (Apollo-form) polynomial braking law. From the post-flip
    state no plan stays above the two-engine floor.
  - *Shifting mass aft alone does not work.* Moving 8–15 t of dry mass from the nose to the
    engine bay (centre of mass 24.9 m) saturates the aft flaps at 90° in the glide, which
    then oscillates at up to 22°/s and misses by 12–45 km. So the flap and body aerodynamics
    would have to be re-checked against Li 2022's trims with the papers' centre of mass, not
    the current one.
  - *A defect found on the way.* The Flight 12–15 ship carries the 6 t, 3.5 m V3 hot-stage
    ring (`starship_v3_hotstage_flight12`) below its engines after separation. The
    separation logic keeps every decoupler on the upper stage, but V3 integrates the ring
    into the booster. The landing ship is therefore 57.5 m and 6 t heavier at the tail than
    it should be. It also carries `starship_landing_gear` (3 t), which a caught ship has no
    use for.
  - *The 215 t game chapter.* It still catches, but in 46–60 s against the flown 17–21 s.
    A 2–3 s start hold makes it unreliable: 2 of 3 rates miss at 2 s on 6°, and 4 of 6 runs
    miss on 15°.
  - *Next step.* Re-derive the V3 ship mass properties as one change:
    - move the hot-stage ring to the booster;
    - drop the landing gear from the catch ship;
    - set the dry centre of mass and gyration against the published 0.58–0.60 L and the
      2–3 × 10⁷ kg·m² inertia;
    - re-check the flap trims against Li 2022 at that centre of mass;
    - re-run the Flight 12/14 gates;
    - then re-tune the 148 t catch.
- **Correction: the papers' mass properties are assumptions, not data (2026-12-08).**
  - *Inertia.* None of the three papers measures the ship. Chen et al. 2023's own uniform
    cylinder, (1/12)·m·(6r² + l²), evaluated at the model's 142 t and ship length, gives
    3.6 × 10⁷ kg·m²; the model without the ring has 3.77 × 10⁷. The 2–3 × 10⁷ in the papers
    comes from their lighter, shorter assumed ships, so it is no evidence that the model's
    inertia is wrong.
  - *Centre of mass.* Putting the dry centre at 0.58 L breaks the hypersonic entry: the
    trimmed angle of attack moves to 114–125° against the flown and modelled ~70°. Trim at
    2 km and 115 m/s with the ring removed (flap deflection 0 folded, 90 broadside):

    | Flaps (fwd / aft) | CG 0.533 L (model) | CG 0.58 L | Li 2022 aero at CG 0.58 L |
    |---|---|---|---|
    | 90 / 90 | 77° | 92° | 89° |
    | 10 / 90 | 60° | 77° | 65° |
    | 90 / 10 | 106° | 116° | 120° |

    The CG and inertia changes were therefore not adopted.
  - *The hot-stage ring.* Moving it to the booster (with the booster re-rooted below the
    separation part) is correct for V3, but it makes the landing ship 6 t lighter. That pushes
    the three-engine floor deceleration further above the flown peak (model about 15 m/s²
    against 10.6–13.9 m/s² on all overlays): the ship over-brakes vertically after the flip,
    crawls down on one engine and, in the moving-world Flight 14 exploration chain, runs its
    20 t of headers dry 3.5 m above the water. More header propellant (24 t) only funds a
    hover at 520 m. The move needs the ship mass budget re-estimated with it and is held back.
  - *Roll in the belly flop.* The same lighter ship exposed a roll limit cycle in the Flight 14
    subsonic descent (0.7 rad/s bursts at 8.6 and 3.3 km): the torque-space flap allocation
    gives up roll first when the flaps sit near their stops, because roll inertia is about
    25 times smaller than pitch. The descent now solves the flaps in angular acceleration
    (inverse-inertia weights, as the catch glide and burn already do). The roll stays below
    0.05 rad/s and the flaps stay symmetric (about 45° each) through the subsonic descent.
- **Where the catch burn's time goes: the roll onto the arms (2026-12-08).**
  - *In game today* (`flight15catchverify`, single-burn chapter, 215 t at ignition): caught at
    50, 60 and 120 Hz with `limitExceeded=False`. Engines go 3→2 at +7.2–7.3 s, 2→1 at
    +25.8–26.3 s and off at +38.2 / 46.9 / 56.0 s, with the catch at +40.6 / 49.1 / 60.6 s.
    Flight 15 flew 3→2 at +11 s, 2→1 at +17.25 s and caught at 18.6 s.
  - *The flip itself is not the gap.* On the game's ignition states the pitch rate peaks at
    22–26°/s, the rate on the Flight 15 attitude icon, and vertical comes 5.1–5.9 s after
    light (flown 4.75–6 s). A ±15° gimbal or a gimbal rate of 30–100°/s changes neither the
    rotation nor the 75–90 m/s throw. Bang-bang on three Raptors at the 40 % floor and ±15°
    gives a 90° rotation of about 2.7 s and a throw of about 38 m/s, close to the roughly
    40 m/s that the Flight 15 drone's retrograde lean brakes.
  - *The single-engine hover is the gap.* The ship reaches 28 m above the arms 28 s after light
    with no drift. It then hovers 3–4 m above them on one Raptor at 62–72 % for about 28 s,
    rolling at 2.9°/s until its pins face the arms. The glide approaches the cradle radially,
    50–88° off the east-west arm axis, so the flip plane does not contain the arms. Flight 15
    returned from the west along the arms and flew its last Raptor alone for 1.4 s.
  - *Approach along the arms (`glideApproachAlongArms`, off).* The glide's approach axis and the
    high-speed guidance's ignition point move onto the arm line, on a side of the tower chosen
    once. On the bench chapter entry the burn falls from 37.3 s to 28.6–29.6 s at 50 and
    60 Hz, with 3–4 s on one engine instead of 11 s. At 120 Hz the high-speed glide overflies
    the tower near 13 km, arrives 280–320 m across the arm line, and the terminal glide (drift
    only along the nose) cannot remove it. In the game, whose entry sits 3.2 km across track from
    the bench's for a cause not yet identified, all three rates miss (ignition 444–511 m out,
    nose 20–34° off the tower). Not adopted.
  - *Next.* Find why the game and bench entries differ by 3.2 km. Then close the cross-track
    onto the arm line in the high-speed glide (above 10 km, where lift still has authority),
    and re-seed the chapter for an approach from the west along the arms.
- **The 3.2 km game/bench entry offset was a lift reversal of arbitrary sense (2026-12-08).**
  - *Finding.* The chapter enters lift down and the guidance asks for lift up from the first
    step: a 180° bank about the flow, whose shortest path is ambiguous. At 200–4,000 Pa the
    flaps take over a minute to roll the ship (the reference sits on its 6° lead limit the whole
    time), and the side it rolls through is set by rounding. From the same 70 km entry the game
    rolled toward the cradle (axis −0.23 across track at 40 km) and the bench away from it
    (+0.23); the sideways lift of the slow roll opened about ±1.6 km of crossrange. Flown from
    the game's own 40 km state the bench ignites 371 m from the cradle, against 380 m in game.
    The bench's other reimplementation (the entry-corridor lift limit the director carries above
    1 km/s) was checked and made no difference; it is now one shared method,
    `TowerCatchGlideGuidance.LimitEntryLift`.
  - *Change.* The physical glide reverses through the cradle's side
    (`TowerCatchPhysicalGlide.ReverseThroughCradleSide`): while its reference lift is more than
    90° from the request it aims at the lift banked 90° toward the cradle. The game and bench
    now agree from the game's seed (143.14 km upstream, 3.10 km north): ignition 378–385 m
    out at 50/60/120 Hz in both, and the bench reads that seed (`FromGameEntry`) instead of its
    own −50 m. In game the catch now comes at +35.2 / 36.1 / 33.9 s (was 40.6 / 49.1 / 60.6),
    `limitExceeded=False`.
  - *Cross-track above 10 km has no handle.* Between 25 and 10 km the belly flop flies
    76–85° angle of attack, where the hull makes almost no lift: banking harder on the
    crossrange (a 300 m authority instead of 1.5 km) moved the 12.5 km arrival by under a
    metre, radial or along-arms. The crossrange is closed by the terminal glide's drift, below
    160 m/s. The radial ignition point lies on the ship–cradle line, so it has no crossrange.
  - *Remaining time.* On the bench from the game's seed the approach is already within 1–4°
    of the arm axis and the roll error stays under 3° through the braking. The time goes to
    (a) a high, gentle braking: `brakingDecelerationMps2` 7 lights at 1.55 km and 122 m/s,
    where 10–10.5 lights at 1.2–1.24 km with a 13–14 m/s² peak and 3→2 at 9.5–10.3 s, inside
    the flown 10.6–13.9 m/s² and 10–12 s, and (b) the last metres: on one Raptor at the
    cradle the roll error jumps from 0 to about 28° as the pins reach the arms 2–4 m off, and
    the ship climbs back to the 3 m hold and rolls back at about 2°/s, 15–25 s in all. Not
    adopted yet: the braking change alone leaves the burn at 27–48 s until the contact roll is
    understood. With 10.5 m/s² and a 340 m lead the bench burn is 28.3 / 27.2 / 70.3 s at
    50 / 60 / 120 Hz, with 13.7–23.7 m/s² peaks, so it is not robust. The flip throw (61 m/s)
    crosses the cradle still at about 41 m/s and runs 40–60 m past it; a longer lead (400–490 m)
    lengthens the burn (29–34 s). The existing engine holds (`twoEngineHoldAllowsHover`,
    `twoEngineMaximumLateralSpeedMps`, `threeEngineHoldUntilRollAligned`,
    `singleEngineMaximumTiltDegrees`) give 29–32 s; adding `lateralAuthorityMps2` 1.5 never
    finishes. A tighter `alignedMissM` (1.5 m) gives 40–82 s. Two Raptors at their 40 % floor
    out-thrust the ~180 t ship, so the current terminal phase must hover on one; Flight 15 ran
    one engine for 1.35 s in a continuous descent. Matching it needs a terminal phase that
    nulls the lateral throw on two engines while still descending, without the 3 m hold.
  - *Side-channel trials (2026-12-08, bench chapter, 50/60/120 Hz).* The overshoot is not a
    planning error: the side plan's horizon is already shorter than the no-overshoot bound
    3d/v, so capping it there changes nothing. The planner under-delivers: on three engines it
    commands about 7 m/s² and the ship brakes at about 5 m/s². Re-identifying the plant is the
    next step, because `lateralPlantByEngines` was fitted on the 215 t bench and the catch ship
    weighs about 180 t. Lowering the gain K by hand (0.6 and 0.8) makes the burn 31–59 s. A
    feedback stopping law (v²/2d toward the cradle, with cross-track damping) reaches the
    cradle at about 14 s, as flown, at 60 Hz (25.2–25.9 s). At 50 and 120 Hz it gives 33–67 s:
    the tilt still brakes after arrival and throws the ship back at up to 12 m/s. Adding a
    lead, or a flown speed schedule below the gate (gain 0.5–1/s, above the ~0.3 rad/s that the
    reversal zero allows), diverges. A shorter minimum horizon (2.5–4 T_z) diverges on one
    engine. Holding three engines while the throw exceeds 25 m/s moves 3→2 from 7.2 s to
    10.3–10.5 s, close to the flown 11 s. It is not adopted: at 120 Hz the burn grows from
    29.6 s to 36.5 s. None of these beats the shipped profile, which runs 29.4–29.7 s at all
    three rates on the bench.
  - *Closed-loop plant fit (2026-12-08).* The command and the measured side acceleration were
    logged per step on four chapter runs and fitted to `K(1 − T_z s)/(T²s² + 2ζTs + 1)`.
    During braking the ship weighs 190–208 t, not 180 t. Only the two-engine segments fit
    usefully: K ≈ 1.3, no reversal delay, T ≈ 0.7 s, ζ ≈ 0.5, with residual 1.2 of 2.0 m/s².
    The three-engine segments start in the flip transient and the one-engine segments are too
    short, so both fits are meaningless. Flown on the bench, a two-engine plant of
    (1.2, 1.0 s, 0.8 s, 0.7) gives 23.6–25.3 s at the nominal entry. With ±150 m entries it
    gives 25.6–49.5 s, and with the 7 m/s² braking 55–68 s. Its neighbours, and its
    combinations with the three-engine hold or a re-fit three-engine plant, scatter from 23 to
    75 s. The catch time is chaotic in these parameters, so no fitted plant is adopted. The
    remaining gap goes back to the flip throw (about 60 m/s; on the flown flips the speed does
    not rise) and to the mass properties that set it. A step-response identification would
    need a command-injection hook in `TowerCatchBurn`.
  - *Retrograde lean after the flip (same day).* On the bench chapter (10.5 m/s² braking,
    50/60/120 Hz), aiming the flip at the retrograde (`flipAimsRetrograde`) brakes the throw,
    but the 380–560 m leads stop short in a missed approach. The 250–330 m leads catch in
    22.9–53.6 s. Adding retrograde predictor steering (`retrogradeSteeringMaximumDegrees`
    20–30) gives 27.8–74 s. Every run still steps to one engine near 19 s and crawls over the
    cradle on it. Not adopted.
  - *148 t from the current chapter seed (same day, after the lift-reversal fix).* With the
    main tanks emptied (148 t, landing on the headers), the seed shifted 2,000 m north and
    6,370 m downstream lights at 1,264 m and 107 m/s, 383 m from the cradle, with no glide
    toward it. The burn as tuned for 215 t then fails in three ways:
    - the engines sit at their 40 % floor throughout, and the ship stops 505 m up;
    - the flip throws 75 m/s, and the ship passes the cradle at 7 s;
    - the fittings end the flip 63° off the arms. This is the approach geometry, not a roll
      kick: the shifted seed arrives about 60° off the arm axis, while the 215 t seed arrives
      within a few degrees of it, and a flip roll-damping gain of 2–12 changes nothing. Roll
      alignment waits for tilt below 10° and clearance below 150 m, so the ship never reaches
      it.

    The headers run dry at 33.8 s. The flown timeline does not fix the mass either. A gentle
    three-engine phase (3→2 at 11 s, still about 50 m/s at 0.3 km) at a 40 % floor implies
    about 170–195 t. The 10.6–13.9 m/s² peak deceleration implies about 140 t. Choosing
    between them needs the landing mass or the Raptor 3 minimum throttle. The bench `Fly`
    accepts `chapter:north:upstream` for these seeds.
  - *A 33 % Raptor floor (same day).* Secondary sources say the Raptor's low end stayed near
    90 tf while its rated thrust rose. That would put the Raptor 3 floor near 33 %, about
    86 tf on the model's 2.55 MN sea-level engine, against 104 tf at 40 %. On the bench at
    215 t it gives 30.3–48.7 s (40 %: 29.4–29.7 s). At 148 t it lights at 971–1,274 m and
    105–107 m/s, close to the flown values, but still throws 67–69 m/s and runs the headers
    dry at about 33 s (one 120 Hz run catches at 32.9 s). The floor alone does not close the
    timeline. The 148 t burn still has to be redesigned around the flip throw and roll. Not
    adopted. The bench `Fly` takes a `catalogEdit` for these trials.
  - *Burn redesign at 148 t (same day, not adopted).* These runs commit to 148 t, the mass
    whose belly flop falls at the flown 100 m/s, and turn the arms onto the approach at
    ignition (bench `alignArms`), so the burn is studied apart from the glide heading. Glide
    seeds at 148 t arrive 21–83° off the arms. Lighting happens at 956–996 m and 104–107 m/s,
    as flown. The trials:
    - With a 33 % floor, three Raptors held while the throw exceeds 25 m/s, a v²/2d stopping
      law and one-at-a-time engine steps, the run steps 3→2 at 10.6–13.1 s (flown 11 s) with
      a 10.5–12.9 m/s² peak (flown 10.6–13.9).
    - The three-engine phase still brakes the descent harder than flown: about 19 m/s at
      0.17 km against about 50 m/s at 0.3 km. Two Raptors at their floor cannot descend at
      148 t, so the ship stops about 140 m up and crawls down on one engine. The headers run
      dry at 31–34 s.
    - A 2–3.5 s low-thrust start (10 %) raises the throw to 78–94 m/s and ends in a missed
      approach, as in the earlier start-hold trials.

    The flown three-engine phase brakes less than three Raptors at a 33–40 % floor do at
    148 t. Matching it needs either a heavier ship (about 170–195 t, inconsistent with the
    flown belly-flop speed under the current drag law) or a lower effective floor.

    The stopping law and the one-at-a-time engine steps from these trials are now burn
    options, off by default (`lateralStoppingMargin`, `lateralStoppingCrossGainPerSecond`,
    `engineStepDownOneAtATime`), with unit tests and a bench test. The step rule only stops a
    skip inside one frame: 2→1 can still follow on the next frame. The open item for the
    tail is a terminal planner that respects the thrust bounds of each engine count, keeps
    lateral authority through 3→2 (8.5 → 5.7 m/s² at the floor) and fits the ~20 t header
    budget (about 18 s of burn).
  - *Tail read off the Flight 15 overlay altitude (same day).* The SpaceX overlay crossings
    (`landing_flip_video_timing.json`, `flight15_spacex_telemetry`) give descent rates of 67,
    56, 45 and 22 m/s between 0.55, 0.45, 0.35, 0.25 and 0.15 km. With the sim's catch pins at
    69 m above grade and the overlay reading about 0.14 km at the catch, Flight 15 stepped
    3→2 about 150-165 m above the pins at 45-50 m/s, and two Raptors (about 45 % throttle)
    braked about 6.5-7 m/s² onto the pins. Against this, at 148 t with a 33 % floor, the model
    matches the flown rates to about 9.4 s and then brakes too hard: 33 m/s against 45 m/s
    between 0.35 and 0.25 km. Three Raptors at that floor, leaning 30° with drag, cannot
    descend as fast as Flight 15 did.
    - A 28 % floor, a terminal segment from 150 m at 6.5 m/s², and a hold on three engines
      while v²/2d exceeds 0.6 of two engines' side authority (`twoEngineLateralStoppingFraction`)
      catch at 50, 60 and 120 Hz for leads of 420-480 m (11 of 12 runs).
    - In those runs 3→2 comes at 11.3-12.5 s (flown 11.0), 2→1 at 18.1-18.6 s (flown 17.25),
      vertical at 5.6-5.7 s (flown 5.5), and the peak deceleration is 12.8-16.3 m/s²
      (flown 10.6-13.9). The stopping law is not needed.
    - Without the hold, 3→2 comes at 9.1-9.4 s.
    - Pinned by `CandidateAt148TonnesSchedulesTheEnginesAsFlown`; not adopted.

    The last engine still runs for 8-12 s against the flown 1.4 s, so the burn lasts 27-31 s.
    The 3-engine braking overshoots the cradle (throw about 62 m/s at 30° of lean), and the
    ship ends up hovering 10 m up and 15-20 m along the arms. One Raptor then creeps it in
    on the lateral planner's 9 s horizon.

    Two dead ends from these trials:
    - Aiming the flip at the retrograde direction makes the runs nearly rate-independent but
      overshoots the lean to 40°. It stops the side speed 28 m short, and the leaned ship,
      already on two engines, then slides about 100 m away.
    - Holding three engines until the axis is within 8-15° of vertical, a time-optimal flip
      (authority 0.5-0.7) and braking attitude gains of 3.5-5 are all worse.

    The 28 % floor is below the about 33 % of the secondary sources. It is a calibration
    against the overlay, not a published value.
  - *Shortening the single-engine tail (same day, not adopted).* All runs start from the
    148 t candidate above.
    - A retrograde-aimed flip with flip attitude damping 7 (instead of 3.5) no longer
      overshoots the lean. It catches 6 of 6 at 50, 60 and 120 Hz for leads of 380 and 420 m,
      with 3→2 at 11.2-11.9 s and 2→1 at 17.7-18.2 s. The tail still lasts about 10 s, because
      the ship still passes the cradle at 35-40 m/s near 10 s and comes back from 60-70 m.
    - None of these shortens the tail:
      - keeping the second engine through a hover (`twoEngineHoldAllowsHover`): the headers
        run dry at 35 s;
      - a 6 m hold clearance;
      - lateral horizons of 3-4 T_z: at 3-3.5 T_z the approach is missed, and 4 T_z runs dry;
      - the approach-velocity schedule (gain 0.6-1, κ 0.3-0.5).
    - A 2-3 s start hold at 10 % throttle with release at 30-50° of tilt never completes the
      flip: the ship reaches the ground still tilted, or is lost. The flaps and the gimbals at
      10 % cannot pitch the ship up within the 2 s seen on the tower camera.
    - *Pinned robust configuration (2026-12-09).* A retrograde-aimed flip with damping 6-6.5
      catches 18 of 18 runs: leads 360-440 m at 50, 60 and 120 Hz. It has vertical at
      5.3-5.5 s, 3→2 at 10.0-12.4 s and 2→1 at 17.8-18.0 s. The burn lasts 27.4-30.0 s,
      against the flown 18.6 s, and the peak deceleration is 14.5-21.5 m/s², against the
      flown 10.6-13.9. `RetrogradeFlipCandidateAt148TonnesCatchesAtEveryRate` pins lead
      400 m. The game profile is unchanged.
    - Three variants do not help:
      - leads of 480-600 m: none of the 24 runs catches; the headers run dry or the
        approach is missed;
      - a 35-40° tilt limit: the catch still holds at 360-400 m, but the peak rises to
        21-29 m/s² and the tail is unchanged;
      - a higher flip throttle (`flipRotationThrottle`, tried and removed) gives no benefit.

    - *Where the tail comes from (2026-12-09 trace, lead 400 m, 60 Hz).*
      - The glide reaches ignition 403 m short of the cradle, at 0.3 m/s sideways.
      - The flip alone throws the ship toward the tower: 61 m/s by 5.7 s.
      - When the ship is vertical (6.4 s) it is 154 m out. Braking at the 30° cone
        (about 9 m/s²) needs about 200 m, so the ship passes the cradle at 36 m/s near 9.6 s.
      - It comes back on two engines and then on one, at under 5 m/s, over about 10 s.
      - A 500 m lead still crosses the cradle at 20 m/s (13.5 s), and the descent then levels
        at 10 m about 30 m off.
      - The vertical schedule and the engine steps match the flight up to 11 s. The extra
        time is all lateral.
    - *What the flown overlays require.* Flights 11-14 show under 1 m/s of speed rise
      through the flip, and the overlay icon leans 10-20° for 3-5 s after vertical. Flight 15's
      drone shows about 25-30°. A 10-20° lean at the flown vertical deceleration brakes only
      about 15-40 m/s sideways, so the flown flip throws at most about 40 m/s. With the flown
      vertical schedule (about 47 m/s at 11 s), 61 m/s cannot be stopped by 11 s inside the
      flown lean.
    - *Angular authority budget (148 t, pitch I = 4.2e7 kg·m², centre of mass 27.6 m above
      the datum).*
      - The flown pitch-up reaches 25-40°/s within about 1-1.5 s of its start, while the
        plumes are still short. That needs about 20-30°/s².
      - The model's three centre Raptors give about f·31°/s² at the 6° gimbal and f·77°/s²
        at 15°, where f is the throttle fraction. At the 28 % floor that is 9°/s² and
        22°/s².
      - The flaps give about 0.1 rad/s² (6°/s²). On the 10 % start hold they stall the
        pitch-up near 61° of tilt and drive ±30° roll swings.
      - The model must therefore rotate on mainstage thrust, and thrust along a still-tilted
        axis is the throw.
    - Tried on 2026-12-09, none shortening the tail:
      - a 15° gimbal with flip damping 4-6.5 (throw 54 m/s, vertical 4.1-4.9 s; catches
        only at 300-350 m, 27.6-33.6 s burns);
      - a 3 s start hold at 10 %, with and without the 15° gimbal (throw 67-82 m/s, vertical
        7.7-9.6 s, no catch);
      - holding until 60-75° of tilt (the flip never completes);
      - attitude gains 3.3-6.6 (all miss);
      - the time-optimal flip at 50-80 % of the gimbal envelope (it never leaves the flip
        phase, or the vehicle is lost).

    - *Later the same day.*
      - *Flap area as an upper bound (bench what-if).* Scaling every flap's hull-axis length
        by 2 and by 3 (area and moment with it) breaks the glide: the ignition point misses by
        5-11 km. On the burn itself:
        - with the start hold at 10 % and release at 50° of tilt, the throw falls to 28-30 m/s
          and the speed rise to 0 m/s, but the pitch-up still starts only at 4.6-4.8 s. At
          3× the ship is vertical at 9.6 s, against the flown 5-6 s; at 2× it never
          completes the flip;
        - without the hold, the throw falls to 44 m/s at 2× and 34 m/s at 3×, with vertical
          at 6.5 and 5.7 s.

        Even three times the measured flap area cannot give the flown 2-3 s pitch-up on
        low-thrust engines, so a calibrated flap moment is not a credible fix.
      - *A tail-first arrival.* Chen et al. 2025 start their flip with 18.8 m/s of horizontal
        speed. Adding 10-20 m/s away from the tower at ignition leaves the throw near 55 m/s
        and raises the peak deceleration to 20-53 m/s².
      - *Sources searched.* A Raptor gimbal of ±15° is widely reported (Everyday Astronaut;
        spacecraft-models cites a SpaceX clip of a 15° firing). The repo's 6° is an unsourced
        control-authority estimate, but 15° alone does not close the gap (above). Chen et al.
        2025 (arXiv 2508.06520) run CFD on the flaps but publish no coefficients; their vehicle
        values (120-135 t, J 1.25-3.2e7 kg·m², ±10°, 25 % floor, 2.4 s flip) are assumptions.

    - *Drone attitude against the model (2026-12-09, `flight15_drone` series).* The Flight 15
      drone shows 55° to 0° of tilt in 2.75 s (about 20°/s); the model at lead 400 m takes
      about 3 s for the same span. The mid-flip rate is therefore not the gap. What differs is
      the overshoot: the drone reaches −20° 1 s after vertical and −30° about 2 s after, holds
      it about 1 s, and comes back to vertical over 4.5 s. With the 6° gimbal and flip damping
      6.5 the model is at −14° 1.3 s after vertical.
    - *Best flown match so far (bench).* A 15° gimbal (the widely reported Raptor range), flip
      damping 5 and a 300 m lead (60 Hz):
      - the overshoot leans 27° and nulls the throw by about 11 s (2 m off, about 5 m/s);
      - the peak deceleration is 13.9 m/s², inside the flown 10.6-13.9.

      Up to 11 s this matches the drone and the overlay; 3→2 comes early, at 8.3 s against 11.
      Caught at 60 and 120 Hz; at 50 Hz the headers run dry. The tail that remains is upright,
      on two Raptors:
      - the lateral plan reverses the tilt as the ship crosses the cradle, and the attitude
        loop takes about 2 s to follow (aim 16°, tilt stays at 3°), so the ship coasts out
        to 19 m;
      - the five-zero-time horizon then closes that 19 m at about 0.5 m/s², and the descent
        levels at 10 m: cutoff at 28 s.
    - *Faster upright attitude (tried, reverted).* A separate braking proportional gain of
      3.3-6.6, against 2.2, applied below the terminal gate, with or without a 3-4.5 s
      terminal lateral horizon:
      - at the gate the upright two-engine ship diverges: the throw grows to 75-130 m/s and
        the ship is lost or misses;
      - the terminal horizon alone runs the headers dry.

      The upright two-Raptor loop cannot be made faster with gains: an off-axis pair plus
      crossflow on a finless hull limit it.

    - *Velocity schedule below the gate only (tried, reverted).* On the 15° / damping 5 /
      300 m base, the approach-velocity schedule (gain 0.4-1.0 per second, position gain 0.3-0.6
      per second) applied only below the terminal gate runs the headers dry in all 18 runs
      (31-33 s). It is worse than the receding-horizon plan.

    - *Gimbal slew rate and terminal gates (tried, no gain).* Raising the Raptor gimbal
      slew rate from 10 to 20-40°/s changes nothing on either gimbal range: the step to one
      engine stays at 17.8-17.9 s and cutoff at 28 s. No Raptor slew rate is published; the
      Raptor moved to electric TVC after Flight 2.

      The single-engine tail is the alignment hold: the ship holds at the hold clearance until
      the miss is under `alignedMissM`, then closes 10-19 m on one Raptor at no more than
      2 m/s. None of these shortens it:
      - a stopping margin of 1.0-1.5;
      - a terminal gate at 60 or 100 m (against 150);
      - an aligned miss of 10 m.

      The miss must be nulled while two engines still descend, which needs the faster
      upright attitude loop recorded above.

    - *Where the miss comes from, and terminal-phase trials (2026-12-09).* In the
      10-11.7 s window the ship is on two engines and upright. Its tilt is 3-8° against the
      motion, and the thrust-axis side acceleration is about 0. Yet the measured side
      acceleration is +2 to +3 m/s² toward and past the cradle. The likely cause is the
      gimbal side force of the attitude correction, which reverses before the tilt can (the
      right-half-plane zero of the identified plant). The trace did not record gimbal
      deflection, so this is inferred, not measured. The ship crosses the cradle at
      7 m/s and drifts out to 19 m, and one Raptor then closes that.

      Re-identifying the side plant at 148 t gives values within 10% of the declared model.
      On two engines: K 1.16-1.29, T_z 1.52-1.63 s, T 0.90-1.06 s, ζ 0.86-1.13. The gimbal
      range (6° or 15°) makes no difference, because the control gains are scaled to the
      same nominal torque. The declared plant is therefore not the error.

      None of these shortens the tail:
      - a fixed-endpoint terminal phase, with the catch scheduled 6-9 s after the 30 m gate
        and a shrinking horizon down to 2.5-3.5 s. The ship arrives at the gate already
        17-19 m off, the short horizon oscillates, and the propellant runs out;
      - a side-model observer time constant of 0.15-3 s;
      - a braking flap share of 0-1;
      - an alignment hold at 12-25 m. The ship hovers there earlier, and the second engine
        goes earlier;
      - keeping two engines through the hover (`twoEngineHoldAllowsHover`). Two engines
        close the 18 m no faster, and the propellant runs out at 34-36 s.

      The miss has to be prevented before the gate, not recovered after it.

    - *The miss is an attitude-bandwidth limit, not a guidance one (2026-12-09).* Trace of
      the aim against the tilt (gimbal 15°, flip damping 5, lead 300, 60 Hz):
      - At 8.6-9.9 s the plan commands acceleration toward the cradle (aim 11-15° forward).
        The ship is braking at about 10 m/s² and would otherwise stop short.
      - From 10.7 s it commands braking, and the aim ramps to 35° back by 11.7 s.
      - The ship stays within 0-6° of vertical, leaning forward, for 2 s. Its side
        acceleration toward the cradle is about 9 m/s², so it crosses the cradle at 16 m/s.

      The attitude law is a plain PD on the pointing error (kp 2.2, kd 6.0, both scaled to
      the gimbal range). Its slow pole sits near kp/kd ≈ 0.37 rad/s, about 2.7 s, whatever
      the gimbal authority. The flown drone attitude reaches 30° back about 1.75 s after
      vertical.

      Trials that make the loop faster all destabilise the burn:
      - braking damping kd 2.5-4.5: missed approach or vehicle lost;
      - aim-rate feedforward of 0.5-1.0 of the aim's own turn rate, capped at 10-25°/s:
        braking leans of 35-105° and missed approaches;
      - earlier, a larger kp, global or braking-only.

      An offset-tracking cost along the side plan (an LQ term of 0.003-1 /s⁴, so the plan
      does not carry the ship past the cradle) also changes nothing. The plan is not the
      limit; the tilt cannot follow it. Closing the tail needs a powered attitude loop that
      is both faster and stable on the finless upright airframe: a rate-command inner loop
      with a model-based outer loop, identified like the side plant. A further gain sweep
      on the current PD will not do it.

    - *The two-engine tilt authority is a physical limit; keep three engines longer
      (2026-12-09).*

      **Measured authority.** Re-identified on the 148 t bench (two Raptors near hover,
      gimbal 15°), the gimbals give only b ≈ 0.27 rad/s² (15°/s²). Leaning 30° and stopping
      therefore takes at least 2·√(θ/b) ≈ 2.8 s under any control law.

      **Faster control laws fail.** The bench tried:
      - pole placement on the measured b (ω 1-2 rad/s, ζ 0.8-1.2);
      - a fixed PD with kp ×2-4.

      Both oscillate even on the identification bench (fitted ζ 0.1-0.3, side dips of
      10-35 m/s²), with a 10, 40 or 200°/s gimbal slew. Fed to the burn, the pole placement
      loses the approach.

      **The flown lean is a three-engine manoeuvre.** The flown 30° lean comes right after
      vertical, on three Raptors at high thrust (b ≈ 0.5 rad/s², about 2 s), and the third
      engine stays lit to about 11 s. On the bench the step to two engines came at 8.3 s,
      and the reversal fell to two engines.

      **Holding the third engine.** With `twoEngineMaximumLateralSpeedMps` 3 (three engines
      until the side speed is under 3 m/s) and `lateralMinimumHorizonPerZeroTime` 4 (base:
      gimbal 15°, flip damping 5, lead 300), at 60 and 120 Hz:

      | Event | Bench | Flown |
      |---|---|---|
      | 3→2 engines | 13.1-13.5 s | about 11 s |
      | 2→1 engine | 18.5-18.6 s | 17.25 s |
      | Catch | 21.6-22.4 s | 18.6 s |
      | Single-engine tail | about 3.6 s | about 1.4 s |
      | Peak deceleration | 13.5-13.9 m/s² | 10.6-13.9 m/s² |

      This is the closest timeline yet, but not robust. At 50 Hz a crossrange drift keeps
      the side speed near 9.5 m/s on three engines and the headers run dry. Leads of 280 and
      320 m also run dry. Next: make the three-engine braking robust across leads and step
      rates before adopting it.

    - *The three-engine hold is lead-sensitive (2026-12-09).* The best timeline
      (`twoEngineMaximumLateralSpeedMps` 3, `lateralMinimumHorizonPerZeroTime` 4,
      lead 300) does not survive a ±20 m change in the ignition lead.

      | Variant | Lead 280 m | Lead 320 m |
      |---|---|---|
      | Hold alone | headers run dry | headers run dry |
      | Plus `twoEngineHoldAllowsHover` | caught at 60/120 Hz: 3→2 at 9.3 s, catch at 24-25 s; 50 Hz dry | dry, or missed approach at 50 Hz (flip throw 104 m/s) |
      | Plus `twoEngineLateralStoppingFraction` 0.5 | dry | dry, or missed approach at 50 Hz |
      | Hold threshold 5 m/s (instead of 3) | dry | dry, or missed approach at 50 Hz |
      | Retrograde predictor-corrector (`retrogradeSteeringMaximumDegrees` 8 or 15) | dry | dry |

      The predictor-corrector fails at all three leads (280, 300 and 320 m) and all three
      step rates. With it the step to two engines falls back to about 9.4 s.

      Any 20 m of along-track error that the flip throw leaves takes the side channel
      longer to remove than the headers allow. The flown catch tolerates the same order of
      error between the arms on two Raptors.

      Two candidates remain. Neither is tried yet:
      - a lighter catch mass, near the 120-135 t of Chen et al. 2025, which raises both
        the gimbal authority and the header margin. This depends on the stashed V3 ship
        mass-budget re-estimate;
      - an ignition lead closed in the loop on the predicted throw, rather than a fixed
        lead.

    - *A lighter catch mass breaks the glide first (2026-12-09).* Cutting the V3
      command-and-tank dry mass by 15 t (to a catch mass near 133 t, inside the
      120-135 t of Chen et al. 2025) moves the belly-flop arrival by 0.9-2.9 km. The burn
      ends in a missed approach at every lead (280, 300 and 320 m) and every step rate, with
      or without the three-engine hold. The glide guidance is calibrated on the ship's
      ballistic coefficient. A lighter catch mass therefore needs the glide re-gated first,
      so it is not a burn-only lever.

      The stopping law (`lateralStoppingMargin` 1.0 or 1.3) on top of the three-engine
      hold fails at every lead (280, 300 and 320 m) and every step rate. The headers run
      dry or the approach is missed, and the step to two engines falls back to 9.1-9.5 s.

      Note that `ignitionLeadM` is also the glide's own aim point (`TowerCatchPhysicalGlide`).
      A wrong lead is therefore a glide endpoint error. The burn cannot absorb it: three
      Raptors at their floor out-lift the 148 t ship, and two lack the tilt authority.
      Robustness has to come from the glide's endpoint accuracy, not the burn.

      Correction (same day): on the bench the glide reaches its aim within about 3 m
      (ignition 302.6 m short for a 300 m lead), and the ignition states replay the game's
      saved ignitions. A lead of 280 or 320 m is a different aim point, not a glide error.
      The real failure is the 50 Hz replay. The flip throw leaves about 3° off the tower
      line there, which builds roughly 15 m of cross-track by braking (offset 47-62° off
      the arm axis at 8.6-10.1 s). The upright braking cannot remove that before the headers
      run dry.

      Neither of these fixes it:
      - `glideFinalAlignmentSeconds` 10-16 changes nothing, because the replay starts at
        ignition;
      - leaning the flip aim across the throw toward the cradle line (0.3-3 rad per unit
        sine, capped at 10°) fails at 50 Hz, loses the 60 Hz catch, and at gain 3 never
        completes the flip.
      - keeping three Raptors while the miss exceeds 3-6 m (with a 5-15 m/s descent
        floor) breaks every step rate. Three at their floor stop the descent above the
        arms, then the step drops straight from three to one and the headers run dry.
      - *Nose-heading steer during the flip (bench patch, not landed).* The 50 Hz game
        ignition starts with the nose 3.6° off the cradle line (0.3° at 60 Hz). The flip
        keeps that heading and throws the ship 16 m cross-track. A horizontal aim
        component across the heading toward the cradle (gain 1, only while the axis is
        tilted more than 20°) yaws the nose onto the line before it rises. The cross-track
        then peaks at 7 m and is gone by 12 s, and 60/120 Hz are unchanged.

        The remaining failure is along-track and terminal, and every variant still
        catches only two of the three step rates:

        | Variant | Catches | Burn |
        |---|---|---|
        | `lateralMinimumHorizonPerZeroTime` 4 | 60 and 120 Hz | 21.8-22.1 s |
        | `lateralMinimumHorizonPerZeroTime` 4.5 | 50 and 60 Hz | 22.0-22.2 s |
        | Horizon 5, smoothing 2, or the hover hold | at most 2 of 3 | longer |
        | Tighter two-to-one gates (miss 1.5-3 m, side speed 0.7-1 m/s) | at most 1 of 3 | longer |

        With the tighter gates, two Raptors hovering cannot settle the last 3 m before the
        headers run dry. The failing 120 Hz run of the 4.5 horizon reaches the arms 3 m
        off at 3.4 m/s on one Raptor and drifts away.

        The patch is kept out of the tree until a configuration catches at all three step
        rates.

        *Terminal settle, traced (120 Hz, horizon 4.5).* At 19.2 s the ship is 2 m off at
        0.8 m/s, but already on one Raptor about 8 m above the arms. The off-axis engine
        then pushes it sideways to 3.5 m/s before the pins touch. The settle rule needs
        two pins below 0.5 m/s and 0.05 rad/s for 0.5 s, so it never settles.

        The rails already tolerate the offset, because the closing arms take up about 5.5 m
        across and 9.5 m along the arm. Neither of these helps:
        - letting the side plan only stop the ship once the pins are inside the rails
          (`railVelocityOnlySlackM` 1-2.5 m) changes nothing;
        - keeping two Raptors to the arms hovers and runs the headers dry. Two at the 28 %
          floor give 1.37 MN against 1.45 MN of weight, while the headers drain.

        The early step to one engine comes from the alignment hold. The along-track
        overshoot of about 14 m at 13-16 s triggers the 3 m hold, the descent slows to about
        1 m/s by 10 m, and the selection drops to one engine at the hover. The root is still
        that two-engine along-track overshoot.

        *Timeline candidate that catches at every step rate (bench, 148 t, ±15°, 28 % floor).*
        Three changes close the catch at 50, 60 and 120 Hz:
        - the flip heading steer (`flipHeadingSteerGain` 1);
        - a faster learned off-axis thrust trim (`thrustTrimTimeConstantS` 0.15 s instead of
          1 s), so the two-engine phase stops fighting its own ring-engine side force;
        - a steeper alignment-hold slope (`holdClearanceGainPerSecond` 1.2 instead of 0.5).
          The ship no longer creeps at about 1 m/s from 10 m before the last step.

        The other settings are lead 300 m, `twoEngineMaximumLateralSpeedMps` 2 and horizon
        4 T_z. Results (flown in brackets):

        | Rate | Burn | 3→2 | 2→1 | Single-engine tail | Powered peak |
        |------|------|-----|-----|--------------------|--------------|
        | 50 Hz | 19.0 s | 12.8 s | 16.9 s | 2.1 s | 14.1 m/s² |
        | 60 Hz | 19.2 s | 12.6 s | 16.9 s | 2.3 s | 13.9 m/s² |
        | 120 Hz | 19.0 s | 12.5 s | 16.9 s | 2.1 s | 13.5 m/s² |
        | Flown | 18.6 s | ~11 s | 17.25 s | 1.4 s | 10.6-13.9 m/s² |

        The bench used to report peaks of 18-24 m/s². Those were the pins striking the rails,
        a contact impulse rather than engine braking, so the peak now stops at first pin contact.

        Gates `TimelineCandidateAt148TonnesCatchesAsFlownAtEveryRate`. Still open:
        - 3→2 comes about 1.5 s late. An earlier step-down (lateral gate 3-6 m/s) brings back
          the along-track overshoot and stretches the burn to 21-24 s.
        - The 28 % floor has no source. At the secondary-source 33 % floor, two Raptors
          out-thrust 148 t and stop the ship about 17 m up, so the burn takes 24-26 s. At 40 %
          it does not catch.
        - The game profile still flies the ±6° gimbal at 215 t.

        *Refined candidate.* Two more settings move the timeline closer:
        - `alignedMissM` 6 lets the ship descend while still up to 6 m off, because the rails
          take up the offset. At 4 m the last engine hovered about 4 m above the arms.
        - `twoEngineMaximumLateralSpeedMps` 6 holds three engines only while the side speed
          is above 6 m/s.

        | Rate | Burn | 3→2 | 2→1 | Single-engine tail | Powered peak |
        |------|------|-----|-----|--------------------|--------------|
        | 50 Hz | 19.0 s | 11.7 s | 17.0 s | 2.0 s | 14.1 m/s² |
        | 60 Hz | 19.0 s | 11.9 s | 16.9 s | 2.1 s | 13.9 m/s² |
        | 120 Hz | 19.1 s | 10.9 s | 16.8 s | 2.3 s | 13.5 m/s² |

        The floor sensitivity is steep:
        - At 30 % the burn takes 19.2-19.6 s with a 12.1-12.3 m/s² peak, but the 3→2 step
          spreads from 9.7 to 12.2 s across the step rates.
        - At 32 % the burn takes 26-27 s.
        - A secondary-source 33 % of the reported flown 250 tf is about 82 tf, which is 32 %
          of the model's 2.55 MN engine. The candidate needs about 73-77 tf (28-30 %).

        *What blocks adoption in the game.* The candidate leans on the bench rotating the
        arms onto the approach line at ignition (`alignArms`). The game's arms are fixed.
        - With fixed arms, the 148 t chapter seed (north +2 km, upstream −6.37 km) arrives
          about 61° across the arms. The pins then need about 60° of roll on three engines,
          and the ship diverges to 30 m/s sideways over the arms (missed approach at all
          rates).
        - Other 148 t seeds do not fix this. North shifts of −4 km to +6 km arrive 57-87°
          across, and some miss the glide by 2.6-2.8 km.
        - The game's 215 t seed does arrive along the arms. Flown there with the same
          controls (40 % floor, ±15°, lead 300-450 m), it catches only at isolated rates, in
          60-78 s, or misses.

        Next step: make the 148 t glide arrive along the arm axis (seed and final-alignment
        geometry), before any profile adoption.

        *Along-arms glide at 148 t (not adopted).* `glideApproachAlongArms` puts the ignition
        point on the arm axis, but the glide still reaches the lead circle 45-72° off it:
        - 278-587 m out with the nose cone widened to 60-90°;
        - also with the final alignment raised to 8 km.

        The burn fires on the circle, and the flip, thrown across the hull, tumbles or loses
        the vehicle. The light terminal glide does not have the cross-range to move onto the
        arm line from these seeds. The 148 t glide has to be planned toward the arm axis from
        higher up, a glide-guidance change that has not been made.

        *Earlier terminal glide hand-over (same day).* Handing the glide to the terminal
        guidance at 500 m/s (`glideTerminalHeadingSpeedMps`, 160 in the game profile), with
        `glideApproachAlongArms` and a 60° nose cone, brings the 148 t chapter to ignition on
        the fixed arm axis: 1-4° off and 303-315 m out at 50, 60 and 120 Hz. At 400 m/s it
        arrives within 6° at 60 Hz only; at 350 and 600 m/s it does not.

        On this approach the burn catches only at 50 Hz: 19.0 s, 3→2 at 12.5 s, 2→1 at
        16.9 s, horizon 4.5 T_z.
        - At 60 Hz the ship gains about 17 m/s sideways near 10 s while tilted only 2-7°.
          It then overshoots 56 m and misses the approach.
        - At 120 Hz the lateral loop limit-cycles ±20 m along the arms on two engines, and
          then on one engine until the headers run dry.
        - Lead 280 catches at 120 Hz in 24 s but loses 60 Hz. Lead 320, removing the flap
          share and flip damping 6.5 do not catch.

        The side acceleration at small tilt points to an aerodynamic or flap side force on
        this approach heading that the identified lateral plant does not contain. That is
        the next thing to measure.

        *Side force measured (60 Hz, fixed arms).* Horizontal acceleration less the thrust's
        horizontal component per unit mass leaves a residual:
        - 4-7 m/s² against the motion while braking at 6-8 s, with drag and flaps as on the
          rotated-arm run;
        - then +6-7 m/s² along the motion at 9.9-10.9 s;
        - the thrust itself adds about 4 m/s² of gimbal side force at only 2° of tilt.

        On the rotated-arm run the ship still leans 10° against the motion at that time, and
        the residual stays at 1.4-3.5 m/s². On the fixed-arm approach the tilt collapses to
        2-3° by 9.4 s with 24 m and 8.6 m/s still to go. The planner then commands toward
        the cradle while the hull is already closing, and it overshoots 56 m.

        Nothing else fixes 60 and 120 Hz while keeping 50 Hz: roll damping 4 or 8, heading
        steer 0 or 2, lead 280 or 320, and the flap share. The pin roll error on this
        approach grows to 8-10° during the flip, against 0° on the rotated-arm run. That is
        the remaining structural difference.

        *Earlier roll alignment (not adopted).* The roll alignment (`rollAlignment*`) was
        widened to act from 20-40° of tilt and 400-600 m clearance, with gain 1-3 and limit
        0.3-0.6. 50 Hz still catches (19.0-26.3 s), but 60 and 120 Hz miss the approach or
        lose the vehicle. Rolling the ship while it is still tilted spins the tilt around the
        vertical and throws it sideways, as the gate's comment warns. The roll error has to be
        kept out of the flip itself, not corrected after it.

        *Flip heading steer onto the arm axis.* At 60 Hz the line to the cradle at ignition
        was 4° off the arms. The flip heading steer, aimed at the cradle point, swung the axis
        at 1-1.8°/s about its own axis, and the pin roll error grew to 10°. With
        `flipHeadingSteerAlongArms` it aims at the arm axis instead, and the roll error stays
        at 0-1° through the flip.

        Fixed-arm results (148 t, ±15°, 28 % floor; steer gain 3, horizon 4.5 T_z):

        | Rate | Result | Burn | 3→2 | 2→1 |
        |------|--------|------|-----|-----|
        | 50 Hz | catch | 25.7 s | 13.2 s | 17.1 s |
        | 60 Hz | catch | 24.2 s | 11.8 s | 16.6 s |
        | 120 Hz | miss | — | — | — |

        At 120 Hz the flip throws the offset 60-80° across the arms. The tilt collapses through
        zero near 10 s while the ship is still 15-22 m out, and it overshoots 70 m along the
        arms. Gain 2 catches 60 and 120 Hz but loses 50 Hz. With `railDescentSlackM` 0 the
        catching runs land in 16.8-17.8 s, but on two engines with no single-engine phase.
        Leaving the along-arm offset to the rails (`railVelocityOnlySlackM` 1-3) changed
        nothing. Gate: `FixedArmCandidateAt148TonnesCatches` (50 and 60 Hz).

        *Why 120 Hz still misses.* With the flip steered along the arms, the glide's angular
        error at ignition becomes an across-arm offset the burn must remove: 4° at 303 m is
        about 21 m at 120 Hz, against 1° (5 m) at 50 Hz. Tightening the glide does not reduce
        it consistently across rates:
        - `glideMaximumAccelerationMps2` 2.5: 5-57° off;
        - `glideAimAltitudeM` 1500: 8-28° off, and only 120 Hz catches, in 28.7 s;
        - `glideArrivalVelocityWeight` 1: 2-4° off, but the flip then fails at 50 and 60 Hz.

        Keeping a share of the across-arm direction in the arm-axis flip steer (0.25-0.75,
        gain 2-3) does not help either. 50 Hz catches in 19.0-19.7 s, but 60 and 120 Hz tumble
        in the flip (lean 121-138°) or miss. The across-arm offset has to be removed by the
        braking lateral loop. That loop collapses the tilt near 10 s on every failing run, so
        it, not another knob, is what to redesign next.

        *Side-force estimate in the braking plan (adopted for the candidate).* The braking
        planner used to fold every measured side acceleration into its internal plant state
        (`Observe`, 1 s). It then expected the body and flap side force (+6-7 m/s² on the
        fixed-arm approach) to decay like a plant transient, and commanded toward the cradle
        while the hull was already closing. With `lateralDisturbanceTimeConstantS` > 0 the
        residual (measured less model acceleration) is low-passed separately and cancelled in
        the command.

        Fixed-arm results (148 t, ±15°, 28 % floor; steer gain 3 along the arms, horizon
        4.5 T_z, disturbance time constant 0.5 s):

        | Rate | Result | Burn | 3→2 | 2→1 | Peak |
        |------|--------|------|-----|-----|------|
        | 50 Hz | catch | 19.4 s | 12.8 s | 17.0 s | 12.6 m/s² |
        | 60 Hz | catch | 19.4 s | 12.0 s | 16.7 s | 13.4 m/s² |
        | 120 Hz | catch | 18.9 s | 11.7 s | 16.6 s | 13.6 m/s² |
        | Flown | — | 18.6 s | ~11 s | 17.25 s | 10.6-13.9 m/s² |

        The window is narrow: 0.3 s misses at 120 Hz, 0.7 s and 1 s stretch 50 Hz to 20-28 s,
        and 2 s misses at 120 Hz. A 30 % floor catches at every rate but in 25-26 s; 33 %
        misses at 60 Hz. Gate: `FixedArmCandidateAt148TonnesCatchesAsFlown` (50/60/120 Hz).

        *Game adoption attempt (2026-12-14, not shipped).* The candidate's data now exist as a
        Flight 15 vehicle variant: `starship_flight15_v3_2026.json`, engine part
        `starship_v3_engines_flight15`, cluster `starship-flight15-ship-six` and model
        `raptor3-starship-sl-flight15`. The model carries the reported ±15° gimbal and the
        28 % floor, with provenance in `data/provenance/starship_flight15_v3_2026.json`. The
        floor is recorded as calibrated: 0.28 × 2.80 MN = 80 tf, 32 % of the reported 250 tf
        flown nominal, at the bottom of the reported 33-40 % band.

        With the profile, the 148 t entry and the candidate seed in the game, the chapter
        crashed at every rate. It lit 861-1163 m high, but 884-1441 m from the cradle. The
        bench reproduced this once it started from the game's own 70 km state
        (`entry_70km_148t` fixture, `Flight15CatchBench.FromCandidateEntry`). The earlier
        bench seed had inherited the 4 km capture's flap deflections (0/0.06/90/90°) at
        70 km, while the game starts them at 44-45°, and only that start reached the ignition
        point.

        From the game state the terminal glide stands off 230-4590 m at the 1 km gate:
        - hand-over 300-800 m/s;
        - nose cone 30-90°;
        - glide authority 2.5 m/s²;
        - seed ±1.8 km downrange or ±4 km cross-range;
        - the along-arms approach off.

        The ship passes over the tower near 14 km with 70-110 m/s of drift, and the belly
        flop cannot turn back at low speed. The game keeps the 215 t profile that catches.
        The blocker was a terminal glide that brakes the drift before the overflight.

        *Glide fixed; flip robustness open (2026-12-14).* There is no wind in this universe. The
        across-arm drift is the ship's own: at 62 km the ground track lies 4.6 km off the arm
        line and closes onto the ignition point at 20-30°. Below `glideFinalAlignmentAltitudeM`
        the nose holds the approach axis (zero cone), so the glide has no authority across it.
        The ZEM law still planned to close the across miss by the aim altitude (2 km), and the
        across error froze at 100-150 m near 4 km.

        `glideAcrossClosesAtFinalAlignment` closes the across component by the final alignment
        altitude instead. With authority 4 m/s², final alignment 2.5 km and the aim 1.5 km north
        of the candidate seed, the game entry reaches the 1 km gate on the arm line:
        - 300 m along and 2 m across at the seed;
        - 255-344 m along and 2-71 m across for 1.2-1.8 km north and -350/+700 m upstream.

        `CandidateGlideFromTheGameEntryReachesTheIgnitionPointOnTheArmLine` gates this. Two
        trials failed and are dropped:
        - tightening the crossrange corridor above 25 km: no change, since the bank stays
          limited there;
        - pursuing a point on the arm line: steeper crossings.

        From that arrival the full burn catches at 50 Hz (the game's physics rate) with flip
        heading steer gain 1: 20.6 s, 3→2 at 12.9 s, 2→1 at 16.8 s, peak 14.1 m/s². It misses
        at 60/120 Hz and at every aim shift above (ignition 254-351 m out, all stuck in the
        flip). The 4 km-capture candidate is no better: its seed shifted ±300 m misses in all
        four directions. Its three-rate catch was fitted to one seed.

        The failure is the flip, not the glide. Lighting 364 m out with the axis 99° from
        vertical (against 306 m and 90°), the flip takes longer and throws the ship at 67 m/s
        instead of about 37 m/s. The braking cannot absorb that. With heading steer on, a roll
        of 20-45° also builds during the flip and stalls it. The following do not remove the
        roll:
        - flip roll damping 0-16;
        - roll-priority flap allocation 1-4;
        - the time-optimal flip at 0.5-0.7 authority;
        - keeping the retrograde aim in the nose's plane;
        - settling the glide before ignition.

        A smaller gimbal (10°) removes the roll but not the excess throw.

        *Flip roll traced to the flaps; braking open (2026-12-15).* The roll comes from the flap
        allocation. The flip saturates pitch on the flaps, and the redistributed pseudo-inverse
        then gives the four plates an asymmetric (diagonal) pattern. Off the axis and slewing at
        a finite rate, the plates put a lagging roll moment on an axis with about 1/25 of the
        transverse inertia. That moment limit-cycles at ±30°/s: the traced flap roll moment ran
        opposite to the roll command.

        Two fixes were tried:
        - Neutral flaps for the flip keep the roll at zero, but they lose the flaps' pitch
          moment, and from 1.8 km and -350 m the ship never turned upright.
        - `flipFlapsSymmetric` moves each opposite pair together. Each pair takes the mean of
          its allocated targets, so it keeps the pitch moment and drops the roll and yaw
          differential. The gimbals hold roll.

        With symmetric pairs and heading steer off, the flip turns upright in 4.3-6.3 s from
        every aim of the glide dispersion (flown ~5.5 s), throwing 42-59 m/s.
        `CandidateFlipWithSymmetricFlapsTurnsUprightAcrossTheIgnitionDispersion` gates the
        three hardest aims.

        The braking after it still fails from most aims: it catches only at 1.5 km +700 m
        (steer 0) or the 1.5 km seed (steer 1). The main failure was traced from -350 m. The
        flip ends about 140 m short at 300 m clearance. The fixed-horizon lateral plan (5.6 s
        floor) then leans toward the tower and accelerates the ship to 42 m/s. Reversing a 16°
        lean at 13°/s takes about 2.5 s, which carries the ship 100+ m past the cradle. The
        recovery hovers until the propellant runs out (`engines-unavailable`).

        The existing velocity schedule (`lateralScheduleGainPerSecond` 0.8) and stopping margin
        (`lateralStoppingMargin` 1.5) both made it worse. They abort on `missed-approach` or run
        out of propellant at every aim. Holding two engines while the miss exceeds 5 m
        (`twoEngineHoldAllowsHover`) moves the 2→1 step later but does not fix the overshoot.

        The [fixed-arm audit](../../audits/flight15_fixed_arm_control.md) checks the
        1500 m aim at 50, 60 and 120 Hz. Only two runs caught, both early upright.
        In a separate trial, ignition at 300.7 m range with 0.12 m/s inward still
        led to a 49 m overshoot and a 30.26 s catch. That result predates drift guidance.

        *V3 fixed-arm drift guidance.* Predict the horizontal displacement left under
        linear drag as velocity times speed/g. First close the cross-axis residual while
        the flaps still have a nose projection across the arms. Blend the heading back
        onto the rails before ignition. The terminal lead adds 50 m for the measured
        powered overshoot without shifting the entry footprint. The 25 m cross lead
        compensates for the observed drift through the turn. Both are calibrations.
        The two-engine floor drives the ship upward near rest, so release to one engine
        within 9 m when the lateral speed and vertical gates also allow it. This changes
        engine selection only. Contact tolerances and pin loads are unchanged.
        The 340 m/s takeover passed at 50 Hz but lost two at 120 Hz. With takeover at
        310 m/s, 28.5° braking tilt limit and a 3 m/s one-engine lateral gate, all
        [15 approaches](../../audits/flight15_fixed_arm_control.md#common-v3-profile-from-70-km)
        catch at 50/60/120 Hz. Upright takes 4.58–4.72 s, peak is 12.75–14.11 m/s²
        and 3→2 takes 11.48–12.90 s. Cutoff at 20.88–22.68 s trailed the
        18.6 s reference. One 2→1 takes 18.64 s against the 18.5 s stretch limit. The
        timing gate checks commanded engine steps against the overlay. The low-thrust
        start and small speed rise of the webcast remain separate fidelity gaps.

        The first 148 t V3 profile held both pins in the headless menu run at
        +23.4 s after cutoff at +20.7 s, with HUD sequence 3→2→1→0. The broader
        [wind and hardware study](../../audits/flight15_fixed_arm_control.md#dispersion-and-controls)
        caught 2/100, both late. With nominal hardware the dated wind alone moved
        central 60 Hz ignition range from 350 m to 632 m. This was the baseline.

        **Timed V3 revision.** [Updated matrix and raw Monte Carlo](../../audits/flight15_fixed_arm_control.md#timed-return).
        Air-relative trim, integrated wind transport and an entry bank schedule deliver the
        fixed-arm approach. Time-to-go braking and thrust-limited flip control close all
        15 nominal cases. Upright 4.56–4.72 s, peak 13.09–14.17 m/s², 3→2 10.60–10.62 s,
        2→1 16.96–17.10 s and off 17.96–18.86 s. The menu run cut off at +18.0 s and
        held both pins at +21.1 s. With the same 100 draws and sounding, 97 caught and all
        97 met every timing and peak bound. These are in-sample results. The absence of a low-thrust hold
        at ignition and associated speed rise remain separate from the timing gates.

        **Wind-entry observer and held start.** [Development and independent campaigns](../../audits/flight15_fixed_arm_control.md#held-start-and-independent-weather).
        Scheduling the residual filter by actuator slew and early staging brings the game to
        100/100 on the November 13 calibration sample. All 100 meet the five original bands.
        The HUD center-of-mass speed rises 1.92–4.11 m/s through upright. The rotating
        datum used in earlier comparisons overstates this rise. The held-start experiment
        reaches the pitch-onset window on 100/100 and the surface-speed limit on 96/100,
        but only 58/100 catch with every check satisfied. Independent winds further reduce
        the catch fraction. The held profile remains a bench experiment.

        **2026-12-19 projected arm approach.** The updated held-start
        fixture uses wind transport at the tracking handoff and varies
        pressure with outward speed. In the [independent arrival results](../../audits/flight15_handoff_2026-12-19.md),
        November 12 gave 248 catches with 231 inside every bound across 300
        entries. November 14 gave 142 with 37 inside every bound across 300.
        November 13 at 60 Hz gave 66 with 53 inside every bound. The other
        two cells remain unverified. These draws differ from the earlier
        paired study. The playable profile is unchanged.

        Four more leads were ruled out on 2026-12-15:
        - *Glide velocity at ignition.* The failing aims light with 12-20 m/s pointing away from
          the tower: below the 2 km aim altitude the ZEM law is a fixed 6 s PD that the belly
          flop's lag makes oscillate. With `glideMinimumTimeToGoS` 10 every aim lights within
          2-13 m/s and 219-342 m out, and the braking still fails at all five. An aim altitude
          of 1.5 km catches the seed and +700 m in 18-21 s but sends 1.2 km 1 km short.
        - *Plant mismatch.* The declared lateral plant was identified on the 215 t, 6° bench.
          A refit on the 148 t V3 at 20 and 80 m/s of descent moves no parameter by more than
          0.4, and `DeclaredPlantReproducesTheBenchStepResponse` now covers the candidate.
        - *Longer lateral horizon* (`lateralMinimumHorizonPerZeroTime` 6-8): worse.
        - *Earlier 3→2 step* (two-engine gates relaxed): the step moves to 7-13 s, nearer the
          flown 10-11 s, but no aim catches.

        A trace from a clean ignition (1.5 km seed, 2.5 m/s, 290 m out) shows how it fails:
        - the attitude lags the braking aim by 20-30° throughout;
        - three Raptors sit at the 28 % floor for long stretches (the 148 t ship is
          over-thrusted);
        - the offset swings from along the arms to across them;
        - near 50 m clearance the aim reverses across the cradle, the gimbals saturate, and
          the hull tips to 49° in crossflow and accelerates away at 70 m/s.

        The braking heuristics were tuned on the 215 t ship and do not carry over.

        The open item is still a braking plan that absorbs the flip's end state. That means
        either an ignition point chosen from the predicted end of the flip rather than a fixed
        lead, or a lateral plan that carries the tilt-reversal lag. Until then the game keeps
        the 215 t profile that catches.

    The open question is the flip's angular authority, which needs data the repo does not
    have: either the flaps' pitch moment at belly-flop angles of attack around 100 m/s, or a
    sourced Raptor 3 gimbal range above 6°. Mass properties are already recorded as an open
    question above.
  - *Known gap.* From the new seed, 200 m upstream at 60 Hz reaches the terminal take-over
    (11.5 km) with 13 m/s across the approach axis, and the drift law, saturated at the
    minimum angle of attack, misses its ignition point by 119 m (50 Hz: 5 m; 150 and 250 m
    upstream: under 10 m). The test case is skipped with that reason. The dispersion test now
    disperses about a fixed state 300 m short of the cradle at rest, not about wherever the
    seed arrives.

### 8. Catch pin station

- **Data:** the V3 photogrammetry puts the two catch pins at z 39.0–39.9 m (12.2–13.1 m
  below the tip) at 90°/270°, standing 0.44 m proud, with the forward flaps' lowest corners
  about 2.5 m above them. The Flight 15 reporting places the fittings directly under the
  forward flaps.
- **Model:** `catch_pin_offset_y_m` −9.5 puts them 19 m below the tip, at the base of the
  command section. That station followed the old, too-far-aft forward flaps; since the flaps
  moved to their measured station the pins no longer sit under them.
- **Trial (2026-11-24):** at the measured station (−3.15 m) the 50 Hz ignition replay still
  catches (48.7 s), but the 60 Hz one ends in a missed approach at 22 s. The cradle rises with
  the pins, so the ignition clearance is unchanged (1,425 m) and the two runs differ by only
  0.1 m at 7 s. The difference grows because the lateral channel is marginal: with either pin
  station the ship crosses the cradle at about 33 m/s some 200 m above it. The pins wait for a
  more robust lateral catch (item 5, which records why it is marginal).
- **Trial (2026-11-25):** the move also breaks the physical-glide gates. This is not
  because the pins matter to the glide; the bench seeds from the pin-height cradle (5 mm
  shift), and the glide is chaotic through 17–12 km. See the
  [Flight 15 audit](../../audits/flight15_capture_and_gpu_2026-11-19.md).
- **Moved (2026-12-06):** `catch_pin_offset_y_m` is now −3.15 m. This came after the
  glide take-over was made robust (shaped roll reference, bounded heading command), so the
  glide gates hold over 30 perturbed entries. The single-burn chapter catches in game at
  50, 60 and 120 Hz. The default chapter's 120 Hz pin overload predates the move; see the
  [Flight 15 audit](../../audits/flight15_capture_and_gpu_2026-11-19.md).

### 9. Data still missing

- Per-degree flap effectiveness and lateral-directional derivatives (figures of Li 2022;
  full text of Zhang 2021).
- The reference area of the Chen 2025 coefficients.
- Starship V3 landing mass and centre of mass. Only estimates exist (75–155 t dry).
- Any primary terminal telemetry beyond the Flight 14 broadcast, the Flight 15 overlay
  (altitude at 0.1 km, engine and attitude icons, no speed below about 500 km/h) and timelines.

## Candidate gates

These come from the datasets in `data/`:

- **Subsonic trim range.**
  - Requirement: the trim angle with the forward pair alone lies in 65–89°, and aft
    deflection extends it beyond 100°.
  - Source: Li 2022, Ma 0.8. Compare with a stated X_cg offset.
- **C_L sign change.**
  - Requirement: C_L changes sign between 85° and 100° in the subsonic belly flop.
  - Sources: Li 2022; Chen 2025.
- **Roll stability.**
  - Requirement: the roll moment from sideslip is restoring, with C_lβ < 0.
  - Source: Li 2022.
- **Forward-flap heading authority.**
  - Requirement: first-order and of the right sign in both directions.
  - Source: Zhang 2021, qualitative.
- **Entry corridor.**
  - Requirement: speed at 50, 40, 30 and 20 km within the IFT-4/5/6 spread, widened by
    the display resolution: altitude ±0.5 km; for speed, about ±5 % at 50 and 40 km and
    about ±10 % at 30 and 20 km.
  - Source: `data/ift_entry_corridor.json`. Apply it only to entries from a comparable
    suborbital trajectory: entry speed about 26,700 km/h at 120 km.
- **Super Heavy catch burn.**
  - Reference: the IFT-5 landing burn starts at about 1,200 km/h near 1 km, decelerates at
    about 47 m/s² for about 6 s, then runs a gentle phase of about 14 s to zero.
  - Use it for the shape of the booster catch, not as a pass band, since the booster
    version differs.
- **Super Heavy descent ratio.**
  - Requirement: an unpowered booster m/(C_D S) between 20 and 2 km in 2,000–3,000 kg/m².
  - Source: `data/ift_booster_descent.json`.
- **Terminal ballistic ratio.**
  - Requirement: the steady belly-flop ratio m/(C_D S) between 2 and 12 km lies in
    491–649 kg/m².
  - Source: IFT-4/5/6 webcast OCR, `data/ift_terminal_descent_telemetry.json`.
  - The flights' own spread sets the band. Mass and drag area are not separable.
- **Terminal speed.**
  - Requirement: within ±10 % of 363 km/h at 1.2 km, for the modelled mass.
  - Source: Flight 14 broadcast. Already a gate.
