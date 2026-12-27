#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
AUDIO="$ROOT_DIR/scripts/AudioManager.cs"
LEVELS="$ROOT_DIR/scripts/AudioManager.Levels.cs"
EVENTS="$ROOT_DIR/scripts/AudioManager.Events.cs"

fail() {
  echo "audio_manager_performance_contract_test: FAIL: $*" >&2
  exit 1
}

[[ -f "$AUDIO" ]] || fail "missing AudioManager.cs"
[[ -f "$LEVELS" ]] || fail "missing AudioManager.Levels.cs"
[[ -f "$EVENTS" ]] || fail "missing AudioManager.Events.cs"

# Audio generation remains continuous, but physics-facing level inputs are a presentation
# sample and must not be recomputed once per rendered frame.
rg -q --fixed-strings 'PhysicsSamplePeriodSeconds = 1.0 / 20.0' "$LEVELS" \
  || fail "audio physics sample cadence missing"
rg -q --fixed-strings '_physicsSampleTimer' "$AUDIO" \
  || fail "audio sample timer missing"
rg -q --fixed-strings 'SampleAudioLevels(vessel, universe);' "$AUDIO" \
  || fail "audio sampled-state path missing"
rg -q --fixed-strings 'ReferenceEquals(vessel, _sampledVessel)' "$AUDIO" \
  || fail "audio vessel transition refresh missing"
rg -q --fixed-strings 'ReferenceEquals(universe, _sampledUniverse)' "$AUDIO" \
  || fail "audio universe transition refresh missing"

# Keep synthesis on the audio-buffer path and preserve the physical mappings that align
# sound with visuals and the simulation.
rg -q --fixed-strings 'FillEngineSl();' "$AUDIO" \
  || fail "sea-level engine generator was removed"
rg -q --fixed-strings 'FillEngineVac();' "$AUDIO" \
  || fail "vacuum engine generator was removed"
rg -q --fixed-strings 'FillAero();' "$AUDIO" \
  || fail "aero generator was removed"
rg -q --fixed-strings 'double flux = vessel.ComputeStagnationHeatFlux(rho, surfVel);' "$LEVELS" \
  || fail "audio heat-flux source was removed"
rg -q --fixed-strings 'VehicleVisualPhysics.IsVisibleReentryHeating(radialSpeed, flux)' "$LEVELS" \
  || fail "audio re-entry gate was removed"
rg -q --fixed-strings 'double q        = vessel.GetDynamicPressure(body);' "$LEVELS" \
  || fail "audio dynamic-pressure source was removed"
rg -q --fixed-strings 'double radialSpeed = surfVel.Dot(' "$LEVELS" \
  || fail "audio surface-velocity sample is not reused"
rg -q --fixed-strings 'Glide(_engineLevel,    _sampled.Gain(_sampled.Engine)' "$AUDIO" \
  || fail "audio per-frame level smoothing missing"

# Loudness comes from the delivered thrust of the burning engines and the distance to the camera.
rg -q --fixed-strings 'EngineExhaust.Sample(vessel.Parts' "$LEVELS" \
  || fail "engine level does not read the burning engines"
rg -q --fixed-strings 'plume.HeardAt(earFixed' "$LEVELS" \
  || fail "engine level ignores the path to the listener"
rg -q --fixed-strings '_flown.TryHear(universe.CurrentTime, earFixed' "$LEVELS" \
  || fail "the ground camera hears the vehicle without delay"

# A fill is computed in one buffer: a call into the engine per sample costs more than the sample.
! rg -q 'PushFrame|RandfRange' "$AUDIO" "$EVENTS" \
  || fail "a voice is filled sample by sample through the engine"
rg -q --fixed-strings '_roarSynth.Fill(' "$AUDIO" \
  || fail "the roar does not come from RocketNoiseSynth"

# A generator player created quiet and never raised is a silent game: the synthesis carries the level.
while read -r db; do
  awk -v db="$db" 'BEGIN { exit !(db >= -20) }' \
    || rg -q '\.VolumeDb\s*=' "$AUDIO" \
    || fail "audio player created at ${db} dB and never raised"
done < <(rg -o 'VolumeDb\s*=\s*(-?[0-9.]+)f?,' -r '$1' "$AUDIO")
rg -q --fixed-strings 'AudioEffectHardLimiter' "$AUDIO" \
  || fail "SFX limiter missing"

echo "audio_manager_performance_contract_test: PASS (physics sample=20Hz, generators continuous, mappings preserved)"
