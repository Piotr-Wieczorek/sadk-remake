#!/usr/bin/env python3
"""The music's level at the game's mode changes (tools/audio-probe/README.md, "The game's own recording").

    music-levels.py <recording.wav> <game log>

The recording is the game's own (--record-audio=<wav> --record-bus=Music); the log is the game's output with
--trace-audio, each line led by the seconds since the process started (as a wrapper that stamps lines writes it:
"  12.345 text"). The recording starts at the log's "audio: recording the ... bus ... from N ms" line; every music line
of the trace ends with "(at N ms)" on the same clock.

For every change of mod set (the trace's "audio: the mod set changes" line), every change of mode (with
--trace-intents, an "intent ... → mode <id>" line) and every track the music starts, it prints the level before (the mean over the second before, in dB of full scale), the lowest level
in the four seconds after and when, the largest fall within 50 ms (a cut falls by tens of dB within one window; a fade
by a few), and the trace's music lines of those seconds. Standard library only.
"""
import math
import re
import struct
import sys
import wave

WINDOW = 0.05


def levels(path):
    with wave.open(path, "rb") as w:
        channels, width, rate, frames = w.getnchannels(), w.getsampwidth(), w.getframerate(), w.getnframes()
        if width != 2:
            sys.exit(f"{path}: 16-bit PCM only")
        raw = w.readframes(frames)
    samples = struct.unpack(f"<{len(raw) // 2}h", raw)
    step = int(rate * WINDOW) * channels
    out = []
    for i in range(0, len(samples) - step + 1, step):
        chunk = samples[i:i + step]
        rms = math.sqrt(sum(v * v for v in chunk) / len(chunk)) / 32768
        out.append(20 * math.log10(rms) if rms > 0 else -120.0)
    return out, len(samples) / channels / rate


def main(wav, log):
    lv, length = levels(wav)
    lines = []
    for raw in open(log, encoding="utf-8", errors="replace"):
        m = re.match(r"\s*([\d.]+) (.*)", raw.rstrip("\n"))
        if m:
            lines.append((float(m.group(1)), m.group(2)))
    start = next(((t, int(m.group(1))) for t, x in lines if (m := re.search(r"audio: recording the .* from (\d+) ms", x))), None)
    if start is None:
        sys.exit("no 'audio: recording' line in the log")
    # the log's seconds → seconds of the recording: the recording's first sample is the tick its line names; a mixer that
    # runs slower or faster than the clock (Godot's Dummy driver mixes a block, then sleeps a block's length) is scaled by
    # the recording's length against the clock's at its end
    offset = start[0] - start[1] / 1000
    saved = next(((float(m.group(1)), int(m.group(2))) for t, x in lines if (m := re.search(r"audio: the recording of ([\d.]+) s saved .* at (\d+) ms", x))), None)
    scale = saved[0] / ((saved[1] - start[1]) / 1000) if saved and saved[1] > start[1] else 1.0

    def at(t, x):
        m = re.search(r"\(at (\d+) ms\)$", x)
        return ((int(m.group(1)) / 1000 if m else t - offset) - start[1] / 1000) * scale

    def level(s):
        i = int(s / WINDOW)
        return lv[i] if 0 <= i < len(lv) else None

    print(f"recording {length:.1f} s, {len(lv)} windows of {WINDOW * 1000:.0f} ms; started at {start[1]} ms; the mixer's clock {scale:.4f} of the game's")
    events = [(t, x) for t, x in lines if "audio: the mod set changes" in x or (x.startswith("intent ") and "→ mode " in x)
              or (x.startswith("audio: music ") and " file " in x)]
    for t, x in events:
        s = at(t, x)
        before = [v for v in (level(s - k * WINDOW) for k in range(1, 21)) if v is not None]
        after = [(s + k * WINDOW, level(s + k * WINDOW)) for k in range(0, 80)]
        after = [(u, v) for u, v in after if v is not None]
        if not before or not after:
            print(f"\n{s:8.2f} s  {x}\n          outside the recording")
            continue
        low = min(after, key=lambda a: a[1])
        falls = [(after[i][0], after[i][1] - after[i + 1][1]) for i in range(len(after) - 1)]
        fall = max(falls, key=lambda f: f[1]) if falls else (s, 0)
        print(f"\n{s:8.2f} s  {x}")
        print(f"          before {sum(before) / len(before):6.1f} dB; lowest after {low[1]:6.1f} dB at +{low[0] - s:.2f} s; "
              f"largest fall in 50 ms {fall[1]:5.1f} dB at +{fall[0] - s:.2f} s")
        print("          levels every 250 ms: " + " ".join(f"{level(s + k * 0.25):.0f}" if level(s + k * 0.25) is not None else "-" for k in range(-4, 17)))
        for u, y in lines:
            if y.startswith("audio: music") and " file " not in y and 0 <= at(u, y) - s <= 4:
                print(f"          +{at(u, y) - s:5.2f} s  {y}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
