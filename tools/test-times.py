#!/usr/bin/env python3
"""Where the time of a test run went (docs/development.md "Tests").

  dotnet test tests/Sadk.Tests -c Release --no-build --logger "trx;LogFileName=/path/run.trx"
  tools/test-times.py /path/run.trx [--top 40]     the run's length, how many tests ran at once over its course, and the time
                                                   by namespace, by class and by test
  tools/test-times.py /path/run.trx --write        also writes tests/Sadk.Tests/timings.txt: the tests that take a second or
                                                   more, by which HeavyFirstOrderer starts the longest first (a full run)
"""
import argparse
import re
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from datetime import datetime
from pathlib import Path

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
SLICE = 20  # seconds


def seconds(duration):
    hours, minutes, rest = duration.split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(rest)


def moment(stamp):
    return datetime.fromisoformat(re.sub(r"(\.\d{6})\d*", r"\1", stamp)).timestamp()


def read(path):
    root = ET.parse(path).getroot()
    classes = {t.get("id"): t.find(NS + "TestMethod").get("className") for t in root.iter(NS + "UnitTest")}
    return [(classes[r.get("testId")], r.get("testName"), seconds(r.get("duration", "0:0:0")), moment(r.get("endTime")), r.get("outcome"))
            for r in root.iter(NS + "UnitTestResult")]


def main():
    args = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    args.add_argument("trx")
    args.add_argument("--top", type=int, default=40)
    args.add_argument("--write", action="store_true")
    args = args.parse_args()
    tests = read(args.trx)
    start = min(end - took for _, _, took, end, _ in tests)
    length = max(end for _, _, _, end, _ in tests) - start
    total = sum(took for _, _, took, _, _ in tests)
    print(f"{len(tests)} tests {dict(Counter(o for *_, o in tests))}: {length:.0f} s, {total:.0f} s of tests, {total / length:.1f} at once")

    busy = [0.0] * (int(length / SLICE) + 1)
    for _, _, took, end, _ in tests:
        a, b = end - took - start, end - start
        for i in range(int(a / SLICE), min(int(b / SLICE), len(busy) - 1) + 1):
            busy[i] += max(0.0, min(b, (i + 1) * SLICE) - max(a, i * SLICE))
    print(f"tests at once, per {SLICE} s: " + " ".join(f"{b / SLICE:.1f}" for b in busy))

    def table(title, key):
        took, count = defaultdict(float), Counter()
        for t in tests:
            took[key(t)] += t[2]
            count[key(t)] += 1
        print(f"\n{title}")
        for name in sorted(took, key=took.get, reverse=True)[:args.top]:
            print(f"{took[name]:8.1f} s {count[name]:5} {name}")
        return took

    table("by namespace", lambda t: ".".join(t[0].split(".")[:3]))
    table("by class", lambda t: t[0])
    print("\nby test")
    for _, name, took, end, _ in sorted(tests, key=lambda t: -t[2])[:args.top]:
        print(f"{took:8.1f} s, done at {end - start:4.0f} s  {name}")

    if args.write:
        out = Path(__file__).resolve().parent.parent / "tests/Sadk.Tests/timings.txt"
        lines = [f"{took:.0f} {name}" for _, name, took, _, _ in sorted(tests, key=lambda t: (-round(t[2]), t[1])) if took >= 1]
        out.write_text("\n".join(lines) + "\n", encoding="utf-8")
        print(f"\nwrote {len(lines)} tests to {out}")


if __name__ == "__main__":
    main()
