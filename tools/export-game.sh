#!/usr/bin/env bash
# Exports the game (src/Sadk.Game) with its mods and the mod SDK, on Linux, for Windows and/or Linux.
#
#   tools/export-game.sh <output folder> windows|linux [windows|linux]
#
# Into <output folder>/windows/ or /linux/: what Godot's export makes, the executable, its .pck, the data_ folder with the
# game's assemblies (Roslyn among them, about 10.2 MB, which compiles source mods; docs/remake/mods.md §7.5), and what the
# game project's export plugin puts beside them on every export, from this script or from the editor's Export dialog
# (src/Sadk.Game/addons/sadk_export, GameFolders): engine/, base/, mods/ (built and source mods) and sdk/; then checks the
# SDK as an editor sees it (tools/check-sdk.sh).
# Nothing else in the output folder is touched, so a game folder's settings.xml stays (the mod profiles live in the user folder).
#
# The export runs from a scratch copy of the sources (no .godot, obj, bin, release folders; in ~/.cache, or $SCRATCH):
# the working tree is shared with Windows, which keeps its own build folders there. Needs the Godot 4.7.2 .NET editor ($GODOT) and its
# export templates.
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
godot=${GODOT:-$HOME/tools/godot-4.7.2/godot}
out=${1:?usage: export-game.sh <output folder> windows|linux [windows|linux]}
shift
[ $# -gt 0 ] || { echo "name windows and/or linux" >&2; exit 2; }
mkdir -p "$out"
out=$(cd "$out" && pwd)

# the scratch copy outside the output (which may be a shared folder) and outside /tmp (the build is large)
scratch=${SCRATCH:-${XDG_CACHE_HOME:-$HOME/.cache}/sadk-remake/export-scratch}
rm -rf "$scratch"
mkdir -p "$scratch"
trap 'rm -rf "$scratch"' EXIT
cp "$repo/Directory.Build.props" "$scratch/"
(cd "$repo" && tar -c --exclude=.godot --exclude=obj --exclude=bin --exclude=release --exclude=release-linux \
    --exclude=src/Sadk.Game/mods --exclude=src/Sadk.Game/engine --exclude=src/Sadk.Game/base --exclude=src/Sadk.Game/profiles --exclude=src/Sadk.Game/sdk \
    --exclude=settings.xml \
    src/Sadk.Formats src/Sadk.Lua src/Sadk.Net src/Sadk.Engine src/Sadk.Session src/Sadk.Simulation src/Sadk.Convert src/Sadk.Presentation \
    src/Sadk.Client src/Sadk.MainMenu src/Sadk.MapEditor src/Sadk.Game src/Base src/Mods src/Sdk \
    tests/TestMods/DemoMod tests/TestMods/CombatDemoMod) \
  | tar -x -C "$scratch"
game="$scratch/src/Sadk.Game"
# the first editor run imports the project and builds the C# solution (the mods come with it)
"$godot" --headless --editor --path "$game" --quit > "$scratch/editor.log" 2>&1

for platform in "$@"; do
  case "$platform" in
    windows) preset="Windows Desktop (Release)"; exe="SAdK Remake.exe" ;;
    linux)   preset="Linux (Release)";           exe="SAdK_Remake.x86_64" ;;
    *) echo "unknown platform $platform" >&2; exit 2 ;;
  esac
  target="$out/$platform"
  mkdir -p "$target"
  stage="$scratch/stage-$platform"
  mkdir -p "$stage"
  "$godot" --headless --path "$game" --export-release "$preset" "$stage/$exe" > "$scratch/export-$platform.log" 2>&1 \
    || { cat "$scratch/export-$platform.log" >&2; exit 1; }
  # the export plugin's problems (a mod without its code, a missing folder) end the export
  if grep -q "ERROR: export: " "$scratch/export-$platform.log"; then grep "export: " "$scratch/export-$platform.log" >&2; exit 1; fi
  # the game's files and mods are replaced; settings.xml, profiles/ and mods the player added stay (GameFolders.RetiredMods: mods an
  # older export shipped that are gone or part of the engine now)
  rm -rf "$target/$exe" "$target/${exe%.*}.pck" "$target"/data_Sadk.Game_* "$target/sdk" "$target/engine" "$target/base"
  for mod in "$stage"/mods/*/ core.game core.mainmenu core.mapeditor refined tools.mapviewer; do rm -rf "$target/mods/$(basename "$mod")"; done
  cp -r "$stage"/* "$target/"
  # the SDK as a mod author's editor sees it (tools/check-sdk.sh); SKIP_SDK_CHECK=1 leaves it out
  checked="sdk not checked"
  # (its own scratch folder inside the export's: both scripts honour SCRATCH, and the check removes its folder when done)
  if [ "${SKIP_SDK_CHECK:-0}" != 1 ]; then SCRATCH="$scratch/sdk-check" "$repo/tools/check-sdk.sh" "$target" > "$scratch/sdk-check-$platform.log" 2>&1 \
    || { cat "$scratch/sdk-check-$platform.log" >&2; echo "$platform: the SDK check failed" >&2; exit 1; }; checked="sdk checked"; fi
  echo "$platform: $target ($checked)"
done
