#!/usr/bin/env bash
# Run a Flight 15 experiment campaign and keep its evidence.
# Usage: bash tools/flight15_campaign.sh <label> <cells> [indices] [profile] [edits] [trace]
#   cells   "day:seed:hz;..."  e.g. "14:17134060:60"
#   indices "0-99" or "0,7,44"            (default 0-99)
#   profile game | path/to.json             (default game)
#   edits   "Prop=v;A.B.C=v" reflection edits on the profile (ablations only)
#   trace   1 writes dense per-flight traces
# Output: ${FLIGHT15_RUNS:-$HOME/exosphere-runs/results}/<rev>+<label>-<utc>/ with flights.csv,
# events.csv, summary.txt, the working-tree diff and status. Requires a Release build.
set -u
cd "$(dirname "$0")/.."
out="${FLIGHT15_RUNS:-$HOME/exosphere-runs/results}/$(git rev-parse --short HEAD)+$1-$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "$out"
git diff > "$out/diff.patch"; git status --short > "$out/status"
sha256sum ExosphereSimulation.Tests/Fixtures/flight15_catch/*.json ExosphereSimulation.Tests/Fixtures/flight15_catch/*.envbin > "$out/inputs"
EXOSPHERE_F15_EXPERIMENT=1 EXOSPHERE_F15_OUT="$out" EXOSPHERE_F15_CELLS="$2" EXOSPHERE_F15_INDICES="${3:-0-99}" \
EXOSPHERE_F15_PROFILE="${4:-game}" EXOSPHERE_F15_EDIT="${5:-}" EXOSPHERE_F15_TRACE="${6:-0}" \
  dotnet test ExosphereSimulation.Tests -c Release --no-build --filter FullyQualifiedName~Flight15CampaignRunner > "$out/test.log" 2>&1
echo "$out"
python3 tools/flight15_campaign_report.py "$out"
