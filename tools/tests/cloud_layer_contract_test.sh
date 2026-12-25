#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "cloud_layer_contract_test: FAIL: $*" >&2; exit 1; }
has() { rg -qF -- "$1" "$2" || fail "$3"; }

layer="$ROOT/assets/shaders/cloud_layer.gdshader"
transport="$ROOT/assets/shaders/cloud_surface.gdshaderinc"
globe="$ROOT/assets/shaders/earth_surface.gdshader"
ground="$ROOT/assets/shaders/earth_ground.gdshader"
sky="$ROOT/assets/shaders/space_sky.gdshader"
node="$ROOT/scripts/CloudLayer.cs"
patch="$ROOT/scripts/EarthGroundController.cs"

# One integral, shared by both surfaces and identical to the one they fall back to.
has 'surface_cloud_layer(ray, distance_m, normalize(sun_dir),' "$layer" "the layer must use the shared cloud transport"
has 'uniform bool cloud_layer_enabled = false;' "$transport" "materials without a layer must integrate their own clouds"
has 'else clouds = surface_cloud_layer(ray, distance_m' "$transport" "the in-material integral must stay available"
has 'textureLod(cloud_layer_tex, screen_uv, 0.0)' "$transport" "the layer must be read without implicit derivatives"
has 'cloud_amount, SCREEN_UV)' "$globe" "the globe does not read the cloud layer"
has 'solar_visibility, 1.0, SCREEN_UV)' "$ground" "the local ground does not read the cloud layer"
has 'GetCurrentRenderingMethod() != "gl_compatibility"' "$node" "Compatibility must keep the in-material integral"
has 'UseHdr2D = true' "$node" "the layer must hold linear HDR radiance"
has 'ProcessPriority = 40;' "$node" "the layer must bind after the camera, floating origin and Sun"
has '_active && _drawn' "$node" "consumers must not read the layer before it holds an image"

# The globe may only skip work the opaque local ground hides.
has 'uniform float ground_cover_radius_m = 0.0;' "$globe" "the globe must default to drawing everything"
has 'covered ? 1.01 : 1.0' "$globe" "covered globe pixels must stay behind the local ground"
has 'HideGlobe(fade >= 1f' "$patch" "the globe may only be skipped under a fully opaque patch"
hidden="$(rg -c 'LocalPatchOpacity = 0f;' "$patch")"
uncovered="$(rg -c '^\s+HideGlobe\(0f\);' "$patch")"
[[ "$hidden" == "$uncovered" ]] || fail "every path that hides the patch must uncover the globe ($hidden != $uncovered)"

has 'cloud_enabled && !behind_globe &&' "$sky" "the sky must not integrate clouds behind the opaque globe"

echo "cloud_layer_contract_test: PASS (one shared cloud integral, fail-safe fallback, only hidden globe work skipped)"
