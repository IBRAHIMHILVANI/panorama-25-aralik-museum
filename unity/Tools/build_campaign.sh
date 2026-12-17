#!/bin/bash
set -euo pipefail
cd -- "$(dirname "$0")/.."
app="${GAZIANTEP_UNITY_EDITOR:-/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity}"
case "${1:-mac}" in
  generate) target=StandaloneOSX; method=Generate ;;
  mac) target=StandaloneOSX; method=BuildMac ;;
  ios) target=iOS; method=BuildIos ;;
  android) target=Android; method=BuildAndroid ;;
  check) target=StandaloneOSX; method=Verify ;;
  # The museum visit alone, no story (MuseumEdition): Builds/Tour/macOS/Antep Museum Tour.app
  tour) target=StandaloneOSX; method=BuildMacTour ;;
  *) echo 'Usage: build_campaign.sh [generate|mac|ios|android|check|tour]' >&2; exit 2 ;;
esac
python3 Tools/prepare_campaign.py
# Each exhibit surface's own picture, cut from the camera originals when those are on this machine.
python3 Tools/bake_exhibits.py --if-stale
# People for the cast, when their source files are on this machine; otherwise the mannequin stands in.
[ -f Tools/prepare_characters.py ] && python3 Tools/prepare_characters.py || true
mkdir -p Logs
log="$PWD/Logs/campaign-${1:-mac}.log"
# Generation renders each hall's reflections, so the editor needs a graphics device
# (no -nographics). unity_batch.sh also ends an editor that hangs after finishing.
if ! ANTEP_TARGET="$target" ANTEP_TIMEOUT="${ANTEP_TIMEOUT:-3000}" bash Tools/unity_batch.sh "campaign-${1:-mac}" "AntepMuseum.Editor.CampaignScenes.$method"; then
  grep -a -n 'error CS\|Exception:\|Build Failed' "$log" | tail -22 | cut -c1-220 >&2 || true
  tail -12 "$log" | cut -c1-210 >&2
  exit 1
fi
grep -a 'Museum campaign:\|Antep campaign\|CAMPAIGN VERIFIED' "$log" | tail -5
