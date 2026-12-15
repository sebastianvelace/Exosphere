# Flight 15 fixed-arm control audit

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

No experimental guidance was adopted. Next isolate the powered phase using the clean-arrival trace. Predict distance to first horizontal stop including the flip and gimbal lag, then compare it to actual range at light. The inferred first stop near 350 m explains why nominal 300 m delivery can still miss. Moving the lead to 350 m throughout entry also changes heading history and missed all five in the damping-6 trial. Keep the early glide target independent from the powered stopping prediction.
