#!/usr/bin/env bash
# Turns a mod project into a source mod (docs: src/Sdk/README.md "Source mods"): the game compiles its .cs files when it
# loads, so players read and change the code without a build.
#
#   tools/source-mod.sh <mod project folder> <mods folder>
#
# Into <mods folder>/<mod id>/: mod.xml with its built simulation assembly (<Simulation>bin/….dll</Simulation>) replaced by
# <SimulationSources>src/</SimulationSources> and its built client assembly (<Client>bin/<name>.dll</Client>, the code in the
# project's Client/ folder) by <ClientSources name="<name>">src/Client/</ClientSources>; every .cs file of the project below
# src/ (its folders kept, so Client/ becomes src/Client/, which the simulation part leaves out), and the project's data
# (defs/, patches/, assets/, …) as it is; no project files, bin/ or obj/.
set -euo pipefail

project=$(cd "${1:?usage: source-mod.sh <mod project folder> <mods folder>}" && pwd)
mods=${2:?usage: source-mod.sh <mod project folder> <mods folder>}
manifest="$project/mod.xml"
[ -f "$manifest" ] || { echo "$project has no mod.xml" >&2; exit 1; }
grep -q '<ClientSources' "$manifest" && { echo "$project is a source mod already" >&2; exit 1; }
clients=$(grep -c '<Client>' "$manifest" || true)
[ "$clients" -le 1 ] || { echo "$project names more than one client assembly" >&2; exit 1; }
if [ "$clients" -eq 1 ] && [ ! -d "$project/Client" ]; then
  echo "$project has a client assembly but no Client/ folder with its code" >&2; exit 1
fi
id=$(grep -o '<Mod id="[^"]*"' "$manifest" | head -1 | sed 's/<Mod id="//; s/"$//')
[ -n "$id" ] || { echo "$manifest names no id" >&2; exit 1; }

target="$mods/$id"
rm -rf "${target:?}"
mkdir -p "$target/src"
sed -e 's#<Simulation>bin/[^<]*\.dll</Simulation>#<SimulationSources>src/</SimulationSources>#' \
    -e 's#<Client>bin/\([^<]*\)\.dll</Client>#<ClientSources name="\1">src/Client/</ClientSources>#' "$manifest" > "$target/mod.xml"
# the code, and the data, of the project without its build folders (bin/, obj/ at any depth) and project files
(cd "$project" && find . \( -name bin -o -name obj \) -prune -o -type f -name '*.cs' -print0) | while IFS= read -r -d '' f; do
  mkdir -p "$target/src/$(dirname "$f")"
  cp "$project/$f" "$target/src/$f"
done
(cd "$project" && find . \( -name bin -o -name obj \) -prune -o -type f ! -name '*.cs' ! -name '*.csproj' ! -path ./mod.xml -print0) \
  | while IFS= read -r -d '' f; do
  mkdir -p "$target/$(dirname "$f")"
  cp "$project/$f" "$target/$f"
done
echo "$id: source mod in $target"
