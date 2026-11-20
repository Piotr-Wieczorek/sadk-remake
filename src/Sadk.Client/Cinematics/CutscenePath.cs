using Godot;
using Sadk.Engine;
using Sadk.Engine.Lua;

namespace Core.Game.Rendering.Cinematics;

/// <summary>
/// One track of a cutscene path (<c>CameraSpline</c>'s key map, a <c>std::map&lt;float, CameraSplineKey&gt;</c>;
/// camera-input-cutscenes.md §3.7): keys by time, each with its value and its in- and out-tangent, sampled as a cubic Hermite
/// curve per segment.
/// <list type="bullet">
/// <item><description><c>AddKey</c> S 0078cf90 inserts at a time and keeps the first key of a time (a key of an existing time is
/// dropped), then <c>CameraSpline_KeyMap_RecomputeTangents</c> S 0078c870 sets every tangent again: a key's out-tangent and,
/// for a key between others, its in-tangent are the chord to the next key; the last key's in-tangent is the chord from the
/// key before; the first key's in-tangent and the last key's out-tangent are unused (the original's sentinel −100000).
/// <c>ComputeTangent</c> S 0078c4b0 normalises the chord and scales it back to its length, so it is the chord itself, except
/// that two equal points give (1, 0, 0).</description></item>
/// <item><description><c>CameraSpline_SampleTrack</c> S 0078d2b0: the key at or before the time; none, no value; the last key, its
/// value held; else <c>D3DXVec3Hermite(key, key.out, next, next.in, (t − key.t) / (next.t − key.t))</c>.</description></item>
/// </list>
/// </summary>
public sealed class CutsceneTrack
{
    /// <summary>
    /// A key: its time in seconds, its value, its tangents.
    /// </summary>
    public readonly record struct Key(float Time, Vector3 Value, Vector3 In, Vector3 Out);

    readonly List<Key> keys = new();

    /// <summary>
    /// The keys by time.
    /// </summary>
    public IReadOnlyList<Key> Keys => keys;

    /// <summary>
    /// <c>GetTimeSpan</c>: the last key's time less the first's, 0 without keys.
    /// </summary>
    public float Span => keys.Count == 0 ? 0f : keys[^1].Time - keys[0].Time;

    /// <summary>
    /// <c>cutscene.addPosition</c> / <c>cutscene.addLookAt</c> (S 0078a5b0, S 0078a660): a key <paramref name="dt"/> seconds after
    /// the track's span (<see cref="Span"/> + dt), so a file's first key comes at its own dt (0 in every shipped file) and each
    /// further one dt after the last.
    /// </summary>
    public void Append(float dt, Vector3 value) => Insert(Span + dt, value);

    /// <summary>
    /// <c>AddKey</c> S 0078cf90: a key at a time unless the time has one; the tangents recomputed.
    /// </summary>
    public void Insert(float time, Vector3 value)
    {
        int i = 0;
        while (i < keys.Count && keys[i].Time < time) i++;
        if (i < keys.Count && keys[i].Time == time) return;
        keys.Insert(i, new Key(time, value, default, default));
        RecomputeTangents();
    }

    /// <summary>
    /// <c>CameraSpline::OffsetPositions</c> S 0078d4a0: every key moved by the offset (the tangents, chords, stay).
    /// </summary>
    public void Offset(Vector3 by)
    {
        for (int i = 0; i < keys.Count; i++) keys[i] = keys[i] with { Value = keys[i].Value + by };
    }

    /// <summary>
    /// <c>CameraSpline_KeyMap_AppendLoopSegment</c> S 0078d030: the second-to-last and the last key added again after the end,
    /// each the last segment's duration after the one before. Returns that duration (0 for fewer than two keys, where the
    /// original reads past the track's start [inferred]; the remake appends nothing).
    /// </summary>
    public float AppendLoopSegment()
    {
        if (keys.Count < 2) return 0f;
        var (a, b) = (keys[^2], keys[^1]);
        float seg = b.Time - a.Time;
        Insert(b.Time + seg, a.Value);
        Insert(b.Time + 2f * seg, b.Value);
        return seg;
    }

    void RecomputeTangents()
    {
        int n = keys.Count;
        for (int i = 0; i < n; i++)
        {
            var k = keys[i];
            var outT = i + 1 < n ? Chord(k.Value, keys[i + 1].Value) : default;
            var inT = i == 0 ? default : i + 1 < n ? outT : Chord(keys[i - 1].Value, k.Value);
            keys[i] = k with { In = inT, Out = outT };
        }
    }

