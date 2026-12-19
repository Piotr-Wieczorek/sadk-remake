#!/usr/bin/env bash
# The music under a simulated load, recorded at the operating system's output (issue #3): a constant 440 Hz tone played as
# the game plays music (an AudioStreamPlayer on a "Music" bus, Ogg Vorbis through LoadFromBuffer), recorded from a
# PulseAudio null sink's monitor (not a Godot bus: a bus capture misses the device's underruns), every gap reported on the
# clock the phases are logged on. See README.md.
#
#   tools/audio-probe/run.sh <Godot .NET editor binary> [run name] [cpu list for taskset]
#
# Needs: PulseAudio (or PipeWire's pulse server) with pactl, parecord; sox; dotnet; the Godot .NET editor whose version
# GODOT_SDK (default 4.7.2) names. Works in a scratch folder (PROBE_DIR, default /tmp/sadk-audio-probe).
# PROBE_CAPTURE=godot: no PulseAudio; Godot's Dummy driver and an AudioEffectRecord on the Master bus (it misses the device's
# underruns, and the Dummy driver mixes in blocks of about 93 ms, so a change of volume shows at the next block). Without sox
# the probe makes its tone as 16-bit PCM.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
godot=${1:?usage: run.sh <godot .NET binary> [name] [cpus]}
name=${2:-probe}
cpus=${3:-}
sdk=${GODOT_SDK:-4.7.2}
work=${PROBE_DIR:-/tmp/sadk-audio-probe}
mkdir -p "$work/probe" "$work/analyze"

# the Godot project, made here so the repository holds no third Godot project
cp "$here/Probe.cs" "$work/probe/Probe.cs"
# the game's fade arithmetic, so the probe fades as MusicPlayer does
cp "$here/../../src/Sadk.Presentation/Audio/AudioMath.Fade.cs" "$work/probe/AudioMath.Fade.cs"
cat > "$work/probe/project.godot" <<GODOT
config_version=5

[application]
config/name="AudioProbe"
run/main_scene="res://main.tscn"
config/features=PackedStringArray("${sdk%.*}", "C#")
run/max_fps=60

[dotnet]
project/assembly_name="Probe"
GODOT
cat > "$work/probe/main.tscn" <<'SCENE'
[gd_scene load_steps=2 format=3]

[ext_resource type="Script" path="res://Probe.cs" id="1"]

[node name="Probe" type="Node"]
script = ExtResource("1")
SCENE
cat > "$work/probe/Probe.csproj" <<PROJ
<Project Sdk="Godot.NET.Sdk/$sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><EnableDynamicLoading>true</EnableDynamicLoading></PropertyGroup>
</Project>
PROJ
[ -f "$work/probe/tone.ogg" ] || ! command -v sox >/dev/null || sox -n -r 44100 -c 2 -C 6 "$work/probe/tone.ogg" synth 120 sine 440 vol 0.5
cp "$here/Analyze.cs" "$work/analyze/Program.cs"
cat > "$work/analyze/analyze.csproj" <<'PROJ'
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>
PROJ
(cd "$work/probe" && dotnet build -nologo -v q >/dev/null)
(cd "$work/analyze" && dotnet build -nologo -v q -c Release >/dev/null)

pre=()
[ -n "$cpus" ] && pre=(taskset -c "$cpus")
rm -f "$work/probe/phases.log" "$work/probe/rec.wav"
if [ "${PROBE_CAPTURE:-}" = godot ]; then
  PROBE_CAPTURE=godot "${pre[@]}" "$godot" --path "$work/probe" --display-driver headless --audio-driver Dummy --rendering-driver dummy \
    > "$work/$name.godot.log" 2>&1
  cp "$work/probe/rec.wav" "$work/$name.wav"
  cp "$work/probe/phases.log" "$work/$name.phases.log"
  dotnet "$work/analyze/bin/Release/net10.0/analyze.dll" "$work/$name.wav" "$work/$name.phases.log" | tee "$work/$name.report.txt"
  exit 0
fi

# a null sink whose monitor is the recording; the sink must run while idle, or the recording loses time
pactl info >/dev/null 2>&1 || pulseaudio --start --exit-idle-time=-1
pactl list short sinks | grep -q $'\tprobe\t' || pactl load-module module-null-sink sink_name=probe rate=44100 channels=2 >/dev/null
pactl unload-module module-suspend-on-idle 2>/dev/null || true

parecord --device=probe.monitor --file-format=wav --rate=44100 --channels=1 --format=s16le "$work/$name.wav" &
rec=$!
sleep 2
PULSE_SINK=probe "${pre[@]}" "$godot" --path "$work/probe" --display-driver headless --audio-driver PulseAudio --rendering-driver dummy \
  > "$work/$name.godot.log" 2>&1
sleep 2
kill -INT $rec
wait $rec 2>/dev/null || true
cp "$work/probe/phases.log" "$work/$name.phases.log"
dotnet "$work/analyze/bin/Release/net10.0/analyze.dll" "$work/$name.wav" "$work/$name.phases.log" | tee "$work/$name.report.txt"
