#!/usr/bin/env bash
# Runs the same load against the legacy and the modern statement service.
# Usage: ./run-benchmark.sh            (defaults: 64 concurrent clients, 20 s each, 20 ms billing latency)
#        CONCURRENCY=128 DURATION=30 LATENCY_MS=20 ./run-benchmark.sh
set -euo pipefail

CONCURRENCY="${CONCURRENCY:-64}"
DURATION="${DURATION:-20}"
LATENCY_MS="${LATENCY_MS:-20}"

if [ -z "${SKIP_BUILD:-}" ]; then
  dotnet build tools/Statements.LoadTest -c Release --nologo -v q
fi
TOOL="dotnet tools/Statements.LoadTest/bin/Release/net8.0/Statements.LoadTest.dll"

$TOOL billing --latency-ms "$LATENCY_MS" &
BILLING=$!
SERVICE=""
trap 'kill $BILLING $SERVICE 2>/dev/null || true' EXIT
sleep 3

for impl in legacy modern; do
  $TOOL service --impl "$impl" &
  SERVICE=$!
  sleep 3
  echo
  echo "=== $impl ==="
  $TOOL load --concurrency "$CONCURRENCY" --seconds "$DURATION"
  kill "$SERVICE"
  wait "$SERVICE" 2>/dev/null || true
  SERVICE=""
  sleep 2
done
