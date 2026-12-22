#!/usr/bin/env bash
# Exports the game (src/Sadk.Game) with its mods and the mod SDK, on Linux, for Windows, Linux and/or macOS.
#
#   tools/export-game.sh <output folder> windows|linux|macos [windows|linux|macos ...]
#
# Into <output folder>/windows/, /linux/ or /macos/: what Godot's export makes, the executable, its .pck, the data_ folder with the
# game's assemblies (Roslyn among them, about 10.2 MB, which compiles source mods; docs/remake/mods.md §7.5), and what the
# game project's export plugin puts beside them on every export, from this script or from the editor's Export dialog
# (src/Sadk.Game/addons/sadk_export, GameFolders): engine/, base/, mods/ (built and source mods), sdk/, LICENSE.txt and
# licenses/ (and on macOS READ ME FIRST - macOS.txt); then checks the SDK as an editor sees it (tools/check-sdk.sh). On macOS
# the executable, its .pck and the data_ folders (one per architecture: the app is universal) are the app bundle
# SAdK Remake.app, which this script signs ad hoc with rcodesign, and the game folders lie beside it as on the other systems
# (Boot.GameFolder); its SDK is checked only on a Mac (Mod.props finds the assemblies inside the bundle there).
# Nothing else in the output folder is touched, so a game folder's settings.xml stays (the mod profiles live in the user folder).
#
# The export runs from a scratch copy of the files git tracks, with their uncommitted changes (in ~/.cache, or $SCRATCH), so an
# export made here holds what the release workflow makes of a clean checkout: nothing git ignores is in it. Needs the Godot 4.7.2 .NET editor ($GODOT) and its
# export templates, and for macOS rcodesign (apple-codesign 0.29, github.com/indygreg/apple-platform-rs: $RCODESIGN, on the PATH
# or ~/tools/rcodesign/rcodesign).
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
godot=${GODOT:-$HOME/tools/godot-4.7.2/godot}
out=${1:?usage: export-game.sh <output folder> windows|linux|macos [windows|linux|macos ...]}
shift
[ $# -gt 0 ] || { echo "name windows, linux and/or macos" >&2; exit 2; }
mkdir -p "$out"
out=$(cd "$out" && pwd)
rcodesign=${RCODESIGN:-$(command -v rcodesign || echo "$HOME/tools/rcodesign/rcodesign")}
case " $* " in
  *" macos "*) [ -x "$rcodesign" ] || { echo "macos needs rcodesign (apple-codesign 0.29, github.com/indygreg/apple-platform-rs): \$RCODESIGN, on the PATH or ~/tools/rcodesign/rcodesign" >&2; exit 2; } ;;
esac

# the scratch copy outside the output (which may be a shared folder) and outside /tmp (the build is large)
scratch=${SCRATCH:-${XDG_CACHE_HOME:-$HOME/.cache}/sadk-remake/export-scratch}
rm -rf "$scratch"
mkdir -p "$scratch"
trap 'rm -rf "$scratch"' EXIT
cp "$repo/Directory.Build.props" "$repo/LICENSE" "$repo/THIRD-PARTY-NOTICES.md" "$scratch/"
# the files git tracks, as they are in the working tree: what the release workflow has from its clean checkout. A file git
# ignores (the handbook's pictures, which show the original's art; a development run's settings.xml, mods/, base/) stays out,
# and a new file that is not added yet is named, since the export is made without it
sources=(src/Sadk.Formats src/Sadk.Lua src/Sadk.Net src/Sadk.ReadModel.Generator src/Sadk.Slots.Generator src/Sadk.Analyzers src/Sadk.Engine
  src/Sadk.Session src/Sadk.Simulation src/Sadk.Convert src/Sadk.Presentation src/Sadk.Client src/Sadk.MainMenu src/Sadk.MapEditor src/Sadk.Game
  src/Base src/Mods src/Sdk tests/TestMods/DemoMod tests/TestMods/CombatDemoMod)
