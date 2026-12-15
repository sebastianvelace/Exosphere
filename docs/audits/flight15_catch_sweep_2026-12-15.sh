#!/bin/bash
# usage: sw.sh NAME [VAR=VALUE ...]  (runs the SweepTmp8 harness, prints NAME + result lines)
S=${SWEEP_DIR:-/tmp/flight15_sweep}; mkdir -p "$S"
name=$1; shift
for kv in "$@"; do export "$kv"; done
export SW_OUT="$S/sw_$name.txt"
cd "$(git rev-parse --show-toplevel)"
dotnet test ExosphereSimulation.Tests/ExosphereSimulation.Tests.csproj -c Release --nologo --no-build \
  --filter "FullyQualifiedName~SweepTmp8" > "$S/sw_$name.log" 2>&1
if [ -f "$SW_OUT" ]; then while read -r l; do echo "$name  $l"; done < "$SW_OUT"; else echo "$name FAILED"; fi
