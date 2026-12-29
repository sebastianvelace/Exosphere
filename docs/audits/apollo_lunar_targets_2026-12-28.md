# Apollo 8 and Apollo 11 fly to a place at an hour (2026-12-28)

Goal criteria `orbit-6` and `orbit-8` in [`realism_goal.md`](../realism_goal.md). Before this, Eagle landed 21 h early near 123° W in
the dark, and Apollo 8 came home over 28 h late with a 108 m/s correction. Both transfers were free: they took the cheapest arrival and
left the hour and the plane of the lunar orbit to chance. Nothing about the forces was wrong.

## What changed

- **Arrival.** `LunarArrivalTarget` holds an hour and a place under the orbit. Apollo 11: Tranquility Base at the landing hour. Apollo 8:
  the site at 2.63° N 34.03° E with the Sun 6.74° high. The launch plane is cut for a Moon 2.6 h ahead of the arrival.
- **Return.** `EarthReturnTarget` holds the hour, the place and the steepness of the entry; the TEI is steered, not cut on energy.
- **Descent.** Eagle drifts free until 15 min before the powered descent. Before, its jets corrected the attitude for the whole coast, which
  held the game to three times real time.
- **Second lunar burn.** It no longer refuses a perilune up to 10 km below its target.
- **Attitude on rails.** A coast that ended in microseconds at a 1969 epoch stopped with an accuracy error; its rounding budget now has
  the same floor as the slosh integrator.

## Results from the pad, simulation only

| Apollo 8 | Flown | Simulated |
| --- | --- | --- |
| Lunar orbit insertion, cutoff | 69:12:27 | 69:12:01 |
| TEI | 1,072.6 m/s in 203.7 s | 1,072.1 m/s in 210.7 s |
| TEI cutoff | 89:22:40 | 89:15:41 |
| Transearth corrections | 1.5 m/s | 3.15 m/s in three burns |
| Entry | 146:46:13, 36,221 ft/s, −6.50° | 146:46:27, 36,220 ft/s, −6.39° |
| Highest load | 6.84 g | 6.13 g |
| Splashdown | 147:00:42, 8.10° N 165.00° W | 147:02:03, 8.00° N 167.14° W (236 km) |

| Apollo 11 | Flown | Simulated |
| --- | --- | --- |
| Lunar orbit insertion | 75:49:50, 357.5 s | 75:49:04, 363.8 s |
| Orbit after it | 60.0 × 169.7 n mi | 53.3 × 169.7 n mi |
| Descent orbit insertion | 101:36:14 | 101:33:51 |
| Powered descent | 102:33:05 | 102:30:13 |
| Landing | 102:45:40 at 0.674° N 23.473° E, Sun 10.8° | 102:42:28, 180 m away, Sun 10.7° |

Tests: `Apollo8ReturnScenarioTests`, `Apollo11LandingSiteScenarioTests`. Sources and derivations:
`data/provenance/apollo_lunar_targets_2026.json`.

## In the game

Both missions were flown with [L] from the pad to the end, with no other input, on the frame clock of the game.

| Event | Flown | Game |
| --- | --- | --- |
| Apollo 8 TLI burn | 317.7 s | 318.3 s |
| Apollo 8 TEI cutoff | 89:22:40, 203.7 s | 89:25, 210.4 s |
| Apollo 8 splashdown | 147:00:42, 8.10° N 165.00° W | 147:02:24, 7.89° N 167.15° W (238 km) |
| Apollo 11 landing | 102:45:40, 0.674° N 23.473° E | 102:43:37, 0.674° N 23.479° E (180 m) |
| Apollo 11 powered descent | 756 s | 729 s |

The runs found two older defects, now fixed. Below 25 km Apollo 8 changed its phase twice and saved a checkpoint in every frame. The
landing of Eagle closed the campaign mission in the middle of a physics step, which broke the save and then the systems clock.

## Limits

- **Apollo 11 has no way home.** Eagle's ascent, the rendezvous and its return are not flown, so `orbit-8` stays open.
- The entry point is the target of the return; the speed, the load and the splashdown are results. The published heading of Apollo 8 at
  entry does not agree with the direction of the Moon by 1.8°, so the plane goes through the published place.
- The TEI of Apollo 8 burns 3.4 % longer than the flown one for the same speed.
- The finite insertion burn leaves the perilune of Apollo 11 at 53 n mi instead of 60.
- Planning a dated arrival takes one to three seconds in a single frame, at orbit insertion.
