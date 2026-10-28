#!/usr/bin/env bash
# Compiles mods as the game does when it loads them, without starting the game: the headless validate-mods over a folder of
# mods (source mods compile, built ones load), printing each compile error as `[id] src/File.cs(12,9): error CS…` and
# leaving the builds in the user folder's cache/mods/, where the game finds them.
#
#   tools/compile-mods.sh <mods folder> [mod id,…]       # every mod in the folder, or those named
#
# Needs a conversion (the user folder's converted/), as the game does.
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
mods=$(cd "${1:?usage: compile-mods.sh <mods folder> [mod id,…]}" && pwd)
if [ $# -gt 1 ]; then
  enable=$2
else
  enable=$(for m in "$mods"/*/mod.xml; do grep -o '<Mod id="[^"]*"' "$m" | head -1 | sed 's/<Mod id="//; s/"$//'; done | paste -sd,)
fi
# each mod folder a development folder of the catalog
dirs=$(for m in "$mods"/*/mod.xml; do dirname "$m"; done | paste -sd';')
dotnet run --project "$repo/src/Sadk.Headless" -c Release -- validate-mods "--mod-dir=$dirs" "--enable=$enable"
