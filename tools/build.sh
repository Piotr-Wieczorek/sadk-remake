#!/usr/bin/env bash
# The fast build for the loop of an edit and a test (docs/development.md "Building fast"):
#
#   tools/build.sh [-c Debug|Release] [what] [-- arguments of dotnet build]
#
#   what   tests (the default): tests/Sadk.Tests and all it needs, every mod of src/Mods too, without the game's Godot
#          project, the headless runner and the tools; game: src/Sadk.Game with its mods; all: Sadk.sln; or a project's name or
#          path (Sadk.Client)
#   --plain    the plain build (dotnet build): analyzers, all warnings, no cache; run it once before a unit is handed over
#   --force    ask MSBuild even when no file changed since the last fast build of this target
#
# What makes it fast, each safe to mix with a plain build:
#   - no analyzers (the compiler's own warnings are errors); a plain build afterwards compiles again what this one compiled;
#   - compiled outputs come from a cache of this machine by content, shared by all worktrees (Directory.Build.targets);
#   - MSBuild stays loaded between builds (its server, 15 minutes);
#   - no restore when no project file is newer than the last one;
#   - no question to MSBuild when nothing changed since the last fast build, and only the target's own project when nothing
#     outside its folder did (its stamp file in obj/; any doubt is the whole build).
# Builds of this machine take turns (a lock in ~/.cache/sadk-remake): two at once are slower than one after the other.
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
config=Debug what=tests plain=0 force=0 extra=()
while (($#)); do
  case $1 in
    -c) config=${2:?-c needs Debug or Release}; shift ;;
    --plain) plain=1 ;;
    --force) force=1 ;;
    --) shift; extra=("$@"); break ;;
    -h|--help) sed -n '2,/^set /{/^set /d;s/^# \{0,1\}//;p}' "$0"; exit 0 ;;
    -*) echo "build.sh: unknown option $1" >&2; exit 2 ;;
    *) what=$1 ;;
  esac
  shift
done
cd "$repo"
case $what in
  tests) target=tests/Sadk.Tests/Sadk.Tests.csproj ;;
  game) target=src/Sadk.Game/Sadk.Game.csproj ;;
  all) target=Sadk.sln ;;
  *.csproj) target=$what ;;
  *) target=$(find src tests tools -name "$(basename "$what").csproj" -not -path '*/obj/*' -not -path '*/bin/*' | head -1)
     [ -n "$target" ] || { echo "build.sh: no project $what" >&2; exit 2; } ;;
esac
[ -f "$target" ] || { echo "build.sh: no $target" >&2; exit 2; }
folder=$(dirname "$target")

cache=${XDG_CACHE_HOME:-$HOME/.cache}/sadk-remake
mkdir -p "$cache"
if command -v flock > /dev/null; then
  exec 9>> "$cache/build.lock"
  flock -n 9 || { echo "build.sh: another build runs ($(cat "$cache/build.who" 2> /dev/null)): waiting" >&2; flock 9; }
  echo "$repo: $what $config, pid $$" > "$cache/build.who"
fi
if [ "$plain" = 1 ]; then exec dotnet build "$target" -c "$config" -m:2 -v:q -nologo "${extra[@]}" 9>&-; fi

# the files a build reads that are newer than a file; folders too, whose time a new, renamed or deleted file changes
newer() {
  find Directory.Build.props Directory.Build.targets .editorconfig Sadk.sln src tests tools \
    \( -name bin -o -name obj -o -name .godot -o -path src/Sadk.Game/mods -o -path src/Sadk.Game/engine -o -path src/Sadk.Game/base \
       -o -path src/Sadk.Game/sdk -o -path src/Sadk.Game/release \) -prune -o -newer "$1" -print
}
stamps=obj/fast; mkdir -p "$stamps"
stamp=$stamps/$(basename "$target").$config
started=$(mktemp "$stamps/started.XXXXXX"); trap 'rm -f "$started"' EXIT

arguments=()
# (a build folder someone deleted is no build)
built() { [ "$folder" = . ] || compgen -G "$folder/bin/*/$config/*/$(basename "$target" .csproj).dll" > /dev/null || [ "$what" = game ]; }
if [ "$force" = 0 ] && [ ${#extra[@]} = 0 ] && [ -f "$stamp" ] && built; then
  changed=$(newer "$stamp" | grep -vxE 'src|tests|tools' || true)
  if [ -z "$changed" ]; then echo "build.sh: $what is up to date"; exit 0; fi
  # a project's own code alone: its references stay as the last build left them
  if [ "$folder" != . ] && ! grep -qvE "^$folder(/|\$)" <<< "$changed" && ! grep -qE '\.(csproj|props|targets)$' <<< "$changed"; then
    arguments+=(-p:BuildProjectReferences=false)
  fi
fi
# a restore only when a project file is newer than the last one that went through
restored=$stamps/restored.$(basename "$target")
if [ -f "$restored" ] && [ -z "$(newer "$restored" | grep -E '\.(csproj|props|targets|sln)$' || true)" ]; then arguments+=(--no-restore); fi

# one MSBuild node for an edit (the projects form a chain, more nodes only cost), two for a first build
nodes=2; if [ -f "$stamp" ]; then nodes=1; fi
export DOTNET_CLI_USE_MSBUILD_SERVER=1
if dotnet build "$target" -c "$config" "-m:${SADK_BUILD_NODES:-$nodes}" -v:q -nologo -p:SadkFast=true "${arguments[@]}" "${extra[@]}" 9>&-; then
  touch -r "$started" "$restored"
  if [ ${#extra[@]} = 0 ]; then touch -r "$started" "$stamp"; fi
  # what no build used for three days leaves the cache
  find "${SADK_BUILD_CACHE:-${XDG_DATA_HOME:-$HOME/.local/share}/sadk-build-cache}" -name last-used -mtime +2 -printf '%h\0' 2> /dev/null | xargs -0r rm -rf
  echo "build.sh: $what built in $SECONDS s"
else
  echo "build.sh: $what FAILED after $SECONDS s" >&2
  exit 1
fi