    /// <summary>
    /// <c>ComputeTangent</c> S 0078c4b0: the chord from one point to the other, normalised and scaled back to its length;
    /// (1, 0, 0) for equal points.
    /// </summary>
    static Vector3 Chord(Vector3 from, Vector3 to)
    {
        var d = to - from;
        float l = d.Length();
        return l > 0f ? d / l * l : new Vector3(1, 0, 0);
    }

    /// <summary>
    /// The track's value at a time (<c>CameraSpline_SampleTrack</c> S 0078d2b0); null before its first key or without keys.
    /// </summary>
    public Vector3? Sample(float time)
    {
        int i = keys.Count - 1;
        while (i >= 0 && keys[i].Time > time) i--;
        if (i < 0) return null;
        if (i == keys.Count - 1) return keys[i].Value;
        var (k, next) = (keys[i], keys[i + 1]);
        return Hermite(k.Value, k.Out, next.Value, next.In, (time - k.Time) / (next.Time - k.Time));
    }

    /// <summary>
    /// <c>D3DXVec3Hermite</c>: <c>(2s³ − 3s² + 1) p1 + (s³ − 2s² + s) t1 + (−2s³ + 3s²) p2 + (s³ − s²) t2</c>.
    /// </summary>
    public static Vector3 Hermite(Vector3 p1, Vector3 t1, Vector3 p2, Vector3 t2, float s)
    {
        float s2 = s * s, s3 = s2 * s;
        return p1 * (2f * s3 - 3f * s2 + 1f) + t1 * (s3 - 2f * s2 + s) + p2 * (-2f * s3 + 3f * s2) + t2 * (s3 - s2);
    }
}

/// <summary>
/// A cutscene path (<c>CameraSpline</c>, camera-input-cutscenes.md §2.2, §3.7): the camera's eye positions and view directions
/// over time, read from a cutscene file and played in real time (<see cref="Update"/>). Coordinates are the original's world
/// (left-handed, Y up: the Godot world with z negated).
/// <code><![CDATA[
/// var path = CutscenePath.Read(bytes, "script/C01_1intro.lua", GD.Print);
/// path.Update(delta);
/// var (eye, look) = (path.Position, path.LookDirection);
/// ]]></code>
/// </summary>
[ModApi]
public sealed class CutscenePath
{
    /// <summary>
    /// The eye's track (spline +0x20).
    /// </summary>
    public CutsceneTrack Positions { get; } = new();

    /// <summary>
    /// The view direction's track (spline +0x2c): directions, normalised when sampled (<c>CutsceneCamera::Start</c>
    /// S 0078a840, <c>Tick</c> S 0078a8a0).
    /// </summary>
    public CutsceneTrack LookDirections { get; } = new();

    /// <summary>
    /// <c>cutscene.setRelative()</c> S 0078a640 sets spline +0x41; nothing in the original reads it [known]: a path is moved by
    /// its page's cell (<see cref="Offset"/>), not by this flag.
    /// </summary>
    public bool Relative { get; set; }

    /// <summary>
    /// The path loops (<c>SetLoop(true)</c> S 0078d1c0, <c>cutscene.createLoopAtEnd()</c>): it never finishes.
    /// </summary>
    public bool Loops { get; private set; }

    float loopEnd = float.MaxValue, loopLength;

    /// <summary>
    /// The time played, in seconds (spline +0x10).
    /// </summary>
    public float Time { get; private set; }

    /// <summary>
    /// The path plays (<c>Unk_Activate_01</c>: playing set, the time 0).
    /// </summary>
    public bool Playing { get; private set; }

    /// <summary>
    /// The eye's position at <see cref="Time"/>, null while the track has no key at or before it.
    /// </summary>
    public Vector3? Position { get; private set; }

    /// <summary>
    /// The view direction at <see cref="Time"/>, normalised; null while the track has no key at or before it.
    /// </summary>
    public Vector3? LookDirection { get; private set; }

    /// <summary>
    /// <c>SetLoop(true)</c> S 0078d1c0: each track's last segment appended again (<see cref="CutsceneTrack.AppendLoopSegment"/>),
    /// the time wrapped back by twice the position track's last segment once past its old end plus one segment, so the path
    /// swings over its last two keys for ever.
    /// </summary>
    public void SetLoop()
    {
        float span = Positions.Span;
        float seg = Positions.AppendLoopSegment();
        LookDirections.AppendLoopSegment();
        if (seg <= 0f) return;
        Loops = true;
        loopEnd = span + seg;
        loopLength = 2f * seg;
    }

