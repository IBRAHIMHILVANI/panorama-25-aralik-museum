#!/bin/bash
# Type-checks every game and editor script with Unity's own C# compiler and the
# project's real references, WITHOUT opening the editor (no project lock needed).
#   bash Tools/typecheck.sh            all errors
#   bash Tools/typecheck.sh MuseumUI   only errors whose line mentions the filter
# Safe to run from several terminals at once; nothing inside the project is written.
set -uo pipefail
cd -- "$(dirname "$0")/.."
scripting="${GAZIANTEP_UNITY_APP:-/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app}/Contents/Resources/Scripting"
dotnet="$scripting/NetCoreRuntime/dotnet"; csc="$scripting/DotNetSdkRoslyn/csc.dll"
game=$(ls -t Library/Bee/artifacts/*E.dag/Assembly-CSharp.rsp 2>/dev/null | head -1)
if [ -z "$game" ] || [ ! -x "$dotnet" ]; then echo "typecheck: Unity compiler or Library/Bee response files not found." >&2; exit 2; fi
editor="$(dirname "$game")/Assembly-CSharp-Editor.rsp"
out=$(mktemp -d "${TMPDIR:-/tmp}/antep-typecheck.XXXXXX")
trap 'rm -rf "$out"' EXIT
options() { grep -v '\.cs"\{0,1\}$' "$1" | grep -v '^-out:\|^-refout:\|^-analyzer:\|^/additionalfile:\|^/debug\|Assembly-CSharp\.ref\.dll'; }

{ options "$game"; echo "-out:\"$out/Assembly-CSharp.dll\""
  find Assets -name '*.cs' -not -path '*/Editor/*' | sort | sed 's/.*/"&"/'; } > "$out/game.rsp"
"$dotnet" "$csc" "@$out/game.rsp" > "$out/game.log" 2>&1; game_status=$?

editor_status=0
if [ $game_status -eq 0 ]; then
  { options "$editor"; echo "-out:\"$out/Assembly-CSharp-Editor.dll\""; echo "-r:\"$out/Assembly-CSharp.dll\""
    find Assets -name '*.cs' -path '*/Editor/*' | sort | sed 's/.*/"&"/'; } > "$out/editor.rsp"
  "$dotnet" "$csc" "@$out/editor.rsp" > "$out/editor.log" 2>&1; editor_status=$?
else
  echo "(editor scripts not checked until the game scripts compile)" > "$out/editor.log"
fi

# The desktop player compiles without the editor and without mobile-only APIs:
# code that only builds inside the editor is caught here, not at build time.
player_status=0; : > "$out/player.log"
player=$(grep -l -- '-define:UNITY_STANDALONE_OSX' Library/Bee/artifacts/*P.dag/Assembly-CSharp.rsp 2>/dev/null | xargs ls -t 2>/dev/null | head -1)
if [ -n "$player" ]; then
  { options "$player"; echo "-out:\"$out/Assembly-CSharp-Player.dll\""
    find Assets -name '*.cs' -not -path '*/Editor/*' | sort | sed 's/.*/"&"/'; } > "$out/player.rsp"
  "$dotnet" "$csc" "@$out/player.rsp" > "$out/player.log" 2>&1; player_status=$?
fi

filter="${1:-}"
errors=$(cat "$out/game.log" "$out/editor.log" "$out/player.log" | grep -a "error CS" | sort -u)
if [ -n "$filter" ]; then shown=$(printf '%s\n' "$errors" | grep -a -- "$filter"); else shown="$errors"; fi
[ -n "$shown" ] && printf '%s\n' "$shown" | cut -c1-320
total=$(printf '%s' "$errors" | grep -c "error CS")
[ $game_status -ne 0 ] && echo "(editor scripts not checked until the game scripts compile)"
echo "typecheck: game=$([ $game_status -eq 0 ] && echo ok || echo FAILED) editor=$([ $game_status -eq 0 ] && { [ $editor_status -eq 0 ] && echo ok || echo FAILED; } || echo skipped) player=$([ -z "$player" ] && echo unchecked || { [ $player_status -eq 0 ] && echo ok || echo FAILED; }) errors=$total"
[ $game_status -eq 0 ] && [ $editor_status -eq 0 ] && [ $player_status -eq 0 ]
