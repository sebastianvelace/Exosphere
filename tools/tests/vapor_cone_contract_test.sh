#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
CONE="$ROOT/scripts/VaporConeController.cs"

fail() { echo "vapor_cone_contract_test: FAIL: $*" >&2; exit 1; }
has() { rg -q --fixed-strings "$1" "$CONE" || fail "$2"; }

[[ -f "$CONE" ]] || fail "missing VaporConeController.cs"

# A visual effect: bounded sampling, no node writes while nothing changes.
has 'VisualSamplePeriodSeconds = 1.0 / 20.0' "visual cadence missing"
has 'if (_visualSampleTimer > 0.0) return;' "sample timer missing"
has 'if (_cone.Visible == visible) return;' "visibility is not dirty-gated"
has '"ActiveVesselRenderer"' "the cone is not synchronized to the active vessel frame"
if rg -q --fixed-strings 'Parts.Parts' "$CONE"; then fail "the cone scans the parts every sample"; fi

# The old ring used the speed about the centre of the Earth and glowed on the pad.
has 'EntryFlightDiagnostics.Evaluate(vessel, earth)' "the cone does not read the shared air data"
# The picture has its own sun direction; the physical one left the cone dark at noon.
has 'SunController.SolarElevationDegrees' "the cone is not lit by the sun of the picture"
has 'VaporCone.Strength(' "the cone bypasses the tested rule"
if rg -q 'earth\.Velocity|EmissionEnergy' "$CONE"; then fail "the glowing inertial-speed ring came back"; fi

echo "vapor_cone_contract_test: PASS (sample=20Hz, visibility dirty-gated, air data only)"
