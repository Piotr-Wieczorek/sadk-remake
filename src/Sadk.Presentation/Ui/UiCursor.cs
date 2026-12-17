using System.Globalization;
using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The mouse cursor's pictures (<c>nUi::Cursor</c>, ingame-ui.md §3.2.4): the cursors of <c>cursors.xml</c> as the device's
/// hardware cursor, one selected at a time, an animated one stepped every frame.
/// <list type="bullet">
/// <item><description>Loading (<c>Cursor::LoadFromXml</c> S 00493190): <c>cursor0</c>, <c>cursor1</c>, … up to the first
/// missing index. Each (<c>StyleData::LoadCursorFromXml</c> S 00492d80) has <c>animated</c> (false when absent),
/// <c>fps</c> (an integer; the frame lasts 1 / fps seconds), <c>hotSpot</c> (two integers, 0 0 when absent) and either one
/// picture <c>name</c> or the frames <c>name0</c>, <c>name1</c>, … up to the first missing one. The shipped file: 0 the main
/// cursor, 1 the clock (8 frames, 5 fps), 2 the main cursor again, 3 the house (loaded, never selected by the
/// original's code).</description></item>
/// <item><description>Selecting (<c>Cursor::SelectCursor</c> S 00492960): only a different index changes anything; the new
/// entry starts at its first frame with its animation time at 0. The original selects 0 when the cursor is made
/// (S 00492be0) and when the main menu is shown (<c>Main::Activate</c> S 005deee0); 1 while the world is built
/// (<c>Game::OnEnter</c> S 005eed00, 0 after it), while a save is written (<c>GameFile_Save</c> S 005aa260) and while one is
/// read (S 005ab180); 2 or 0 by the world hover (<c>UpdateWorldHoverTooltip</c> S 005ef740, <see cref="UiCursors.OwnObject"/>).</description></item>
/// <item><description>Every frame (<c>Cursor::Update</c> S 00492370 → <c>StyleData::UpdateAnimation</c> S 00492260): an
/// animated entry adds the frame's seconds to its time, steps its frame by the whole frame durations in it (modulo the
/// frame count) and keeps the rest.</description></item>
/// </list>
/// The file is read from the mod set's files (<see cref="File"/>), so a mod replaces or extends the pictures; a mod selects a
/// cursor of its own through <see cref="Select"/>. With <see cref="InterfaceSettings.OriginalCursor"/> off the system's cursor
/// is shown instead (the remake's setting).
/// <para>
/// Not built: the splash's selection (<c>Splash::Update</c> S 0060c5a0: the remake has no logo sequence); the cursor's own
/// visibility (<c>Cursor::Show</c>, <c>+0x70</c>, applied through <c>ShowHWCursor</c> S 004d69d0; the remake's camera and input
/// hide the mouse through Godot's mouse mode); the wheel delta's decay in <c>Cursor::Update</c> (halved every 83 ms, zero below
/// 0.0001), which belongs to the input, not the picture.
/// </para>
/// </summary>
[ModApi]
public sealed partial class UiCursor : Node
{
    /// <summary>
    /// The cursors' file (<c>nUi::Cursor::ctor</c> S 00492be0: <c>cursors.xml</c> of the layout folder).
    /// </summary>
    public const string File = "game/ui/layout/cursors.xml";

    sealed class Entry(UiCursorDef def)
    {
        public readonly UiCursorDef Def = def;
        public readonly List<Image> Frames = new();
        public float Elapsed;
        public int Frame;
    }

    readonly List<Entry> entries = new();
    int current = -1;
    Image? applied;
    float appliedScale = 1;
    // the pictures at UiScale.CursorScale, made once per picture while the scale stays
    readonly Dictionary<Image, Image> scaled = new(ReferenceEqualityComparer.Instance);
    float scaledAt = 1;

    /// <summary>
    /// The selected cursor's index, −1 before the first selection.
    /// </summary>
    public int Selected => current;

    /// <summary>
    /// The number of cursors the file gave.
    /// </summary>
    public int Count => entries.Count;

    public UiCursor() => Name = "Cursor";

    public override void _EnterTree()
    {
        UiCursors.Current = this;
        InterfaceSettings.Current.Changed += Apply;
        UiScale.Changed += Apply;
    }

    public override void _ExitTree()
    {
        InterfaceSettings.Current.Changed -= Apply;
        UiScale.Changed -= Apply;
        if (UiCursors.Current == this) UiCursors.Current = null;
        Input.SetCustomMouseCursor(null);
    }

