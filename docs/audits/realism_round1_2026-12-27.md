# Realism round 1 (2026-12-27)

First round towards [`docs/realism_goal.md`](../realism_goal.md). Each line gives the value before and after, against the
published value. Tests named here run in the ordinary suite. Limits are part of the result.

## Moon and coasts

- **Globes.** Every body turned about the wrong pole and was drawn mirrored. The renderer now takes its attitude from the
  simulation: rendered and simulated sub-Earth points agree to 0.01°, and the simulated one agrees with JPL Horizons to 0.1°
  (`BodyOrientationTests`).
- **Coasts under real forces.** On-rails flight integrates the same forces as real-time flight, at any warp
  (`CoastTrajectory`, `CoastField`). From the published Apollo 11 TLI state, x1000 used to pass the Moon at 1,552 n mi and
  45 min late; it is now 10.3 m and 0.6 s from the x1 reference, at 655 n mi. The node of a 1,200 km orbit drifts −3.392°/day
  against −3.385 (it did not drift). A tick at x100000 costs 10.0 ms in low orbit (51.5 before). `WarpForceParityTests`.
- **Lunar gravity.** Dated missions fly GRGM1200A to degree 60: the 66.1 × 54.5 n mi orbit of Apollo 11 becomes 63.1 × 56.7
  at 100:40 (flown 63.7 × 56.0). `LunarGravityFieldTests`.
- **Aims.** Lunar and return plans close on the flown coast (`CloseAim`): 110.97 to 111.12 km for a 111 km perilune, where
  the conic plans missed by thousands of kilometres. `LunarAimRealForcesTests`.
- **Eagle.** The descent flies the phases of NASA TN D-6846 on an engine that cannot run between 63 % and full thrust: high
  gate at 7,460 ft and 509 s (7,515 ft, 506 s), low gate at 607 s (606 s), contact at 741 s (756 s), 0 s commanded in the
  forbidden band (548 s before). `Apollo11PoweredDescentScenarioTests`.

Open: real-time flight of a dated mission drifts 28 mm/s from the coast (50 m in 30 min) at a 1/60 s frame, so that criterion
stays open, and it grows with the frame rate (about 200 m at 144 frames per second). The probable cause is that `TickPhysics`
places the bodies at `CurrentTime + dt` and the next step reads them at the rounded clock. Transfers to Mars and Venus are
still planned on two-body conics, which the coast no longer follows: the encounter shown to the player is wrong. The Moon has no terrain, and Eagle does not aim at the real site yet.

## Vehicles

- **Starship.** Flaps, fins and hot-stage truss stand where photogrammetry puts them: forward flaps 42.2–48.6 m
  (31.2–36.9 before), aft flap tip to tip 16.7 m (9.7), three grid fins at 65.35 m (65.4 measured), an open truss of 40
  struts, a 72.3 m V3 booster. Each drawn flap follows its own simulated deflection. `StarshipAirframeTests`.
- **Saturn V, Atlas, Gemini-Titan.** Paint and outline follow dated photographs; the open ring at the S-IVB joint is closed;
  the Atlas has its tapered tank, boost fairing and black adapter. `HistoricalExteriorTests`.
- **Falcon 9 and New Glenn.** 70.0 m and 98.0 m with the payload inside the fairing, where the payload used to stand on the
  nose. Merlin exits are 0.95 m wide (3.45 before), and no two bells intersect. The attitude loop of [G] had to change with
  the new lengths, because New Glenn was lost with the old gains. `CommercialLauncherGeometryTests`.
- **Frost** grows on the cryogenic tanks that show it in photographs and falls with the liquid level. `CryogenicFrostTests`.

Open: the fairing is never released in flight; the Merlin Vacuum exit is drawn at the recorded 2.95 m because no citable
source for 3.3 m was found; BE-4 and BE-3U exits are estimates; frost disappears at once at its speed limit; the drawn tower
arms do not open to the simulated 10 m half gap; fins do not rotate.

## Effects

- The entry shock stands 0.11 to 0.20 m ahead of the shield of each capsule (4.95 m before) and Starship's edge glows no
  longer follow capsules. `CapsuleShockTests`.
- The vapour cone forms on the hull at the shoulder of each launcher. `VaporConeTests`.
- Lunar dust starts at 41 m, as a sheet of 3° or less, and stops within 2 s of the engine. `SurfaceDustTests`. It burns out to
  white under the default pad light, which is still active at the Moon.
- The launch cloud follows exhaust plus deluge water and the flame trench: 12,535 m³ for the Redstone and 1,212,875 m³ for the
  Saturn V at 8 s, where every rocket raised the same 3.9 million. `LaunchCloudTests`.

## Sound

The flight was silent: every player was created at −80 dB and never raised. Now sound pressure at the listener comes from
sound power, distance, air absorption and the path through the structure (`ExosphereSimulation/Acoustics`), and one playback
curve turns it into signal.

- Starship liftoff −14.3 to −17.8 dBFS with no clipped samples (−86 before); pad idle −51.4 dBFS. Volume is a setting.
- SLS, Falcon 9 and Saturn V sound power within 1 to 2 dB of their published values. `LaunchAcousticsTests`.
- The ground camera hears late and Doppler shifted: 5.60 s at 1,900 m for a computed 5.59. `RetardedSourceTests`.
- Outside in vacuum every sample is zero; the cabin keeps its fans.
- The roar has the spectrum of rocket noise and its crackle. `RocketNoiseSynthTests`.

Open: below 20 Hz nothing is played, so Starship's peak is at 32 Hz and not at 8; crackle of medium rockets is too weak at 1 to
3 km; the cabin wall and structure losses are estimates of ±10 dB; recordings came from Godot's headless mixer.

## Review

Two reviewers repeated the decisive measurements on the joined tree and tried to refute each claim. They confirmed 13 of the
19 gaps reviewed and called six partly met; the open points above include theirs. They also found defects that no test saw.
Fixed before the merge:

- The entry glow of the flaps stayed where the old flaps were, 16 m away, and its colour turned grey where it was faint.
- A 70 Hz cue, inaudible until now, stood 16 to 29 dB above the roar at liftoff.
- Hard-edged frost patches on the S-IVB, against the photographs that the record cites.
- The lunar readout searched the encounter twice a second, 8 to 20 ms each time, in flights that never show it.

Left open: that same search still costs up to 20 ms per refresh during a lunar mission.
