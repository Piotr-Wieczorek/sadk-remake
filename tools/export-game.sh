#!/usr/bin/env bash
# Exports the game (src/Sadk.Game) with its mods and the mod SDK, on Linux, for Windows and/or Linux.
#
#   tools/export-game.sh <output folder> windows|linux [windows|linux]
#
# Into <output folder>/windows/ or /linux/: the executable, its .pck, the data_ folder with the game's assemblies (Roslyn
# among them, about 10.2 MB, which compiles source mods; docs/remake/mods.md §7.5),
# engine/ (the engine's own assets: shared shaders, skies, texts; the bottom layer of the file system),
# base/ (the data of the base game built into the engine, core.game and core.mainmenu: mod.xml, intents.xml, assets/;
# mounted above the installation, below every mod), mods/ (the mods of src/Mods, src/Sdk/README.md "Mods that already
# exist": the tools and the maintainer's ports built with the export, the gameplay mods and their two demonstrations of
# tests/TestMods as source mods, tools/source-mod.sh) and sdk/ (README.md, definitions.md, Mod.props, Godot's source
# generator, which the game also runs over source mods' client parts, the example mod; docs/remake/mods.md §7.1), then
# checks the SDK as an editor sees it (tools/check-sdk.sh).
# Nothing else in the output folder is touched, so a game folder's settings.xml stays (the mod profiles live in the user folder).
#
# The export runs from a scratch copy of the sources (no .godot, obj, bin, release folders; in ~/.cache, or $SCRATCH):
# the working tree is shared with Windows, which keeps its own build folders there. Needs the Godot 4.7.2 .NET editor ($GODOT) and its
# export templates.
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
godot=${GODOT:-$HOME/tools/godot-4.7.2/godot}
packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
generators=${GENERATORS:-$packages/godot.sourcegenerators/4.7.2/analyzers/dotnet/cs/Godot.SourceGenerators.dll}
out=${1:?usage: export-game.sh <output folder> windows|linux [windows|linux]}
shift
[ $# -gt 0 ] || { echo "name windows and/or linux" >&2; exit 2; }
# the mods shipped as sources, plain .cs files the game compiles when they load, to be read and changed ("for ease of use
# and for learning", the maintainer, 2026-10-28): the gameplay mods of src/Mods (the game's own build compiles them too,
# for runs from the repository; their built copies are replaced here) and the scripted demonstrations of them in tests/TestMods
source_mods="src/Mods/WarehouseBan src/Mods/AntiStall src/Mods/ScotsRoads src/Mods/Fleet src/Mods/Guild src/Mods/Heralds
  src/Mods/GarrisonSlots src/Mods/HighestFirst src/Mods/HumanWave src/Mods/Archery src/Mods/Alchemy src/Mods/Hill
  src/Mods/BalancePatch src/Mods/FirstPerson tests/TestMods/DemoMod tests/TestMods/CombatDemoMod"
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
    src/Sadk.Client src/Sadk.MainMenu src/Sadk.MapEditor src/Sadk.Game src/Base src/Mods src/Sdk) \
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
  # the game's files and mods are replaced; settings.xml, profiles/ and mods the player added stay
  rm -rf "$target/$exe" "$target/${exe%.*}.pck" "$target"/data_Sadk.Game_* "$target/sdk" "$target/engine" "$target/base"
  for mod in "$game"/mods/*/; do rm -rf "$target/mods/$(basename "$mod")"; done
  # the base game was a pair of mods before it moved into the engine (2026-10-22), refined a shipped mod until its fixes
  # became core.game's (0.3), and the map viewer a tool until the map editor took its layers over (0.3): an older export's
  # copies go (an old tools.mapviewer kept running from an export updated in place: the maintainer's tester, 2026-12-11)
  rm -rf "$target/mods/core.game" "$target/mods/core.mainmenu" "$target/mods/core.mapeditor" "$target/mods/refined" \
    "$target/mods/tools.mapviewer"
  cp -r "$stage"/* "$target/"
  cp -r "$game/engine" "$target/"
  rm -f "$target/engine/.gdignore"   # only the editor's project needs it
  cp -r "$game/base" "$target/"
  rm -f "$target/base/.gdignore"
  mkdir -p "$target/mods" "$target/sdk/analyzers"
  for mod in "$game"/mods/*/; do cp -r "$mod" "$target/mods/"; done
  # the source mods (above; tools/source-mod.sh replaces a built copy of the same id)
  for mod in $source_mods; do "$repo/tools/source-mod.sh" "$repo/$mod" "$target/mods" > /dev/null; done
  # every assembly a shipped mod's mod.xml names (<Simulation>, <Client>) is there: a mod without its code does not load
  # ("cannot load its code: bin/<Mod>.dll not found in the mod", the maintainer's tester, 2026-12-11)
  missing=0
  for mod in "$game"/mods/*/; do
    id=$(basename "$mod")
    for dll in $(sed -n 's:.*<\(Simulation\|Client\)>\([^<]*\)</\(Simulation\|Client\)>.*:\2:p' "$target/mods/$id/mod.xml"); do
      [ -f "$target/mods/$id/$dll" ] || { echo "$platform: mods/$id/$dll is missing" >&2; missing=1; }
    done
  done
  [ "$missing" = 0 ] || exit 1
  cp "$repo/src/Sdk/Mod.props" "$repo/src/Sdk/README.md" "$repo/src/Sdk/definitions.md" "$target/sdk/"
  cp -r "$repo/src/Sdk/example" "$target/sdk/"
  rm -rf "$target/sdk/example/bin" "$target/sdk/example/obj"
  cp "$generators" "$target/sdk/analyzers/"
  # the documentation of the packages the SDK references from data_ (Godot, Harmony), next to their dlls, so a mod
  # author's editor describes their API too; our own assemblies' files come with the export
  data=$(ls -d "$target"/data_Sadk.Game_*)
  cp "$packages/godotsharp/4.7.2/lib/net8.0/GodotSharp.xml" "$data/"
  for lib in "$packages"/harmonyx/2.16.1/lib/*/; do
    if cmp -s "$lib/0Harmony.dll" "$data/0Harmony.dll" && [ -f "$lib/0Harmony.xml" ]; then cp "$lib/0Harmony.xml" "$data/"; fi
  done
  # the SDK as a mod author's editor sees it (tools/check-sdk.sh); SKIP_SDK_CHECK=1 leaves it out
  checked="sdk not checked"
  # (its own scratch folder inside the export's: both scripts honour SCRATCH, and the check removes its folder when done)
  if [ "${SKIP_SDK_CHECK:-0}" != 1 ]; then SCRATCH="$scratch/sdk-check" "$repo/tools/check-sdk.sh" "$target" > "$scratch/sdk-check-$platform.log" 2>&1 \
    || { cat "$scratch/sdk-check-$platform.log" >&2; echo "$platform: the SDK check failed" >&2; exit 1; }; checked="sdk checked"; fi
  echo "$platform: $target ($checked)"
done
