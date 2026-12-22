#!/usr/bin/env bash
# Runs the test suite by segment (tests/segments.txt, docs/development.md "Tests"):
#
#   tools/test.sh                      what the change needs: the light suite of everything, and the heavy tests of the
#                                      segments the changed files name (the same as --changed)
#   tools/test.sh --changed[=<base>]   the change is the working tree against the merge base with <base> (master),
#                                      untracked files included
#   tools/test.sh --near[=<base>]      while working: the light tests of the segments the changed sources name, and the
#                                      changed test files' own tests whole; nothing else
#   tools/test.sh sim.navy renderer    those segments whole, light and heavy tests
#   tools/test.sh --light [segment..]  only the tests without [Heavy], of those segments or of everything
#   tools/test.sh --heavy segment..    only the [Heavy] tests of those segments
#   tools/test.sh --all                the full suite
#   tools/test.sh --list               the segments, with their sources
#
#   -c <configuration>   Debug (the default) or Release
#   --build              tools/build.sh first (without it the run is --no-build)
#   --dry-run            print the segments and the dotnet command, run nothing
#   -- <args>            passed on to dotnet test
#
# A changed file that no segment names counts as every segment. The full suite still runs once before a merge.
set -euo pipefail
set -f   # the map's `*` are patterns for [[ ]], never file names

repo=$(cd "$(dirname "$0")/.." && pwd)
map=$repo/tests/segments.txt
cd "$repo"

