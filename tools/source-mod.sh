#!/usr/bin/env bash
# Turns a mod project into a source mod (docs: src/Sdk/README.md "Source mods"): the game compiles its .cs files when it
# loads, so players read and change the code without a build.
#
#   tools/source-mod.sh <mod project folder> <mods folder>
#
# Into <mods folder>/<mod id>/: mod.xml with its built simulation assembly (<Simulation>bin/….dll</Simulation>) replaced by
# <SimulationSources>src/</SimulationSources>, every .cs file of the project below src/ (its folders kept), and the
# project's data (defs/, patches/, assets/, …) as it is; no project file, bin/ or obj/. A mod with client code is left to
# its build: only simulation parts are turned into sources here.
set -euo pipefail

project=$(cd "${1:?usage: source-mod.sh <mod project folder> <mods folder>}" && pwd)
mods=${2:?usage: source-mod.sh <mod project folder> <mods folder>}
manifest="$project/mod.xml"
[ -f "$manifest" ] || { echo "$project has no mod.xml" >&2; exit 1; }
grep -q '<ClientSources\|<Client>' "$manifest" && { echo "$project has client code: build it instead" >&2; exit 1; }
id=$(grep -o '<Mod id="[^"]*"' "$manifest" | head -1 | sed 's/<Mod id="//; s/"$//')
[ -n "$id" ] || { echo "$manifest names no id" >&2; exit 1; }

target="$mods/$id"
rm -rf "${target:?}"
mkdir -p "$target/src"
sed 's#<Simulation>bin/[^<]*\.dll</Simulation>#<SimulationSources>src/</SimulationSources>#' "$manifest" > "$target/mod.xml"
(cd "$project" && find . -name '*.cs' -not -path './bin/*' -not -path './obj/*' -print0) | while IFS= read -r -d '' f; do
  mkdir -p "$target/src/$(dirname "$f")"
  cp "$project/$f" "$target/src/$f"
done
for entry in "$project"/*; do
  name=$(basename "$entry")
  case "$name" in bin|obj|mod.xml|*.csproj|*.cs) continue ;; esac
  cp -r "$entry" "$target/"
done
echo "$id: source mod in $target"
