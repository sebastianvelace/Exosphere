# Annotated sources: Starship aerodynamics and control

Accessed 2026-11-23 unless noted. Each entry gives its confidence level (see README),
what it supports, what it does not, and its use in Exosphere.

## Starship-specific aerodynamics

### Li Z., Zhang L., Li L., Huang B., Yuan H. (2022). Performance and characteristics analysis on the Starship aerodynamic configuration

- **Where:** Acta Aerodynamica Sinica 40(5):1–14, DOI 10.7638/kqdlxxb-2022.0011;
  full text in Chinese at <https://html.rhhz.net/KQDLXXB/2022-05-1.htm>.
- **Confidence:** `peer-reviewed-cfd`. Steady RANS with SST, Roe flux, MUSCL; ~2 M cells;
  turbulence model validated on the S809 airfoil. The geometry comes from public
  information.
- **Supports:**
  - Geometry: 50 m × 9 m, about 18 m span. Four "dihedral" flaps: the forward hinge
    follows the nose-cone generatrix and the aft hinge is parallel to the body axis.
    Deflection 0–80°.
  - Conditions: Ma 12, 2 and 0.8, α 0–120°. X_cg = 0.58 L from the nose; S_ref is the
    base area; Iy/Ix = 7; return mass 140 t.
  - Trim, longitudinal and lateral-directional results (values in the data file):
    - trim ranges by Mach;
    - C_L ≈ 0 at 90° subsonic;
    - roll-stable (C_lβ < 0);
    - statically directional-unstable (C_nβ > 0), but stable on the dynamic criterion at
      Ma 0.8 for α 65–120°.
  - Heading is turned by bank-to-turn, rotating about the velocity vector. Profile:
    hypersonic at 60–70°, subsonic near 90°, and the terminal phase on engines.
- **Does not support:** flap chord, span or area; Reynolds number; per-degree flap
  effectiveness; numeric C_lβ and C_nβ, which are in figures only; yaw damping;
  time-domain control.
- **Use:** trim and stability gates for the subsonic belly flop; forward-hinge geometry;
  guidance architecture (bank-to-turn, near-ballistic terminal phase).
- **Data:** [data/li2022_starship_aero_layout.json](data/li2022_starship_aero_layout.json).

### Zhang Y., Zuo G., Xu Y., Du R., Zhao F., Qu F. (2021). Numerical simulation on aerodynamic characteristics of new type control surface of Starship

- **Where:** Acta Aeronautica et Astronautica Sinica 42(2):624058,
  DOI 10.7527/S1000-6893.2020.24058;
  abstract at <https://hkxb.buaa.edu.cn/EN/abstract/abstract18170.shtml>.
- **Confidence:** `peer-reviewed-cfd`, but only the abstract was read.
- **Supports:**
  - The aft pair drives lift, and pitch and roll almost linearly, with yaw coupled.
  - The forward pair drives drag and, mostly, yaw.
  - At α > 90° all three moments still respond to both pairs. The English abstract calls
    conventional flaperon control "basically ineffective"; the Chinese abstract only says
    it has a high failure probability.
- **Does not support:** any numbers, flow conditions, or a per-axis split at high α.
- **Use:** qualitative check that the forward flaps carry the yaw (heading) channel.
  Exosphere's flaps have only second-order heading authority.

### Chen L., Qin T., Huangfu Z., Li L., Wei W. (2025). Optimization of flip-landing trajectories for Starship based on a deep learned simulator

- **Where:** arXiv:2508.06520, <https://arxiv.org/abs/2508.06520>.
- **Confidence:** `preprint`. The coefficient curves are `digitised`.
- **Supports:**
  - S31-prototype RANS (Fluent, ~4 M cells), incompressible (Ma < 0.3). Forward flaps
    deployed flat, aft flaps folded to 80°. α 0–350° in 10° steps.
  - C_L, C_D and C_M curves.
  - Vehicle table: L_ref 50 m; CG 0.60 L from the nose; J_z 1.25–3.2 × 10⁷ kg·m²; mass
    135 t wet, 120 t dry. Terminal state at the start of the flip: 18.8 m/s horizontal and
    106.7 m/s down.
  - Flip 2.4 s maximum; 2-D planar dynamics; gimbal ±10°.
- **Does not support:** reference area (not stated); flap deflection variation;
  lateral-directional data.
