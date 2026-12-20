using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// A diagnostic recording of one bus into a 16-bit stereo WAV file (<c>--record-audio</c>, <see cref="AudioService.RecordTo"/>):
/// an <c>AudioEffectCapture</c> on the bus, drained every frame and written as it comes, the file's sizes set when it ends.
/// What the mixer made, on the clock its first line names (<c>Time.GetTicksMsec</c>, the clock of the trace's music lines),
/// not what the device played: the device's underruns are not in it. A capture and not an <c>AudioEffectRecord</c>: with a
/// record effect on a bus the game did not end (2026-12-18, Godot 4.7.2, the Dummy driver), even with the effect taken off
/// the bus first. The capture holds ten seconds, so a frame of the main thread longer than that loses audio (logged).
/// </summary>
[ModApi(Since = "0.4")]
public sealed partial class BusRecorder : Node
{
    readonly string bus, path;
    AudioEffectCapture? capture;
    FileStream? file;
    long frames;
    bool lostLogged;

    public BusRecorder() : this(AudioBuses.Master, "") { }

    /// <param name="bus">the bus to record</param>
    /// <param name="path">the WAV file</param>
    public BusRecorder(string bus, string path)
    {
        Name = "BusRecorder";
        ProcessMode = ProcessModeEnum.Always;
        this.bus = bus;
        this.path = path;
    }

    public override void _Ready()
    {
        int index = AudioServer.GetBusIndex(bus);
        if (index < 0)
        {
            GD.PrintErr($"audio: no bus {bus} to record");
            return;
        }
        try { file = File.Create(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            GD.PrintErr($"audio: no recording into {path} ({e.Message})");
            return;
        }
        file.Write(new byte[44]);
        capture = new AudioEffectCapture { BufferLength = 10f };
        AudioServer.AddBusEffect(index, capture);
        GD.Print($"audio: recording the {bus} bus at {AudioServer.GetMixRate():0} Hz from {Time.GetTicksMsec()} ms");
    }

    public override void _Process(double delta) => Drain();

    void Drain()
    {
        if (capture is null || file is null) return;
        if (capture.GetDiscardedFrames() > 0 && !lostLogged)
        {
            lostLogged = true;
            GD.PrintErr($"audio: the recording lost {capture.GetDiscardedFrames()} frames (a frame longer than its buffer), at {Time.GetTicksMsec()} ms");
        }
        int available = capture.GetFramesAvailable();
        if (available <= 0) return;
        var buffer = capture.GetBuffer(available);
        var bytes = new byte[buffer.Length * 4];
        for (int i = 0; i < buffer.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(4 * i), Sample(buffer[i].X));
            BitConverter.TryWriteBytes(bytes.AsSpan(4 * i + 2), Sample(buffer[i].Y));
        }
        file.Write(bytes);
        frames += buffer.Length;
    }

    static short Sample(float v) => (short)Math.Clamp(MathF.Round(v * 32767f), -32768f, 32767f);

    public override void _ExitTree()
    {
        if (file is null) return;
        Drain();
        int rate = (int)AudioServer.GetMixRate();
        long data = frames * 4;
        file.Position = 0;
        using (var w = new BinaryWriter(file, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8);
            w.Write((int)Math.Min(int.MaxValue, 36 + data));
            w.Write("WAVEfmt "u8);
            w.Write(16);
            w.Write((short)1);
            w.Write((short)2);
            w.Write(rate);
            w.Write(rate * 4);
            w.Write((short)4);
            w.Write((short)16);
            w.Write("data"u8);
            w.Write((int)Math.Min(int.MaxValue, data));
        }
        file.Dispose();
        file = null;
        int index = AudioServer.GetBusIndex(bus);
        for (int i = index < 0 ? -1 : AudioServer.GetBusEffectCount(index) - 1; i >= 0; i--)
            if (AudioServer.GetBusEffect(index, i) == capture) AudioServer.RemoveBusEffect(index, i);
        capture = null;
        GD.Print($"audio: the recording of {frames / (double)rate:0.0} s saved to {path} at {Time.GetTicksMsec()} ms");
    }
}
