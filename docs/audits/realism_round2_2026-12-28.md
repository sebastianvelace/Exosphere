# Realism round 2 (2026-12-28)

Second round towards [`docs/realism_goal.md`](../realism_goal.md): 34 of 100 criteria met, 20 before. Values of each
criterion are there; this page keeps what changed, how it was checked and what is still wrong.

## Pads and vehicles

- **Starbase.** Both pads, their towers and the equipment between them come from the SpaceX-Blender models, with the
  permission of their author. See [`starbase_pads_2026-12-28.md`](starbase_pads_2026-12-28.md).
- **Raptors.** Seen from below the bells had no inner wall and vanished. Each drawn engine is now paired with its simulated
  mount (`Visual/DrawnEngines`): engine and flame lean with the gimbal, only burning engines glow inside, and the cooled
  outer wall stays dark. The circles of the ship's engines are the author's reading, not a measurement.
- **Cape.** The wide photograph was drawn 4,890 m off in longitude. It now matches the true coordinates at five pads.
  At night three searchlights light the vehicle and the unlit land beside the pad is dark.
- **Saturn V.** Nine service arms swing back at liftoff. Eight retro-rockets and four ullage motors part the stages, and the
  interstage drops 30 s later.

## Flight

- **Falcon 9 and New Glenn** fly their published sequence to orbit with the launch key alone: cutoff with the landing
  reserve, separation, second stage, and a fairing that leaves in two halves.
- **Resumed flights.** A save keeps the memory of the guidance, the mission clock and the control epoch. After [F9] a
  Starship climb is 0.1 m from the uninterrupted one 40 s later.
- **Life support.** Crews used 55 to 80 times too much air and died after 9 h. They now use the NASA BVAD rates.
- **Radio.** A crewed craft keeps its autopilot and its burns behind the Moon.

## Picture

- Each propellant has its own flame, sized by the nozzle; the S-IC flame fades with altitude and climbs the hull as in the
  tracking films.
- The sky darkens with the air left above the observer, and it is black over a body without air. The sky of Mars comes from
  the measured size and colour of its dust.
- Other vessels were drawn 2.8 times too far away.

## Checks

2,319 fast tests, the slow physics classes, the Flight 14 segments and 72 contracts pass on the merged tree. The Flight 15
catch flown from the menu is verified. GPU time per frame on the
integrated GPU, before and after: Starship 23.6 and 23.1 ms on the pad, 21.7 and 21.6 ms at T+45 s; Saturn V 20.3 and 20.3 ms
on the pad, 25.9 and 26.4 ms at T+42 s with the scene frozen (0.5 ms is the new flame). Starbase needs 73 to 88 % fewer
draw calls.

## Known defects

- **Apollo 11 cannot reach the Moon in the game.** Fixed the same day, see
  [`saturn_ascent_and_injection_2026-12-28.md`](saturn_ascent_and_injection_2026-12-28.md). As found in this round: the S-IVB reaches the parking orbit with 69.5 t of propellant for a
  planned injection of 3,202 m/s, runs out of oxygen, and turns at 0.4 to 0.6 rad/s during the burn. The version before
  this round does the same, so round 1 or earlier caused it. The unit tests do not see it: they start from an ideal state.
- A Saturn V in free flight does not reach orbit under the generic [G]: it drops the S-II with 33 t of oxygen left.
- Pad 2 launches 116 m from the mount it is drawn on (see the Starbase page).
- The landing flame of Starship is hard to see by day.
- Colours and opacities of the flames, the searchlights and the dark countryside are estimates.