names=() tests=() sources=()
while IFS='|' read -r name test source; do
  name=${name//[[:space:]]/}
  [[ -z $name || $name == \#* ]] && continue
  names+=("$name"); tests+=("$test"); sources+=("$source")
done < "$map"

index_of() {
  local i
  for i in "${!names[@]}"; do [[ ${names[i]} == "$1" ]] && { echo "$i"; return; }; done
  echo "test.sh: no segment '$1' (see --list)" >&2; exit 2
}

# The filter of one segment: a test whose name contains one of its parts and none of an earlier segment's.
filter_of() {
  local i=$1 j part own="" before=""
  for part in ${tests[i]}; do own+="${own:+|}FullyQualifiedName~$part"; done
  for ((j = 0; j < i; j++)); do for part in ${tests[j]}; do before+="&FullyQualifiedName!~$part"; done; done
  echo "($own)$before"
}

# The segment a test's full name belongs to (the first whose part it contains), or nothing.
segment_of_test() {
  local i part
  for i in "${!names[@]}"; do
    for part in ${tests[i]}; do [[ $1 == *"$part"* ]] && { echo "${names[i]}"; return; }; done
  done
}

# The segments a changed file names, one per line; "*" when no segment names it.
segments_of_file() {
  local file=$1 i pattern found=0
  if [[ $file == tests/Sadk.Tests/*/*.cs ]]; then
    local name=${file#tests/}; name=${name%.cs}.; name=${name//\//.}
    local segment; segment=$(segment_of_test "$name")
    [[ -n $segment ]] && { echo "$segment"; return; }
  fi
  for i in "${!names[@]}"; do
    for pattern in ${sources[i]}; do
      # shellcheck disable=SC2053  # the pattern is meant to match as a glob
      [[ $file == $pattern* ]] && { echo "${names[i]}"; found=1; break; }
    done
  done
  [[ $found == 1 ]] || echo "*"
}

mode=changed base=master configuration=Debug build=0 dry=0 near=0 kind=both picked=() extra=()
while (($#)); do
  case $1 in
    --changed) mode=changed ;;
    --changed=*) mode=changed base=${1#*=} ;;
    --near) mode=changed near=1 ;;
    --near=*) mode=changed near=1 base=${1#*=} ;;
    --all) mode=all ;;
    --list) mode=list ;;
    --light) kind=light ;;
    --heavy) kind=heavy ;;
    -c) configuration=$2; shift ;;
    --build) build=1 ;;
    --dry-run) dry=1 ;;
    --) shift; extra=("$@"); break ;;
    -h|--help) sed -n '2,/^set /{/^set /d;s/^# \{0,1\}//;p}' "$0"; exit 0 ;;
    -*) echo "test.sh: unknown option $1" >&2; exit 2 ;;
    *) index_of "$1" > /dev/null; picked+=("$1"); mode=segments ;;
  esac
  shift
done

if [[ $mode == list ]]; then
  for i in "${!names[@]}"; do printf '%-13s %s\n' "${names[i]}" "$(echo ${sources[i]})"; done
  exit 0
fi

light='Category!=Heavy' heavy='Category=Heavy' filter=""
if [[ $mode == changed ]]; then
  [[ $kind == both ]] || { echo "test.sh: --light and --heavy go with segments or --all" >&2; exit 2; }
  fork=$(git merge-base HEAD "$base")
  declare -A touched=()
  whole=0 own=""
  while IFS= read -r file; do
    [[ -z $file ]] && continue
    if [[ $near == 1 && $file == tests/Sadk.Tests/*/*.cs ]]; then
      # the tests of the classes the file declares at its top level (a nested class continues with +)
      [[ -f $file ]] || continue
      grep -q '\[\(Fact\|Theory\|Heavy\)' "$file" || { echo "test.sh: $file holds no tests: name the ones that use it" >&2; continue; }
      space=$(sed -n 's/^namespace \([A-Za-z0-9_.]*\).*/\1/p' "$file" | head -1)
      while IFS= read -r name; do
        own+="${own:+|}FullyQualifiedName~$space.$name.|FullyQualifiedName~$space.$name+"
      done < <(sed -nE 's/^(public |internal |sealed |static |abstract |partial )*class ([A-Za-z0-9_]+).*/\2/p' "$file" | sort -u)
      continue
    fi
    while IFS= read -r segment; do
      if [[ $segment == "*" ]]; then whole=1; echo "test.sh: no segment names $file: every segment runs" >&2
      else touched[$segment]=1; fi
    done < <(segments_of_file "$file")
  done < <({ git diff --name-only "$fork"; git ls-files --others --exclude-standard; } | sort -u)
  if [[ $whole == 1 ]]; then
    mode=all
    [[ $near == 1 ]] && kind=light
  else
    # in the map's order
    for name in "${names[@]}"; do [[ -n ${touched[$name]:-} ]] && picked+=("$name"); done
    if [[ $near == 1 ]]; then
      echo "test.sh: near the change against $base (${fork:0:8}): the light tests of: ${picked[*]:-nothing}${own:+, and the changed tests}"
      filter=$own
      for name in "${picked[@]}"; do filter+="${filter:+|}$light&($(filter_of "$(index_of "$name")"))"; done
      [[ -n $filter ]] || { echo "test.sh: no tests near this change"; exit 0; }
    else
      echo "test.sh: changed against $base (${fork:0:8}): the light suite and the heavy tests of: ${picked[*]:-nothing}"
      filter=$light
      for name in "${picked[@]}"; do filter+="|$heavy&$(filter_of "$(index_of "$name")")"; done
    fi
  fi
fi
if [[ $mode == segments ]]; then
  for name in "${picked[@]}"; do filter+="${filter:+|}$(filter_of "$(index_of "$name")")"; done
  [[ $kind == light ]] && filter="$light&($filter)"
  [[ $kind == heavy ]] && filter="$heavy&($filter)"
  echo "test.sh: the segments ${picked[*]}$([[ $kind == both ]] || echo ", $kind tests only")"
fi
if [[ $mode == all ]]; then
  [[ $kind == light ]] && filter=$light
  [[ $kind == heavy ]] && filter=$heavy
  echo "test.sh: $([[ $kind == both ]] && echo "the full suite" || echo "every segment, $kind tests only")"
fi

command=(dotnet test tests/Sadk.Tests -c "$configuration" --no-build)
[[ -n $filter ]] && command+=(--filter "$filter")
command+=("${extra[@]}")
if [[ $dry == 1 ]]; then printf '%q ' "${command[@]}"; echo; exit 0; fi
[[ $build == 1 ]] && tools/build.sh -c "$configuration" tests
exec "${command[@]}"
