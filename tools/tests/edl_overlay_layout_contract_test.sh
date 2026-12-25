#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
EDL="$ROOT/scripts/EDLController.cs"

fail() {
  echo "edl_overlay_layout_contract_test: FAIL: $*" >&2
  exit 1
}

[[ -f "$EDL" ]] || fail "EDLController.cs missing"

# The entry rail must cover the physical entry envelope.  Once the vehicle is in the
# landing-burn track, the tighter radar scale is intentional and easier to read.
rg -q 'private static float AltimeterMaxAltitude\(Edl phase\)' "$EDL" \
  || fail "altimeter range helper missing"
rg -q 'Edl\.Entry or Edl\.Peak or Edl\.Aero \? 70_000f : 5_000f' "$EDL" \
  || fail "altimeter does not switch from 70 km to 5 km at RETRO_BURN"
rg -q 'float tickAltitude = maxAlt \* \(1f - i / 5f\)' "$EDL" \
  || fail "altimeter ticks are not derived from the active range"
rg -q 'FormatAltitudeReadout\(_alt\)' "$EDL" \
  || fail "altimeter marker does not use the active unit format"
if rg -q 'const float maxAlt = 5000f|float x = 70f, top = vp\.Y \* 0\.25f' "$EDL"; then
  fail "legacy fixed 5 km/fixed-position altimeter remains"
fi

# All three visual blocks must be driven by one reservation object.  This prevents a
# later text change from moving HIGH G back into the thermal panel.
rg -q 'private readonly struct EdlOverlayLayout' "$EDL" \
  || fail "shared EDL overlay layout missing"
rg -q 'Rect2 AltimeterRect' "$EDL" \
  || fail "altimeter reservation missing"
rg -q 'Rect2 TelemetryRect' "$EDL" \
  || fail "telemetry reservation missing"
rg -q 'Rect2 ThermalRect' "$EDL" \
  || fail "thermal reservation missing"
rg -q 'Vector2 HighGOrigin' "$EDL" \
  || fail "HIGH G reservation missing"
rg -q 'var layout = EdlOverlayLayout\.Build\(vp\)' "$EDL" \
  || fail "EDL draw path does not build the shared layout"
rg -q 'DrawAltimeter\(layout\)' "$EDL" \
  || fail "altimeter does not consume the shared layout"
rg -q 'DrawTelemetry\(layout\)' "$EDL" \
  || fail "telemetry does not consume the shared layout"
rg -q 'DrawThermal\(layout\)' "$EDL" \
  || fail "thermal does not consume the shared layout"
rg -q 'DrawStyleBox\(LeftShade, layout\.TelemetryRect\)' "$EDL" \
  || fail "telemetry panel is not bounded by its reservation"
rg -q 'DrawStyleBox\(RightShade, panel\)' "$EDL" \
  || fail "thermal panel is not bounded by its reservation"
rg -q 'DrawGLoad\(layout\.GLoadOrigin, layout\)' "$EDL" \
  || fail "G-load readout does not consume the shared layout"
rg -q 'Caption\("HIGH G", layout\.HighGOrigin' "$EDL" \
  || fail "HIGH G is not anchored to its reserved position"
if rg -q 'float x = 120f|float px = 260f|DrawGLoad\(new Vector2' "$EDL"; then
  fail "legacy fixed telemetry/thermal coordinates remain"
fi

# Telemetry leaves from the left edge and thermal from the right one; at the narrowest supported
# window (800 px, scale 0.85) their reservations must still not meet, nor reach the broadcast band.
python3 - "$EDL" <<'PY' || fail "telemetry and thermal reservations overlap or reach the broadcast band"
import re, sys
source = open(sys.argv[1]).read()
def pair(pattern):
    match = re.search(pattern, source)
    assert match, pattern
    return [float(v) for v in match.groups()]
tele_w, tele_h = pair(r'Rect2 telemetry = new\(new Vector2\(0f, top\), new Vector2\((\d+)f, (\d+)f\) \* scale\)')
therm_x, = pair(r'viewport\.X - (\d+)f \* scale, top\)')
therm_w, therm_h = pair(r'top\),\s+new Vector2\((\d+)f, (\d+)f\) \* scale\);\s+Vector2 telemetryOrigin')
origin_y, = pair(r'telemetry\.Position \+ new Vector2\(\d+f, (\d+)f\)')
g_y, = pair(r'telemetryOrigin \+ new Vector2\(0f, (\d+)f\)')
high_g_y, = pair(r'gLoadOrigin \+ new Vector2\(0f, (\d+)f\)')
assert therm_x == therm_w, "thermal does not end at the right edge"
assert (tele_w + therm_w) * 0.85 <= 800, "side columns meet"
assert origin_y + g_y + high_g_y + 8 <= tele_h, "HIGH G leaves the telemetry column"
assert (190 + max(tele_h, therm_h)) * 0.85 <= 600 - 204 * 0.5, "columns reach the band"
PY

echo "edl_overlay_layout_contract_test: PASS (70 km entry rail, 5 km landing rail, disjoint telemetry/thermal/HIGH G layout)"