    /// <summary>
    /// <c>CameraSpline::OffsetPositions</c> S 0078d4a0 (<c>CutsceneCamera::PlayAtOffset</c> S 0078aed0): every position key moved by
    /// the offset; the view directions stay.
    /// </summary>
    public void Offset(Vector3 by) => Positions.Offset(by);

    /// <summary>
    /// <c>CutsceneCamera::Start</c> S 0078a840: playing from time 0, the pose sampled there.
    /// </summary>
    public void Start()
    {
        Playing = true;
        Time = 0f;
        Sample();
    }

    /// <summary>
    /// <c>CameraSpline::Stop</c>: no longer playing; the pose stays.
    /// </summary>
    public void Stop() => Playing = false;

    /// <summary>
    /// <c>IsFinished</c> S 0078d190: the time has reached the position track's span (never for a looping path).
    /// </summary>
    public bool Finished => !Loops && Time >= Positions.Span;

    /// <summary>
    /// <c>CameraSpline::Update</c> S 0078d420: while playing the time advanced by the frame's real seconds (<c>Tick</c>
    /// S 0078a8a0: <c>Timer_GetFrameDeltaSeconds</c>, not scaled by the game speed) and wrapped for a loop, then both tracks
    /// sampled.
    /// </summary>
    public void Update(float dt)
    {
        if (Playing)
        {
            Time += dt;
            while (loopEnd < Time) Time -= loopLength;
        }
        Sample();
    }

    void Sample()
    {
        if (Positions.Sample(Time) is { } p) Position = p;
        if (LookDirections.Sample(Time) is { } l) LookDirection = l.LengthSquared() > 0f ? l.Normalized() : l;
    }

    /// <summary>
    /// A cutscene file read into a path: run in a recording state of its own (<c>CutsceneCamera::LoadScript</c> S 0078ac10, a
    /// fresh Lua thread with the <c>cutscene</c> library), no simulation reached. A Lua error is logged and the keys added before
    /// it stay.
    /// </summary>
    /// <param name="latin1">the converted Lua chunk (one byte per character)</param>
    /// <param name="chunkName">the file's name for messages</param>
    /// <param name="log">where errors go</param>
    public static CutscenePath Read(ReadOnlySpan<byte> latin1, string chunkName, Action<string> log)
    {
        var path = new CutscenePath();
        using var lua = LuaState.Create(LuaContext.Recording, LuaProfile.Original, null, log);
        lua.Install(new CutsceneLibrary(path));
        var r = lua.RunChunk(latin1, chunkName);
        if (!r.Ok && r.Error is { } e) log(e);
        return path;
    }
}

/// <summary>
/// The <c>cutscene</c> table a cutscene file calls (<c>CutsceneCamera::LoadScript</c> S 0078ac10; camera-input-cutscenes.md §3.7,
/// lua-runtime.md §3.8). Its four floats are read as the original's <c>Lua_ToFloat</c>.
/// </summary>
[LuaLibrary("cutscene")]
public sealed class CutsceneLibrary : LuaLibrary
{
    readonly CutscenePath path;

    /// <param name="path">the path the calls fill</param>
    public CutsceneLibrary(CutscenePath path) => this.path = path;

    /// <summary>
    /// <c>cutscene.addPosition(dt, x, y, z)</c> S 0078a5b0: an eye position <c>dt</c> seconds after the track's last key.
    /// </summary>
    [LuaFunction("addPosition", Class = BindingClass.Ui)]
    public LuaResult AddPosition(LuaArgs a)
    {
        path.Positions.Append(a.Float(0), new Vector3(a.Float(1), a.Float(2), a.Float(3)));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>cutscene.addLookAt(dt, x, y, z)</c> S 0078a660: a view direction <c>dt</c> seconds after the track's last key.
    /// </summary>
    [LuaFunction("addLookAt", Class = BindingClass.Ui)]
    public LuaResult AddLookAt(LuaArgs a)
    {
        path.LookDirections.Append(a.Float(0), new Vector3(a.Float(1), a.Float(2), a.Float(3)));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>cutscene.setRelative()</c> S 0078a640 (<see cref="CutscenePath.Relative"/>).
    /// </summary>
    [LuaFunction("setRelative", Class = BindingClass.Ui)]
    public LuaResult SetRelative(LuaArgs a)
    {
        path.Relative = true;
        return LuaResult.None;
    }

    /// <summary>
    /// <c>cutscene.createLoopAtEnd()</c> S 0078a6f0 (<see cref="CutscenePath.SetLoop"/>).
    /// </summary>
    [LuaFunction("createLoopAtEnd", Class = BindingClass.Ui)]
    public LuaResult CreateLoopAtEnd(LuaArgs a)
    {
        path.SetLoop();
        return LuaResult.None;
    }
}
