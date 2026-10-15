#!/usr/bin/env bash
# Exports the game (src/Sadk.Game) with its mods and the mod SDK, on Linux, for Windows and/or Linux.
#
#   tools/export-game.sh <output folder> windows|linux [windows|linux]
#
# Into <output folder>/windows/ or /linux/: the executable, its .pck, the data_ folder with the game's assemblies,
# engine/ (the engine's own assets: shared shaders, skies, texts; the bottom layer of the file system),
# mods/ (core.game, core.mainmenu, tools.assetbrowser, built with the export) and sdk/ (README.md, Mod.props, Redot's source
# generator, the example mod; docs/remake/mods.md §7.1), then checks the SDK as an editor sees it (tools/check-sdk.sh).
# Nothing else in the output folder is touched, so a game folder's settings.xml and profiles/ stay.
#
# The export runs from a scratch copy of the sources (no .godot, obj, bin, release folders; in ~/.cache, or $SCRATCH):
# the working tree is shared with Windows, which keeps its own build folders there. Needs the Redot 26.2 .NET editor ($REDOT) and its
# export templates.
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
redot=${REDOT:-$HOME/tools/redot-26.2/redot.linuxbsd.editor.x86_64.mono}
packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
generators=${GENERATORS:-$packages/redot.sourcegenerators/26.2.0/analyzers/dotnet/cs/Redot.SourceGenerators.dll}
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
    --exclude=src/Sadk.Game/mods --exclude=src/Sadk.Game/engine --exclude=src/Sadk.Game/profiles --exclude=settings.xml \
    src/Sadk.Formats src/Sadk.Lua src/Sadk.Engine src/Sadk.Convert src/Sadk.Presentation src/Sadk.Game src/Mods src/Sdk) \
  | tar -x -C "$scratch"
game="$scratch/src/Sadk.Game"
# the first editor run imports the project and builds the C# solution (the mods come with it)
"$redot" --headless --editor --path "$game" --quit > "$scratch/editor.log" 2>&1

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
  "$redot" --headless --path "$game" --export-release "$preset" "$stage/$exe" > "$scratch/export-$platform.log" 2>&1 \
    || { cat "$scratch/export-$platform.log" >&2; exit 1; }
  # the game's files and mods are replaced; settings.xml, profiles/ and mods the player added stay
  rm -rf "$target/$exe" "$target/${exe%.*}.pck" "$target"/data_Sadk.Game_* "$target/sdk" "$target/engine"
  for mod in "$game"/mods/*/; do rm -rf "$target/mods/$(basename "$mod")"; done
  cp -r "$stage"/* "$target/"
  cp -r "$game/engine" "$target/"
  rm -f "$target/engine/.gdignore"   # only the editor's project needs it
  mkdir -p "$target/mods" "$target/sdk/analyzers"
  for mod in "$game"/mods/*/; do cp -r "$mod" "$target/mods/"; done
  cp "$repo/src/Sdk/Mod.props" "$repo/src/Sdk/README.md" "$target/sdk/"
  cp -r "$repo/src/Sdk/example" "$target/sdk/"
  rm -rf "$target/sdk/example/bin" "$target/sdk/example/obj"
  cp "$generators" "$target/sdk/analyzers/"
  # the documentation of the packages the SDK references from data_ (Godot, Harmony), next to their dlls, so a mod
  # author's editor describes their API too; our own assemblies' files come with the export
  data=$(ls -d "$target"/data_Sadk.Game_*)
  cp "$packages/redotsharp/26.2.0/lib/net8.0/RedotSharp.xml" "$data/"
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
