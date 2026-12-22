#!/usr/bin/env bash
# The network soak over many seeds (docs/development.md "The network soak"), several seeds at a time:
#
#   tools/soak.sh [-j <at a time>] [-c <configuration>] [-o <folder>] [--trace] <first seed> <last seed>
#
# Runs tests/Sadk.Tests as it is built (Release unless -c says otherwise), a process a seed. The peers of a match talk over
# free ports of 127.0.0.1, so seeds do not meet; a match mostly waits, about half a core a seed. Without -j a seed per two
# cores runs at once. Per seed the folder (default: a new one below the temporary folder) gets <seed>.log, the matches'
# lines, and <seed>.txt, the test run's output. At the end: the matches that reached their ticks, those that STALLED, those
# that ended with two hosts, and the seeds that failed. Exit code 1 when any seed failed.
set -euo pipefail
cd "$(dirname "$0")/.."

jobs=$(($(nproc) / 2)) configuration=Release out="" trace=""
while [[ ${1:-} == -* ]]; do
  case $1 in
    -j) jobs=$2; shift ;;
    -c) configuration=$2; shift ;;
    -o) out=$2; shift ;;
    --trace) trace=1 ;;
    -h|--help) sed -n '2,/^set /{/^set /d;s/^# \{0,1\}//;p}' "$0"; exit 0 ;;
    *) echo "soak.sh: unknown option $1" >&2; exit 2 ;;
  esac
  shift
done
[[ $# == 2 ]] || { echo "soak.sh: which seeds? soak.sh <first> <last>" >&2; exit 2; }
out=${out:-$(mktemp -d -t sadk-soak-XXXXXX)}
mkdir -p "$out"
out=$(cd "$out" && pwd)
((jobs >= 1)) || jobs=1

one() {
  local seed=$1
  rm -f "$out/$seed.log" "$out/$seed.failed"
  SADK_NET_SOAK=$seed SADK_NET_SOAK_LOG="$out/$seed.log" SADK_NET_SOAK_TRACE=$trace dotnet test tests/Sadk.Tests \
    -c "$configuration" --no-build --filter "FullyQualifiedName~Session.RejoinTests|FullyQualifiedName~Session.NetSaveTests" \
    > "$out/$seed.txt" 2>&1 || touch "$out/$seed.failed"
  # no match line: the tests did not run (no build, no conversion), which is no pass
  [[ -s $out/$seed.log ]] || touch "$out/$seed.failed"
  echo "seed $seed: $(grep -E '^(Passed|Failed)!' "$out/$seed.txt" || echo 'no result, see its .txt')"
}

echo "soak.sh: seeds $1 to $2, $jobs at a time, into $out"
for ((seed = $1; seed <= $2; seed++)); do
  while (($(jobs -rp | wc -l) >= jobs)); do wait -n || true; done
  one "$seed" &
done
wait

logs=() failed=()
for ((seed = $1; seed <= $2; seed++)); do
  [[ -f $out/$seed.log ]] && logs+=("$out/$seed.log")
  [[ -f $out/$seed.failed ]] && failed+=("$seed")
done
lines=$(cat "${logs[@]:-/dev/null}" | grep -E ' (reached|STALLED) stops ' || true)
echo "matches that reached their ticks: $(grep -c ' reached ' <<< "$lines" || true)"
echo "STALLED: $(grep -c ' STALLED ' <<< "$lines" || true)"
grep ' STALLED ' <<< "$lines" || true
echo "with two hosts: $(grep -cE ' hosts .* hosts ' <<< "$lines" || true)"
grep -E ' hosts .* hosts ' <<< "$lines" || true
echo "failed seeds: ${failed[*]:-none}"
[[ ${#failed[@]} == 0 ]]
