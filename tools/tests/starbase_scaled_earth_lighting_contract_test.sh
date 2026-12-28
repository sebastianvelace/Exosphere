#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "starbase_scaled_earth_lighting_contract_test: FAIL: $*" >&2; exit 1; }
has() { rg -qF -- "$1" "$2" || fail "$3"; }
has_not() { rg -qF -- "$1" "$2" && fail "$3" || true; }

shader="$ROOT/assets/shaders/earth_surface.gdshader"
materials="$ROOT/scripts/PlanetMaterials.cs"
sun="$ROOT/scripts/SunController.cs"
[[ -f "$shader" ]] || fail "scaled Earth shader is missing"
[[ -f "$materials" ]] || fail "planet material factory is missing"
[[ -f "$sun" ]] || fail "sun controller is missing"

# World-space lighting: N is the rotated sphere normal, L is the visual sun
# (including the 28° pad override). Remapping L through PlanetOrientation⁻¹
# while N stayed local, or crossing local N with world V, produced either
# city-light night or a black ALPHA disc. Keep the frames matched.
has 'vec3 N = normalize(physical_point);' "$shader" \
  "scaled Earth lighting normal is not world-space"
has 'vec3 L = normalize(sun_dir);' "$shader" \
  "scaled Earth sun is not used in world space"
has 'vec3 V = -world_ray;' "$shader" \
  "scaled Earth coverage is not the geometric camera silhouette"
has_not 'ToEarthSurfaceSunDirection' "$sun" \
  "Earth sun_dir is still remapped into a second texture-local frame"
has_not 'view_dir_local' "$shader" \
  "scaled Earth still has a constant coverage axis"
has '!IsInstanceValid(_earthMat)' "$sun" \
  "Earth material is not re-found after the first visual tick"
has '_earthMat?.SetShaderParameter("sun_dir", sunDir);' "$sun" \
  "Earth sun_dir is not the visual world-space sun"
has 'solar_visibility' "$shader" \
  "scaled Earth solar visibility gate is missing"
has_not 'night_floor' "$shader" \
  "unlit scaled Earth keeps a floor of its colour"
has 'day_gain * night_share(N)' "$shader" \
  "scaled Earth has no moonlight"
has 'NightLight.Bind(mat, "night_lights")' "$materials" \
  "scaled Earth does not take its city light and moonlight from NightLight"
has 'uniform float ocean_sky_fill_strength' "$shader" \
  "scaled Earth ocean sky fill is not explicitly bounded"
has 'vec3 rayleigh_sky = vec3(1.0) - exp(-vertical_optical_depth * 5.0);' "$shader" \
  "scaled Earth ocean sky fill is not derived from optical depth"
has '* water * day * solar_visibility' "$shader" \
  "scaled Earth ocean sky fill is not gated by surface and solar state"
has '#include "res://assets/shaders/surface_atmosphere.gdshaderinc"' "$shader" \
  "scaled Earth must use finite camera-to-surface transport"
has 'surface_weather_radiance(lit, world_ray, distance_m' "$shader" \
  "scaled Earth must integrate the actual geographic ray segment"
has 'surface_aerial_radiance(ground, ray, distance_m' "$ROOT/assets/shaders/cloud_surface.gdshaderinc" \
  "cloud composition must preserve finite camera-to-ground transport"
has 'physical_camera_altitude_m' "$ROOT/scripts/FloatingOrigin.cs" \
  "scaled Earth must read camera altitude instead of vessel altitude"
has 'float water_fresnel = 0.0204 + 0.9796 * pow(1.0 - view_cosine, 5.0);' "$shader" \
  "scaled Earth ocean is missing air-water Fresnel reflection"
has 'vec3 ocean_sun_reflection = vec3(water_fresnel * sun_glint)' "$shader" \
  "scaled Earth ocean sun reflection is not bounded"
has 'uniform sampler2D relief_tex' "$shader" \
  "scaled Earth has no global relief texture"
has 'textureLod(relief_tex' "$shader" \
  "scaled Earth relief is not sampled at a stable mip level"
has 'surface_distance_m(world_ray)' "$shader" \
  "scaled Earth geographic silhouette must use the analytic camera ray"
has 'float east_slope' "$shader" \
  "scaled Earth relief does not derive an east terrain slope"
has 'float north_slope' "$shader" \
  "scaled Earth relief does not derive a north terrain slope"
has 'SetShaderParameter("relief_enabled"' "$materials" \
  "Earth material does not configure the global relief texture"
has 'earth_etopo2022_4k_height.png' "$materials" \
  "Earth material does not bind the derived ETOPO texture"
has 'reliefTexture != null ? 1.0f : 0.0f' "$materials" \
  "Earth relief does not fail closed when its asset is unavailable"
has 'PERF_EARTH_RELIEF source=ETOPO2022' "$materials" \
  "Earth relief runtime telemetry is missing"

if [[ $# -eq 0 ]]; then
  echo "starbase_scaled_earth_lighting_contract_test: PASS (world-space solar lighting is bounded)"
  exit 0
fi
[[ $# -eq 3 ]] || fail "usage is [OUT_DIR LOG BASELINE_LOG] or no arguments"
out_dir="$1"
log="$2"
baseline="$3"
[[ -d "$out_dir" ]] || fail "capture directory is missing: $out_dir"
[[ -f "$log" ]] || fail "post-change telemetry log is missing: $log"
[[ -f "$baseline" ]] || fail "baseline telemetry log is missing: $baseline"

for km in 20 40; do
  slug="starbase_far_${km}km"
  image="$out_dir/exo_play_${slug}.png"
  [[ -s "$image" ]] || fail "missing scaled-Earth capture: $image"
  rg -q "^CAPTURE ${slug} " "$log" \
    || fail "post-change capture telemetry is missing: ${slug}"
  rg -q "^VISUAL_COMPOSITOR slug=${slug} .*earthGlobeAlpha=1[.]000 groundVisible=False" "$log" \
    || fail "${slug} does not prove scaled-Earth ownership"
done

read_metric() {
  local file="$1" slug="$2" key="$3"
  awk -v slug="$slug" -v key="$key" '
    $1 == "IMAGE" && $2 == ("slug=" slug) {
      for (i = 1; i <= NF; i++) {
        if ($i ~ ("^" key "=")) {
          split($i, p, "="); value = p[2] + 0
        }
      }
      found = 1
    }
    END { if (!found) exit 2; print value }
  ' "$file"
}

for km in 20 40; do
  slug="starbase_far_${km}km"
  after="$(read_metric "$log" "$slug" lowerMean)" \
    || fail "post-change lowerMean is missing: ${slug}"
  clipped="$(read_metric "$log" "$slug" surfaceWhiteClipFrac)" \
    || fail "post-change clipping metric is missing: ${slug}"
  awk -v after="$after" -v clipped="$clipped" '
    BEGIN {
      # Opaque dayside ocean/land must be brighter than city-light night (~0.07)
      # without blooming the surface.
      exit !(after >= 0.09 && clipped <= 0.02)
    }
  ' || fail "${slug} did not prove opaque dayside radiance without clipping"
done

echo "starbase_scaled_earth_lighting_contract_test: PASS (20–40 km opaque dayside)"