- **Use:** shape of the subsonic C_L, C_D and C_M curves for one fixed flap set; the order
  of magnitude of the flip entry state.
- **Data:** [data/chen2025_s31_subsonic_rans.json](data/chen2025_s31_subsonic_rans.json).

### Chen L., Qin T. (2026). Saturation-aware robust trajectory optimization for reusable launch vehicles via differentiable physics

- **Where:** arXiv:2607.09736, <https://arxiv.org/abs/2607.09736>.
- **Confidence:** `preprint`. Only the abstract was read; the PDF exceeds the fetch limit.
- **Supports:** the high-α flip is limited by actuator saturation and aerodynamic
  uncertainty. This is the same group as the paper above.
- **Use:** pending a full read.

## Starship design and flight observations

### Block 2 forward-flap relocation (Flight 7)

- **Where:**
  - SpaceX, via Spaceflight Now:
    <https://spaceflightnow.com/2025/01/16/live-coverage-spacex-to-launch-its-starship-rocket-on-a-7th-suborbital-test-flight-from-starbase/>.
  - NASASpaceflight: <https://www.nasaspaceflight.com/2025/01/starship-flight-7-block-2/>.
- **Confidence:** `primary` (SpaceX statement) and `secondary` (NSF).
- **Supports:** the forward flaps were made smaller and moved toward the tip, away from the
  heat shield. NSF adds that the Block 1 flaps were 180° apart and that the Block 2 forward
  flaps moved up and leeward.
- **Does not support:** the size of the shift.

### Flight timelines and broadcast values

- **Where:**
  - Wikipedia flight pages (Flight 5, Flight 11).
  - The Flight 14 broadcast anchors, held in the repo with frame hashes.
  - The Flight 15 burn timeline as reported in the press and recorded in
    `data/flight_profiles/starship_flight15_catch_burn_estimate.json`.
- **Confidence:**
  - Flight 14 anchors: `primary` (broadcast frames), with the altitude datum unspecified.
  - Timelines: `secondary`.
- **Data:** [data/starship_flight_observations.json](data/starship_flight_observations.json).

### IFT-4, IFT-5 and IFT-6 webcast telemetry (OCR)

- **Where:** SofieBrink, StarshipTelemetryExtractor (MIT licence),
  <https://github.com/SofieBrink/StarshipTelemetryExtractor>, `Examples/`.
- **Confidence:** `secondary`. This is a third-party OCR of the primary broadcast
  telemetry, with automatic gap filling and outlier removal.
- **Supports:**
  - Per-frame Starship altitude (1 km display resolution) and speed (1 km/h) through the
    terminal belly flop, the flip and the landing burn of three flights.
  - Measured steady ballistic ratio m/(C_D S) between 12 and 2 km:

    | Flight | Range | Mean |
    | --- | --- | --- |
    | IFT-4 | 562–649 kg/m² | 614 kg/m² |
    | IFT-5 | 491–538 kg/m² | 520 kg/m² |
    | IFT-6 | 536–582 kg/m² | 566 kg/m² |

  - Landing burn from about 93 m/s to below 8 m/s: 11.7 s (IFT-4), 15.9 s (IFT-5) and
    14.5 s (IFT-6).
- **Does not support:**
  - Mass and C_D·S separately.
  - Attitude or flap positions.
  - Mission-elapsed time: the time is video time.
- **Use:**
  - A historical gate on the model's terminal ballistic ratio.
  - A reference duration for the landing and catch burn.
- **Data:**
  - [data/ift_terminal_descent_telemetry.json](data/ift_terminal_descent_telemetry.json);
  - reduced CSVs in `data/ift_terminal_descent/` with `ATTRIBUTION.md`;
  - analysis in `scripts/ift_terminal_descent.py`.

Other telemetry sources checked:

- shahar603/Telemetry-Data covers Falcon 9 to 2020. It also holds the telemetry of the 2017
  BFR EDL animation, which is an older design concept.
- The Launch Dashboard API has no Starship data.
- chrisjbillington/starship_telemetry and osajus/starship_telemetry cover early IFT ascent
  or tools only.

### Flap actuation

- **Where:** Teslarati and Inverse reports; a May 2026 V3 summary on Slashdot, citing
  Teslarati.
