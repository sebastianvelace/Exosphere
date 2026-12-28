# Starbase pads and site equipment (2026-12-28)

## What changed

- Pad 2 is drawn with its own tower, square mount, flame trench and moving arms.
- The equipment around the pads (tank farm, pump houses, pipe racks, deluge tanks, bunkers, Starhopper) replaces
  the plain cylinders and boxes. The 18 horizontal tanks and five buildings stand on their OpenStreetMap
  positions; everything else follows an affine fit over seven features known in both, with errors of 2 to 12 m.
- Pad 1 uses the same tower mesh and ship arm. Its round mount, catch arms and dimensions did not change.
- Each pad shows the tower of the other one on its mapped position.
- Pad 1 moved to its photographed mount: 25.996201, -97.154413, read by eye, +/-10 m. It was about 250 m away.

The models are by El Próximo Framework en el Espacio; see `assets/third_party/spacex_blender/NOTICE.md`.

## Pad 2 keeps its launch origin

The real mount of Pad 2 is at 25.996782, -97.158029 (+/-15 m). The game launches from 25.9976, -97.1573, which is
116 m away, and the qualified Flight 15 catch was flown from there. The nine qualified cells were flown again from
the real mount: same seeds, indices 0 to 99, one flight each, 900 flights.

Rule written before flying: the site moves only if every cell keeps at least 99 of 100 caught and every catch is
inside every band.

| Cell (November day) | 50 Hz | 60 Hz | 120 Hz |
| --- | --- | --- | --- |
| 12 | 100 caught, 100 in band | 100, 100 | 99, 99 |
| 13 | 99, 99 | 99, **98** | 100, 100 |
| 14 | 100, 100 | 99, 99 | 100, 100 |

896 of 900 were caught. One catch, day 13 at 60 Hz, index 55, peaked at 15.136 m/s2 at the skirt datum, over the
limit of 15. The rule is not met, so **the launch origin did not move**.

`mount_latitude` and `mount_longitude` hold the real mount. Only the drawing reads them: the photograph, the map and
the equipment are centred there, so the pad appears on its photographed place. The flight reads `latitude` and
`longitude`. `tools/tests/starbase_pad2_contract_test.sh` fails if the launch origin changes.

## Limits

- pads-5 stays open for Pad 2. Closing it needs more margin on peak deceleration and a new qualification.
- Tower 2 really stands 29 m north of its mount. The game keeps it to the west, where the catch was qualified.
- The equipment shows the site of the map, not the state of each launch day.
- No record says where the arms of the other tower were parked: tower 1 shows them at 34 m, tower 2 shows none.