    /// <summary>
    /// Reads the cursors of a loaded mod set (<c>Cursor::LoadFromXml</c> S 00493190) and selects the main cursor, as the
    /// original's constructor does (S 00492be0); a cursor already selected stays selected.
    /// </summary>
    public void Use(VirtualFileSystem vfs, AssetCache assets, Sadk.Engine.Registry.Registry registry, PresentationDocuments? documents)
    {
        var rc = new RenderContext(vfs, assets, registry, documents);
        entries.Clear();
        if (rc.Document(File)?.Root is { } root)
        {
            foreach (var def in UiCursorDef.ReadFile(root)) entries.Add(Load(def, rc));
            GD.Print($"cursors: {entries.Count} cursors, {entries.Sum(e => e.Frames.Count)} of {entries.Sum(e => e.Def.Frames.Count)} pictures loaded");
        }
        else GD.PrintErr($"{File}: not found; the system's cursor is shown");
        int keep = current < 0 ? UiCursors.Main : current;
        current = -1;
        Select(keep);
    }

    /// <summary>
    /// No cursors (the mod set unloads): the system's cursor until the next set brings its own.
    /// </summary>
    public void Release()
    {
        entries.Clear();
        scaled.Clear();
        applied = null;
        Input.SetCustomMouseCursor(null);
    }

    /// <summary>
    /// Selects a cursor (<c>Cursor::SelectCursor</c> S 00492960): a different index starts that cursor at its first frame;
    /// the same index changes nothing. An index the file does not have shows the system's cursor (the original's range
    /// check would stop the program).
    /// </summary>
    public void Select(int index)
    {
        if (index == current) return;
        current = index;
        if (index >= 0 && index < entries.Count)
        {
            entries[index].Frame = 0;
            entries[index].Elapsed = 0;
        }
        Apply();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (current < 0 || current >= entries.Count) return;
        var e = entries[current];
        if (!e.Def.Animated || e.Frames.Count == 0) return;
        int before = e.Frame;
        (e.Frame, e.Elapsed) = UiCursorDef.Step(e.Frame, e.Elapsed, (float)delta, e.Frames.Count, e.Def.FrameDuration);
        if (e.Frame != before) Apply();
    }

    void Apply()
    {
        Image? picture = null;
        Vector2 hotSpot = default;
        if (InterfaceSettings.Current.OriginalCursor && current >= 0 && current < entries.Count && entries[current] is { Frames.Count: > 0 } e)
        {
            picture = e.Frames[Math.Clamp(e.Frame, 0, e.Frames.Count - 1)];
            hotSpot = new Vector2(e.Def.HotSpotX, e.Def.HotSpotY);
        }
        float scale = UiScale.CursorScale;
        if (ReferenceEquals(picture, applied) && scale == appliedScale) return;
        applied = picture;
        appliedScale = scale;
        // the remake's: the picture as large as the interface (Windows' display scaling, a chosen interface size); Godot draws a
        // custom cursor at its pixels, at most 256 × 256
        if (picture is not null && !Mathf.IsEqualApprox(scale, 1))
        {
            if (scale != scaledAt) { scaled.Clear(); scaledAt = scale; }
            int w = Math.Clamp((int)MathF.Round(picture.GetWidth() * scale), 1, 256);
            int h = Math.Clamp((int)MathF.Round(picture.GetHeight() * scale), 1, 256);
            if (!scaled.TryGetValue(picture, out var large))
            {
                large = (Image)picture.Duplicate();
                large.Resize(w, h, Image.Interpolation.Bilinear);
                scaled[picture] = large;
            }
            hotSpot = new Vector2(hotSpot.X * w / picture.GetWidth(), hotSpot.Y * h / picture.GetHeight());
            picture = large;
        }
        // the original's hardware cursor is one picture everywhere, also over a text field
        Input.SetCustomMouseCursor(picture, Input.CursorShape.Arrow, hotSpot);
        Input.SetCustomMouseCursor(picture, Input.CursorShape.Ibeam, hotSpot);
    }

    static Entry Load(UiCursorDef def, RenderContext rc)
    {
        var entry = new Entry(def);
        foreach (var name in def.Frames)
        {
            if (rc.Texture(name)?.GetImage() is not { } image) continue;
            // a cursor picture must be uncompressed (Godot's custom cursor); the converted pictures may be block compressed
            if (image.IsCompressed()) image.Decompress();
            entry.Frames.Add(image);
        }
        return entry;
    }
}