- **Confidence:** `secondary`.
- **Supports:**
  - The flaps are driven by electric actuators with Tesla drive motors and battery packs.
  - V3 changed from two actuators per flap to one actuator with three motors.
- **Does not support:** actuation rate or torque. The model's 25°/s remains a simulator
  estimate.

### Starship V3 dimensions compendium (photogrammetry)

- **Where:** spacecraft-models/starship, `dimensions.md`,
  <https://github.com/spacecraft-models/starship/blob/main/dimensions.md> (last pushed
  2026-11-02). It cites NASASpaceflight photos, Ringwatchers, NSF reports and Wikipedia.
- **Licence:** CC BY-SA 4.0 for the model, scripts and analysis; the reference images are
  excluded. Facts are recorded with attribution.
- **Confidence:** `estimate`. Each value is labelled Published, Reported or Estimated with
  its error, typically ±0.6 m and ±5°.
- **Supports:**
  - V3 ship height 52.1 m, from skirt edge to tip.
  - Nosecone: tangent ogive about 13.7 m ± 1 m long.
  - Forward-flap geometry:
    - hinge at about 98° and 262° from windward, running up the ogive from z 43.3 m
      (radius 4.0 m) to 48.6 m (radius 2.2 m), which makes a tilt of about 19° to the axis;
    - planes turned about 14° leeward;
    - swept trapezoid of about 14 m².
  - Aft flaps: hinges at 90° and 270°, leading-edge root at about z 15 m, about 4 m reach,
    thickness tapering from 0.7 to 0.35 m.
  - Catch pins at z ≈ 39.0–39.9 m.
  - The V3 RCS layout (reported).
- **Does not support:** flap deflection ranges or rates, centre of mass, mass.
- **Use:** correcting the model's V3 flap stations and hinge geometry.
- **Data:**
  [data/v3_ship_geometry_photogrammetry.json](data/v3_ship_geometry_photogrammetry.json).

### IFT-4/5/6 full-flight extracts: entry corridor and booster catch

- **Where:** same OCR source as above, reduced to 1 Hz for the whole flight
  (`data/ift_terminal_descent/ift*_full_flight_1hz.csv`); analysis in
  `scripts/ift_entry_and_booster.py`.
- **Confidence:** `secondary`.
- **Supports:**
  - The ship entry corridor (speed at each altitude), which repeats closely across three
    flights:

    | Altitude | Speed |
    | ---: | --- |
    | 50 km | 12,500–12,900 km/h |
    | 40 km | 6,600–6,900 km/h |
    | 30 km | about 2,900–3,000 km/h |
    | 20 km | about 1,000–1,080 km/h |

    Mach 1 falls at 22–23 km.
  - The IFT-5 Super Heavy return and first tower catch:

    | Event | Value |
    | --- | --- |
    | Peak ascent speed | 5,274 km/h at 64 km |
    | Boostback minimum | 1,203 km/h at 91 km |
    | Apogee | 96 km |
    | Peak descent speed | 4,394 km/h at 26 km |
    | Landing burn | starts at about 1,209 km/h near 1 km; hard phase to 239 km/h in about 6 s (≈ 47 m/s²); zero speed 24.8 s after the start |

- **Use:**
  - A speed-against-altitude gate for entry recalibration (the Flight 14 and Flight 15
    descents). It does not depend on time alignment.
  - Booster catch-burn references.
- **Data:** [data/ift_entry_corridor.json](data/ift_entry_corridor.json).

### FAA LC-39A environmental impact statement, noise study

- **Where:** FAA, Final EIS Volume II, Appendix C.1 Part 1 (KBR, June 24, 2025),
  <https://www.faa.gov/space/stakeholder_engagement/spacex_starship_ksc/SpaceX-SSH-LC-39A-Final-EIS-Volume-II-AppC1-Noise-Report-Part1.pdf>.
- **Confidence:** `primary`. A government document whose trajectories and thrust schedules
  SpaceX supplied. It describes the future 70 m ship with 9 Raptors, not the flown V3.
- **Supports:**
  - The ship's descent is mostly unpowered, with landing thrust over about the last 550 m
    (1,800 ft).
  - The ship is supersonic until just below 22.9 km (75,000 ft). This matches the IFT
    telemetry.
  - Booster landing thrust comes within the last ~1.5 km, and the booster is supersonic to
    ~2.7 km.
  - Ascent timeline: MECO T+169 s, separation T+171 s, booster touchdown T+495 s.
