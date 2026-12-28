#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SHADER="$ROOT/assets/shaders/space_sky.gdshader"
fail() { echo "space_sky_banding_contract_test: FAIL: $*" >&2; exit 1; }

[[ -f "$SHADER" ]] || fail "space sky shader missing"

# The visible artifact is produced by the cloud-shell view quadrature, not by the
# atmospheric colour gradient. Keep enough stratified samples to resolve tangent
# horizon crossings and retain stable (non-TIME) in-segment jitter.
rg -q '^const int CLOUD_VIEW_STEPS = 24;$' "$SHADER" \
  || fail "cloud view quadrature regressed below the validated 24-sample path"
rg -q '^const float CLOUD_VIEW_JITTER = 0\.40;$' "$SHADER" \
  || fail "stable cloud-segment jitter changed without revalidation"
rg -q 'float jitter = stable_jitter\(' "$SHADER" \
  || fail "cloud view integration lost deterministic sample jitter"
rg -q --fixed-strings 'clamp(0.5 + jitter * (local_interval ? 0.04 : CLOUD_VIEW_JITTER), 0.14, 0.86)' "$SHADER" \
  || fail "cloud jitter is not bounded inside each ray segment"
if rg -q 'CLOUD_VIEW_STEPS = (1[0-9]|2[0-3]);' "$SHADER"; then
  fail "cloud view quadrature is in the known banding-prone range"
fi

rg -q 'uniform float ground_fill_strength' "$SHADER" \
  || fail "sky ground fill is not altitude-gated during the globe handoff"
rg -q 'clamp\(ground_fill_strength, 0.0, 1.0\)' "$SHADER" \
  || fail "sky ground fill strength is not applied to the geometric ground"
rg -q 'air_column \+= density\.x \* step_length;' "$SHADER" \
  || fail "daylight dome does not measure the air ahead of the ray"
rg -q 'dome \*= hits_ground \? 1\.0 : air;' "$SHADER" \
  || fail "daylight dome does not thin out with the air above the observer"
rg -q 'stars \*= 1\.0 - sun_up \* air;' "$SHADER" \
  || fail "daylight pad/ascent does not occlude the starmap by optical column"
rg -q 'float preserve_integrated = max\(smoothstep\(0\.035, 0\.18, h\),' "$SHADER" \
  || fail "daylight floor does not restore integrated radiance over a finite limb interval"
rg -q 'vec3 daylight_floor = mix\(dome, max\(atmosphere, dome\), preserve_integrated\);' "$SHADER" \
  || fail "daylight floor does not start at the shared dome radiance on the limb"
rg -q 'hits_ground \? smoothstep\(-0\.045, 0\.050, dot\(view_dir, up\)\)' "$SHADER" \
  || fail "daylight dome is not gated away from opaque ground hits"
rg -q 'uniform sampler2D multiple_scattering_lut : filter_linear, repeat_disable;' "$SHADER" \
  || fail "multiple scattering at the ground is blended with the top of the air"
rg -q 'return color \+ min\(vec3\(0\.0015\), 2\.0 \* color\)' "$SHADER" \
  || fail "output dither adds light to a black sky"

echo "space_sky_banding_contract_test: PASS (stable cloud jitter: global 24 samples, bounded local quadrature)"