git -C "$repo" rev-parse --git-dir > /dev/null || { echo "the export takes the files git tracks: $repo is no git checkout" >&2; exit 2; }
untracked=$(git -C "$repo" ls-files --others --exclude-standard -- "${sources[@]}")
[ -z "$untracked" ] || printf 'not in the export, since git does not track it (git add it first):\n%s\n' "$untracked" >&2
(cd "$repo" && git ls-files -z -- "${sources[@]}" | while IFS= read -r -d '' f; do [ ! -e "$f" ] || printf '%s\0' "$f"; done \
  | tar -c --null --no-recursion --files-from=-) | tar -x -C "$scratch"
game="$scratch/src/Sadk.Game"
# DEBUG_SYMBOLS=1: the assemblies' portable PDBs exported beside them in the data_ folder (the presets leave them out), for a
# trace or a profiler that names files and lines (docs/development.md "Allocation bench"); the build itself is the same
if [ "${DEBUG_SYMBOLS:-0}" = 1 ]; then
  sed -i 's|^dotnet/include_debug_symbols=false$|dotnet/include_debug_symbols=true|' "$game/export_presets.cfg"
fi
# the first editor run imports the project and builds the C# solution (the mods come with it)
"$godot" --headless --editor --path "$game" --quit > "$scratch/editor.log" 2>&1

for platform in "$@"; do
  case "$platform" in
    windows) preset="Windows Desktop (Release)"; exe="SAdK Remake.exe" ;;
    linux)   preset="Linux (Release)";           exe="SAdK_Remake.x86_64" ;;
    macos)   preset="macOS (Release)";           exe="SAdK Remake.app" ;;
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
  # the macOS app is signed here, not by Godot's export (codesign/codesign=0 in the preset): macOS 27 killed the bundle as Godot's
  # built-in signer signs it at launch, and started it once Apple's codesign had signed it again (2026-12-15). rcodesign signs it
  # as that did: ad hoc, the executable without hardened runtime and entitlements; the .NET libraries in Resources/data_* keep
  # Microsoft's signatures and are sealed as resources
  if [ "$platform" = macos ]; then
    "$rcodesign" sign --exclude 'Contents/Resources/**' "$stage/$exe" > "$scratch/sign-macos.log" 2>&1 \
      || { cat "$scratch/sign-macos.log" >&2; echo "macos: signing the app failed" >&2; exit 1; }
  fi
  # the game's files and mods are replaced; settings.xml, profiles/ and mods the player added stay (GameFolders.RetiredMods: mods an
  # older export shipped that are gone or part of the engine now)
  rm -rf "$target/$exe" "$target/${exe%.*}.pck" "$target"/data_Sadk.Game_* "$target/sdk" "$target/engine" "$target/base"
  for mod in "$stage"/mods/*/ core.game core.mainmenu core.mapeditor refined tools.mapviewer sadk-mcp; do rm -rf "$target/mods/$(basename "$mod")"; done
  cp -r "$stage"/* "$target/"
  # the SDK as a mod author's editor sees it (tools/check-sdk.sh); SKIP_SDK_CHECK=1 leaves it out
  checked="sdk not checked"
  # a macOS game folder's SDK finds the assemblies inside the bundle only on a Mac (Mod.props)
  skip=${SKIP_SDK_CHECK:-0}
  if [ "$platform" = macos ] && [ "$(uname -s)" != Darwin ]; then skip=1; checked="sdk not checked: a macOS game is checked on a Mac"; fi
  # (its own scratch folder inside the export's: both scripts honour SCRATCH, and the check removes its folder when done)
  if [ "$skip" != 1 ]; then SCRATCH="$scratch/sdk-check" "$repo/tools/check-sdk.sh" "$target" > "$scratch/sdk-check-$platform.log" 2>&1 \
    || { cat "$scratch/sdk-check-$platform.log" >&2; echo "$platform: the SDK check failed" >&2; exit 1; }; checked="sdk checked"; fi
  echo "$platform: $target ($checked)"
done