- **Does not support:** the trajectory files themselves, which are referenced but not
  tabulated.
- **Use:** the ignition altitude of the catch burn; the transonic altitude.
- **Data:**
  [data/faa_lc39a_noise_eis_2025.json](data/faa_lc39a_noise_eis_2025.json).

### Raptor figures (compendium and gimbal evidence)

- **Where:** the dimensions compendium above, Raptor section. It labels each figure as
  SpaceX-published or reported.
- **Supports:** thrust of 280 tf in testing (published) and about 250 tf as flown on V3
  (reported); throttle 40–100 %; gimbal ±15° (reported); engine mass 1,525 kg (published);
  Isp.
- **Gimbal evidence:** ±15° on two axes recurs across Everyday Astronaut, Wikipedia and
  SpaceX test footage, all `secondary`. A 2020 forum thread asks whether the figure is the
  total travel instead. No primary specification and no gimbal rate were found.
- **Gimbal rate (searched 2026-11-25; no Raptor figure exists in public sources):** the
  model's 10°/s is an estimate. The only heavy-engine analogs found are historical, and
  none of them supports a faster rate:
  - **Saturn V F-1:** 5°/s maximum thrust-vector rate over ±5°, per the Rocket Propulsion
    Evolution history (`secondary`,
    https://www.enginehistory.org/Rockets/RPE08.11/OneSecond.shtml). The model's F-1 runs at
    2°/s, an estimate (`data/provenance/apollo*_saturn5_*.json`).
  - **J-2 (S-II):** ±7° at 8°/s, already recorded as `published` from RPE 8.20 for the
    Apollo engines in this repo. An OCR copy of the SA-507 flight manual gives the same 8°/s
    over ±7°.
  - **Space Shuttle main engine:** a gimbal rate of 5°/s was observed on STS-51L and
    flagged as unexpected (Rogers Commission vol. 3, figure 69, `primary`, observed value,
    not a limit; https://www.nasa.gov/history/rogersrep/v3n49a.htm). A 10–20°/s servo
    range appears only in an unsourced slide deck.
  - **AS-501 technical summary:** its 5°/s pitch/yaw rates are abort-sensing body-rate
    thresholds, not actuator rates.
- **Raptor actuators:** they were hydraulic on Flight 1 (an auction listing,
  `unverified`). An electric TVC was announced for the booster later; no rate was given.
- **Decision:** keep 10°/s. A faster gimbal is not a data-backed way to raise the catch
  burn's attitude bandwidth.
- **Use:** check the engine models. Every modelled Raptor gimbals 6–7°, and the ship's
  Raptor 2 sea-level thrust is 11 % below the published 230 tf.
- **Data:** [data/raptor3_reference.json](data/raptor3_reference.json).

### Landing flip timing on public video (frame by frame, 2026-12-07)

- **Where:**
  - Flight 13 drone footage: <https://www.youtube.com/watch?v=Dn_fAdp-yPw>, a re-upload of
    SpaceX footage; a continuous shot at 24 fps.
  - Flight 6 buoy camera: <https://www.youtube.com/watch?v=_pfKx4NUc-E>, also a re-upload; 30
    fps, fish-eye.
- **Confidence:** `secondary`. Times are reliable to about ±0.25 s. Apparent attitude is not
  corrected for camera geometry, which dominates while the camera looks steeply up.
- **Supports** (Flight 13, seconds from the start of the clip):
  - first light at the engine skirt at 2.5 s, while still in the belly flop;
  - short plumes, low thrust, from 2.75 to 7.5 s;
  - long full-thrust plumes from 7.75 s;
  - axis vertical at about 12.6 s;
  - plume end at about 19.5 s, about 17 s of burn in all.

  Flight 6: first light 2.0 s, vertical 13.5 s, water contact 19 s. Together with the SpaceX
  timelines (landing flip 3–5 s before the landing burn), the engines light into a low-thrust
  phase of about 5 s before full thrust.
- **Does not support:** the true pitch angle against time, because of perspective.
- **Use:** the landing-relight thrust history and the flip timing of the catch burn.
- **Data:** [data/landing_flip_video_timing.json](data/landing_flip_video_timing.json).

### Flight 15 ship catch on the SpaceX telemetry overlay and two cameras (2026-12-08)

- **Where:**
  - Webcast replay with the SpaceX overlay: <https://www.youtube.com/watch?v=KqGPHd7XAbs>.
    The overlay gives altitude (0.1 km), an attitude icon, an engine status icon (lit engines
    turn white) and an arm status icon.
  - Drone view: <https://www.youtube.com/watch?v=kbJBJOHk33g>. The drone is static and the tower
    is in frame.
  - Tower-top camera looking up: <https://www.youtube.com/watch?v=AAt__NfP9No>.
  - Flight 12 close-up tracking shot: <https://www.youtube.com/watch?v=CoDh-NY2jS8>.
- **Confidence:**
  - Overlay values are `primary`, read at 4 frames per second. Crossing times are good to about
    ±0.15 s and segment speeds to about ±10 %.
  - Video attitude angles are `secondary`: apparent, ±5°.
- **Supports** (Flight 15, times from first engine light):
  - Before the burn, the belly flop falls at about 100 m/s between 3.5 and 1 km.
  - The three centre engines light in sequence, about 0.5 s apart, at about 1.1 km. The ship is
    still in the belly-flop pose, and the plumes are short and split for about 4 s.
  - The pitch-up takes about 2 s on the attitude icon (about 25°/s mean, the same rate as the
    Flight 12 tracking shot). The ship is vertical 5.5 s after first light, at about 0.6 km.
    Both the drone and the tower camera agree.
  - The drone shows the pitch-up overshooting into a retrograde lean of 25–30° (apparent). The
    ship holds it for about 4 s, which brakes the horizontal motion toward the tower, then
    straightens over about 3 s.
  - Mean descent rate: 0.95→0.55 km at about 89 m/s; 0.55→0.35 km at about 60 m/s;
    0.35→0.25 km at 45 m/s; 0.25→0.15 km at 22 m/s.
  - The burn steps from three engines to two at L+11.0 s (about 0.3 km, about 50 m/s), and from
    two to one at L+17.25 s, 0.25 s before the arms report the catch.
  - All engines are off at L+18.6 s. The ship covers about 1 km from first light to the catch.
- **Does not support:** speed during the burn (the speed gauge is replaced by the flap icon below
  about 500 km/h), nor the true pitch angle.
- **Use:**
  - ignition altitude and speed of the catch burn;
  - flip duration and rate;
  - the retrograde-lean braking phase;
  - the engine-count schedule;
  - the burn duration.
- **Data:** [data/landing_flip_video_timing.json](data/landing_flip_video_timing.json), clips
  `flight15_*` and `flight12_tracking`.

### Landing burns on the SpaceX webcast overlays, IFT-4 to Flight 14 (2026-12-08)

- **Where:** full SpaceX broadcast re-uploads by TheSpaceEngineer, read straight from the
  stream at 2–4 frames per second:
  - IFT-4: <https://www.youtube.com/watch?v=OZVR2SNjyug>
  - IFT-6: <https://www.youtube.com/watch?v=ZW_vcTfKFk8>
  - Flight 10: <https://www.youtube.com/watch?v=TQRekjtwWFc>
  - Flight 11: <https://www.youtube.com/watch?v=MpLY1zdHM58>
  - Flight 12: <https://www.youtube.com/watch?v=mRi55GyADv8>
  - Flight 13: <https://www.youtube.com/watch?v=EEYoPh9U3Kg>
  - Flight 14: <https://www.youtube.com/watch?v=Waj6lmBHpGw>

  The IFT-5 overlay was not read: it is a night landing and the extraction failed.
- **Confidence:** `primary` overlay values, read by eye. Times are good to ±0.25 s and icon
  angles to ±10°. On IFT-4 and Flight 10 the engine icon does not light.
- **Supports:**
  - Light point: on Flights 11–15 the first engine lights at 0.9–1.1 km and 94–102 m/s. IFT-6
    lit below 0.5 km, out of an 84 m/s belly flop.
  - Engine start: the three centre engines light 0.25–0.5 s apart. Flight 12 lit only two.
  - Pitch-up: it starts 2.0 s after first light on IFT-6 and 3.0–3.75 s after on Flights
    11–15. The rotation itself takes 2–3.25 s, and the ship is vertical 4.75–6 s after first
    light.
  - Speed rise through the flip: 9.4 m/s on IFT-6, under 1 m/s on Flights 11–14. On IFT-4 the
    speed only falls.
  - After vertical: a lean of 10–20° (icon) for 3–5 s, then vertical again.
  - Deceleration: it peaks at 10.6–13.9 m/s² in the 2–4 s after vertical. Burns last 17–20 s.
  - Engine count: 3→2 about 10–12 s after first light, at 20–50 m/s. Then either 2→1 for the
    last 1.4–2.5 s (Flights 13 and 15) or 2→0 (Flight 11).
- **Does not support:** throttle settings, the gimbal angles, or the true pitch angle. The icon
  is a rendered 3-D outline whose projection changes with heading.
- **Use:**
  - the catch-burn light point and the pre-light time;
  - the flip rotation rate;
  - the post-vertical lean;
  - the deceleration envelope;
  - the engine-count schedule;
  - candidate gates.
- **Data:** [data/landing_flip_video_timing.json](data/landing_flip_video_timing.json),
  section `webcast_telemetry`.

### Super Heavy descent (same OCR extracts)

- **Where:** `data/ift_terminal_descent/ift*_full_flight_1hz.csv`, booster columns;
  analysis in `scripts/ift_booster_descent.py`.
- **Confidence:** `secondary`.
- **Supports:**
  - Apogee 96–109 km.
  - Peak descent speed 4,200–4,460 km/h at 24–27 km.
  - Peak aerodynamic deceleration 4.5–5 g between 12 and 8 km.
  - Implied ballistic ratio m/(C_D S) of about 2,000–3,000 kg/m² between 20 and 2 km,
    mostly 2,200–2,800, consistent across three flights.
- **Does not support:** mass and C_D separately, or the flight-path angle.
- **Data:** [data/ift_booster_descent.json](data/ift_booster_descent.json).

### Grid fin aerodynamics

- **Where:**
  - NASA, Grid Fin Stabilization of the Orion Launch Abort Vehicle (NTRS 20110013520):
    wind-tunnel normal force per fin, Mach 0.5–2.5, at Ames 11×11 ft and 9×7 ft,
    <https://ntrs.nasa.gov/api/citations/20110013520/downloads/20110013520.pdf>.
  - 19th International Symposium on Ballistics (2001): grid-fin normal force well below
    planar fins at Mach 0.75–1.5, from cell choking and shock reflection, and about equal
    above Mach 2, <http://aux.ciar.org/ttk/mbt/papers/symp_19/EB13_511.pdf>.
  - ICAS 2004 grid-pattern study: lower normal-force slope for the hexagonal pattern at
    Mach 0.8, <https://www.icas.org/icas_archive/ICAS2004/PAPERS/092.PDF>.
- **Confidence:** `primary` (NASA) and `peer-reviewed`.
- **Use:** if the Super Heavy grid fins are modelled explicitly. Today the booster flies one
  calibrated axial C_D of 1.00.

### Mechazilla

- **Searched:** arm closing speed, carriage travel, catch damping.
- **Found:**
  - Cable-and-pulley carriage (Teslarati, Universe Today).
  - Hydraulic damping is claimed only by a secondary blog, unconfirmed.
- **Not found:** no engineering or SpaceX figures.
- **Note:** the 36 m arm length in Baidu Baike comes with other implausible figures. Treat
  the catch mechanism's dynamics as unpublished.

### Chen Y. et al. (2023). Online trajectory optimization method for large attitude flip vertical landing of the Starship-like vehicle. Mathematics 11(2):288

- **Where:** https://www.mdpi.com/2227-7390/11/2/288 (read 2026-12-08). The values below come
  from Table 1, read from an extracted summary, because the table is an image. Verify them
  against the PDF before using them as numbers.
- **Confidence:** `peer-reviewed` optimal-control study. The parameters are the authors'
  assumptions, not SpaceX data.
- **Supports:**
  - Initial mass 120 t and dry mass 85 t.
  - Length 50 m and radius 4.5 m.
  - Centre of mass at 20 m and centre of pressure at 22.5 m. The centre of mass sits aft of
    the centre of pressure, so the belly flop is pitch-unstable toward tail-down.
  - Pitch inertia as a uniform cylinder, J = (1/12)·m·(6r² + l²), which is about
    2.6 × 10⁷ kg·m² at 120 t.
  - Thrust 880–2,210 kN, nozzle swing ±20° at 20°/s, and Isp 330 s.
  - The flip starts at 600 m and 85 m/s down from a 90° pitch.
- **Use:** the third independent bound, with Chen 2025 and Li 2022, on the landing pitch
  inertia and centre of mass (MODEL_COMPARISON item 7b, "Mass properties decide the flip").

### Mass estimates

- **Where:** press and community estimates (Payload Space, New Space Economy, r/spacex).
- **Confidence:** `estimate`.
- **Supports:** only ranges. Dry mass about 100 t (V1, per Musk 2021), about 155 t (Block 2,
  a community estimate from flight data) and about 75 t (V3, a guide's estimate).
- **Use:** bound the mass when comparing terminal speed. Never use these as model inputs.

## Reference fluid dynamics

### Jorgensen L. H. (1977). Prediction of static aerodynamic characteristics for slender bodies alone and with lifting surfaces to very high angles of attack

- **Where:** NASA TR R-474 (1977), cited by report number as in
  `data/provenance/rigid_body_fidelity_2026.json`. The NTRS link is not yet verified.
- **Confidence:** `primary`.
- **Supports:**
  - Crossflow drag C_dn against crossflow Mach and Reynolds (figs. 1–3), including the drag
    crisis.
  - The finite-length factor η (figs. 4–6).
- **Use:** already implemented (`CrossflowDrag`, gates F1).

### Achenbach E. (1968). Distribution of local pressure and skin friction around a circular cylinder in cross-flow up to Re = 5 × 10⁶

- **Where:** J. Fluid Mech. 34(4):625–639. Values below are quoted by later work, for
  example <https://www.sciencedirect.com/science/article/pii/S0167610524001843>.
- **Confidence:** `secondary`.
- **Supports:**
  - C_D ≈ 0.2 in the supercritical plateau.
  - C_D ≈ 0.7 in the transcritical range.
  - Transcritical drag rises with roughness (Achenbach 1971).
- **Does not support:** Re ≈ 10⁷–10⁸, Starship's terminal crossflow regime, which lies
  beyond the 5 × 10⁶ range.
- **Use:** bound the broadside drag at transcritical Reynolds numbers.
- **Data:** [data/cylinder_crossflow_reference.json](data/cylinder_crossflow_reference.json).

### Hoerner S. F. — Fluid-Dynamic Drag (1965) and Fluid-Dynamic Lift (1985)

- **Confidence:** `secondary`. Values are quoted, for example, by Monash (17th AFMC),
  <https://www.flair.monash.edu.au/intranet/proceedings/17afmc_proceedings/PDF/212_Paper.pdf>.
- **Supports:** broadside plate C_N at 90° of 1.18 for a square plate and 1.21 for side
  ratio 4.
- **Use:** already the broadside value of `BodyFlapAerodynamics` (1.2).

### Torres G. E., Mueller T. J. (2004). Low-aspect-ratio wing aerodynamics at low Reynolds numbers

- **Where:** AIAA J. 42(5):865–873. Parameters are quoted in
  <https://doi.org/10.3390/aerospace10070597>.
- **Confidence:** `secondary`.
- **Supports:**
  - Rectangular flat plates, 0.5 ≤ AR ≤ 2, α ≤ 50°, Re about 7–10 × 10⁴.
  - For AR 0.5, α_m ≈ 35°, K_p = 0.831 and K = 0.67; edge-vortex lift dominates.
- **Use:** check the plate lift term at low aspect ratio. The Starship flaps have
  AR ≈ 0.45–0.65, at far higher Reynolds numbers.

### Finite plates at high incidence

- **Where:** J. Fluid Mech. 846:82–120 (2018); AR ≈ 4,
  <https://yakari.polytechnique.fr/Django-pub/documents/yuelong2018rp-1pp.pdf>.
- **Confidence:** `peer-reviewed` measurement, but for a pitching plate, not a static one.
- **Supports:** C_N rises to a plateau for 30° < α < 70°, then falls slightly toward 90°.
- **Use:** the shape of the plate normal force law between 30° and 90°.

## Earlier register

The general entry-physics sources are in
[../REENTRY_PHYSICS_SOURCES_2026-09-25.md](../REENTRY_PHYSICS_SOURCES_2026-09-25.md): the
U.S. Standard Atmosphere, Sutton–Graves heating, Calhoun on entry flight control, and the
NASA 6-DoF check cases.
