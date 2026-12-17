#!/bin/bash
# Runs one editor method headlessly WITH a graphics device (cameras can render).
#   bash Tools/unity_batch.sh <log-name> <Namespace.Class.Method> [extra unity args...]
# The editor sometimes hangs in its AppKit shutdown after "Batchmode quit
# successfully invoked"; the work is complete at that point, so it is ended.
set -uo pipefail
cd -- "$(dirname "$0")/.."
app="${GAZIANTEP_UNITY_EDITOR:-/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity}"
name="$1"; method="$2"; shift 2
mkdir -p Logs
log="$PWD/Logs/$name.log"
: > "$log"
if pgrep -f "Unity.app/Contents/MacOS/Unity .*-projectPath $PWD" >/dev/null; then
  echo "Another editor already holds this project." >&2; exit 3
fi
"$app" -batchmode -quit -projectPath "$PWD" -buildTarget "${ANTEP_TARGET:-StandaloneOSX}" -executeMethod "$method" -logFile "$log" "$@" &
pid=$!
limit="${ANTEP_TIMEOUT:-1500}"; waited=0; quit_seen=0
while kill -0 "$pid" 2>/dev/null; do
  sleep 2; waited=$((waited+2))
  if grep -a -q "Batchmode quit successfully invoked\|Exiting batchmode\|Aborting batchmode" "$log" 2>/dev/null; then
    quit_seen=$((quit_seen+2))
    if [ "$quit_seen" -ge 24 ]; then kill -9 "$pid" 2>/dev/null; break; fi
  fi
  if [ "$waited" -ge "$limit" ]; then echo "Timed out after ${limit}s" >&2; kill -9 "$pid" 2>/dev/null; break; fi
done
wait "$pid" 2>/dev/null
rm -f Temp/UnityLockfile
status=0
if grep -a -q "error CS[0-9]\|Scripts have compiler errors\|Aborting batchmode\|executeMethod.*threw exception\|Exception: " "$log"; then status=1; fi
grep -a -n "error CS[0-9]" "$log" | sort -u -t: -k2 | head -30 | cut -c1-260
grep -a -n "Exception: \|Aborting batchmode" "$log" | head -8 | cut -c1-300
echo "unity_batch: $method status=$status seconds=$waited"
exit $status