/// <summary>
/// One cursor of <c>cursors.xml</c> as the file gives it (<c>nUi::StyleData::LoadCursorFromXml</c> S 00492d80): its pictures
/// (original references, <c>[data]\gfx\…</c>), its hot spot in pixels and, when animated, the frame duration.
/// </summary>
/// <param name="Frames">the pictures: <c>name</c>, or for an animated cursor <c>name0</c>, <c>name1</c>, … up to the first missing</param>
/// <param name="HotSpotX">the first number of <c>hotSpot</c> (0 when absent)</param>
/// <param name="HotSpotY">the second number of <c>hotSpot</c> (0 when absent)</param>
/// <param name="Animated"><c>animated</c> (false when absent)</param>
/// <param name="FrameDuration">1 / <c>fps</c> in seconds for an animated cursor (<c>fps</c> read as an integer); 0 without one</param>
[ModApi]
public sealed record UiCursorDef(IReadOnlyList<string> Frames, int HotSpotX, int HotSpotY, bool Animated, float FrameDuration)
{
    /// <summary>
    /// The cursors of the file's root (<c>nUi::Cursor::LoadFromXml</c> S 00493190): <c>cursor0</c>, <c>cursor1</c>, … up to the
    /// first missing index.
    /// </summary>
    public static IReadOnlyList<UiCursorDef> ReadFile(XElement root)
    {
        var list = new List<UiCursorDef>();
        for (int i = 0; root.Element("cursor" + i.ToString(CultureInfo.InvariantCulture)) is { } e; i++) list.Add(Read(e));
        return list;
    }

    /// <summary>
    /// One cursor element (S 00492d80).
    /// </summary>
    public static UiCursorDef Read(XElement e)
    {
        bool animated = string.Equals((string?)e.Attribute("animated"), "true", StringComparison.OrdinalIgnoreCase);
        float duration = animated && int.TryParse((string?)e.Attribute("fps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fps) && fps != 0
            ? 1f / fps : 0f;
        var h = UiLayout.Numbers((string?)e.Attribute("hotSpot"));
        var frames = new List<string>();
        if (!animated)
        {
            if ((string?)e.Attribute("name") is { } name) frames.Add(name);
        }
        else
            for (int i = 0; (string?)e.Attribute("name" + i.ToString(CultureInfo.InvariantCulture)) is { } name; i++) frames.Add(name);
        return new UiCursorDef(frames, h.Length == 2 ? (int)h[0] : 0, h.Length == 2 ? (int)h[1] : 0, animated, duration);
    }

    /// <summary>
    /// One frame's step of an animated cursor (<c>nUi::StyleData::UpdateAnimation</c> S 00492260): the frame's seconds are added
    /// to the cursor's time, the whole frame durations in it step the frame (modulo the frame count), the rest is kept
    /// [inferred: the truncated quotient of the time by the frame duration, read through the x87 stack].
    /// </summary>
    /// <returns>the new frame and time</returns>
    public static (int Frame, float Elapsed) Step(int frame, float elapsed, float delta, int count, float frameDuration)
    {
        if (count <= 0 || frameDuration <= 0) return (frame, elapsed);
        elapsed += delta;
        int whole = (int)(elapsed / frameDuration);
        return ((frame + whole) % count, elapsed - whole * frameDuration);
    }
}

/// <summary>
/// The run's mouse cursor for the code that selects one (the menus, the match's load and hover, the save and the load; a
/// mod's mode): the indices of <c>cursors.xml</c> (<see cref="UiCursor"/>). Calls without a cursor (runs without Godot, tests)
/// do nothing.
/// </summary>
[ModApi]
public static class UiCursors
{
    /// <summary>
    /// The main cursor: the menus, and the world where no own object is under the mouse.
    /// </summary>
    public const int Main = 0;

    /// <summary>
    /// The busy cursor (the shipped clock): while the world is built, a save written or read.
    /// </summary>
    public const int Busy = 1;

    /// <summary>
    /// The cursor over an own object (S 005ef740: the local player's flag on the cursor cell, a building, the local player's
    /// ship); the shipped file gives it the main cursor's picture.
    /// </summary>
    public const int OwnObject = 2;

    /// <summary>
    /// The run's cursor (null before the host made it, and in runs without Godot).
    /// </summary>
    public static UiCursor? Current { get; internal set; }

    /// <summary>
    /// Selects a cursor (<see cref="UiCursor.Select"/>), when there is one.
    /// </summary>
    public static void Select(int index) => Current?.Select(index);

    /// <summary>
    /// Shows the busy cursor until the returned handle is disposed, then the cursor selected before: the save's and the
    /// load's bracket (S 005aa260, S 005ab180) and the world's build (<c>Game::OnEnter</c> S 005eed00), which select 1 and
    /// then 0; in a match the world hover selects again in the next frame.
    /// </summary>
    public static IDisposable BusyWhile()
    {
        if (Current is not { } c) return Nothing.Instance;
        int before = c.Selected;
        c.Select(Busy);
        return new Restore(before < 0 ? Main : before);
    }

    sealed class Restore(int index) : IDisposable
    {
        bool done;

        public void Dispose()
        {
            if (done) return;
            done = true;
            Current?.Select(index);
        }
    }

    sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();
        public void Dispose() { }
    }
}
