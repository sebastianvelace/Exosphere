#!/usr/bin/env bash
# The globes are drawn from two halves that must agree: FloatingOrigin turns the mesh by a proper
# rotation whose z axis is 90 W, and planet_body.gdshader reads east longitude towards -z. Change
# one alone and every planet is a mirror image again.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "planet_globe_orientation_contract_test: FAIL: $*" >&2; exit 1; }

origin="$ROOT/scripts/FloatingOrigin.cs"
shader="$ROOT/assets/shaders/planet_body.gdshader"

grep -qF 'body.GetRotatingBasis(out var primeMeridian, out var ninetyEast, out var north);' "$origin" \
  || fail "the texture axes do not come from the simulation's rotating frame"
grep -qF 'new Basis(texture.X, texture.Y, -texture.Z)' "$origin" \
  || fail "the globe mesh is not turned by the proper rotation (lon 0, north, 90 W)"
grep -qF 'float lon = atan(-p.z, p.x);' "$shader" \
  || fail "planet_body.gdshader does not read longitude in the mesh's axes"
if grep -q 'GetRotationQuaternion' "$origin"; then
  fail "a quaternion taken from the reflected texture basis flips the globe"
fi

echo "planet_globe_orientation_contract_test: PASS"
