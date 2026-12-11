using System.Text;
using System.Xml.Linq;
using Core.Game.Rendering;
using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// The environment of the map open in the editor (docs/remake/map-editor.md §3.3): the values and zones of
/// <c>world/environment.xml</c> as they stand, changed only through this class, every change one step of the editor's history
/// (<see cref="IHistoryStep"/>) that keeps the whole environment before and after it, so undo gives it back exactly. Without a
/// window: the map view follows <see cref="Changed"/> (<c>EnvironmentView</c>), Save writes <see cref="FileBytes"/>.
/// <para>
/// The step's grain (decided for version 2): one change of one value is a step, and changes of the same value of the same
/// target that follow each other within <see cref="MergeWindow"/> with nothing else kept in the history between them (a spin
/// box held, a colour dragged in the picker, a zone or the sun dragged over the map) stay one step.
/// </para>
/// <para>
/// The map without an environment of its own (no <c>world/environment.xml</c>) shows <c>local_enviroment.xml</c>'s default; it gets
/// a file of its own with its first change (<see cref="Own"/>), and undoing that change takes the file away again.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EnvironmentState
{
    /// <summary>
    /// The package path of a map's environment (docs/remake/assets.md §7).
    /// </summary>
    public const string FilePath = "world/environment.xml";

    /// <summary>
    /// How long after a change of a value a change of the same value still joins its step, in milliseconds.
    /// </summary>
    public const long MergeWindow = 1500;

    readonly EditHistory history;
    EnvironmentStep? last;
    string? lastKey;
    long lastTime;
    bool adding;

    /// <param name="history">the editor's history the changes go into</param>
    /// <param name="env">the environment as the map was opened with it (copied)</param>
    /// <param name="own">whether the map has an environment file of its own (else <paramref name="env"/> is the game's default)</param>
    public EnvironmentState(EditHistory history, EnvData env, bool own)
    {
        this.history = history;
        Env = env.Clone();
        Own = own;
        history.Changed += HistoryChanged;
    }

    /// <summary>
    /// The environment as it stands. Read it; change it only through <see cref="Change"/> and the other calls here (a step of
    /// the history keeps its copies, a change in place would go past it).
    /// </summary>
    public EnvData Env { get; private set; }

    /// <summary>
    /// Whether the map has an environment of its own: it had a file, or it was changed. Save writes the file only then.
    /// </summary>
    public bool Own { get; private set; }

    /// <summary>
    /// The environment changed (a change, an undo, a redo): what shows it follows.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The clock the merging of changes reads, in milliseconds (a test sets its own).
    /// </summary>
    public Func<long> Clock { get; set; } = () => System.Environment.TickCount64;

    /// <summary>
    /// Changes the environment as one step of the history: <paramref name="change"/> gets a copy to change; nothing is kept when
    /// it changes nothing. With a <paramref name="merge"/> key the change joins the last step when that one was this state's,
    /// had the same key, is still the last kept and was made within <see cref="MergeWindow"/>. True when something changed.
    /// </summary>
    /// <param name="name">the step's name (a text key or plain text)</param>
    /// <param name="change">the change, on a copy of the environment</param>
    /// <param name="merge">what the change is (the target and the value: <c>zone 2 fog</c>), or null for a step of its own</param>
    public bool Change(string name, Action<EnvData> change, string? merge = null)
    {
        var next = Env.Clone();
        change(next);
        return Put(name, next, merge);
    }

    /// <summary>
    /// Puts an environment in place of the one standing (a preset loaded), as one step.
    /// </summary>
    public bool Replace(string name, EnvData env) => Put(name, env.Clone(), null);

    /// <summary>
    /// The zones' API for the whole-map operations (Mirror map, Resize map; docs/remake/map-editor.md §3.4, §3.5): every zone
    /// handed to <paramref name="map"/>, which returns what becomes of it (none: it goes; one: moved, sized; more: copies), as
    /// one step of the history. The zones are copies; change them freely. Centres and radii are in the original's world axes
    /// (<see cref="ZoneSpace"/> converts from the map's vertices).
    /// </summary>
    public bool TransformZones(string name, Func<EnvSphere, IEnumerable<EnvSphere>> map) => Change(name, e =>
    {
        var zones = e.Spheres.ToList();
        e.Spheres.Clear();
        foreach (var z in zones) e.Spheres.AddRange(map(z));
    });

    /// <summary>
    /// Moves every zone's centre through <paramref name="centre"/> and multiplies its radii by <paramref name="radiusScale"/>, as
    /// one step (<see cref="TransformZones"/>): what a resize that stretches the map does to them.
    /// </summary>
    public bool MoveAndScaleZones(string name, Func<(float X, float Z), (float X, float Z)> centre, float radiusScale) =>
        TransformZones(name, z =>
        {
            (z.CentreX, z.CentreZ) = centre((z.CentreX, z.CentreZ));
            z.Inner *= radiusScale;
            z.Outer *= radiusScale;
            return [z];
        });

    /// <summary>
    /// The environment file's bytes as Save writes it (<see cref="FilePath"/>, <see cref="EnvData.ToXml"/>).
    /// </summary>
    public byte[] FileBytes() => Xml(Env.ToXml());

    /// <summary>
    /// The environment blended at a point in the original's axes (<see cref="MapEnvironment.Blend"/>): what the probe shows.
    /// </summary>
    public EnvValues At(float x, float z) => MapEnvironment.Blend(Env, x, z);

    /// <summary>
    /// An environment element's file bytes, as Save writes them (indented, UTF-8 without a byte order mark, <c>\n</c> line ends).
    /// </summary>
    public static byte[] Xml(XElement e)
    {
        var settings = new System.Xml.XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, settings)) new XDocument(e).Save(w);
        return ms.ToArray();
    }

    bool Put(string name, EnvData next, string? merge)
    {
        if (XNode.DeepEquals(next.ToXml(), Env.ToXml())) return false;
        long now = Clock();
        var after = new Snapshot(next.Clone(), true);
        if (merge is not null && last is { Undone: false } step && lastKey == merge && now - lastTime <= MergeWindow)
        {
            step.After = after;
            Take(after);
        }
        else
        {
            var before = new Snapshot(Env.Clone(), Own);
            Take(after);
            last = new EnvironmentStep(this, name, before, after);
            adding = true;
            try { history.Add(last); }
            finally { adding = false; }
            lastKey = merge;
        }
        lastTime = now;
        return true;
    }

    // any other entry kept, undone or redone ends the merging
    void HistoryChanged()
    {
        if (adding) return;
        last = null;
        lastKey = null;
    }

    void Take(Snapshot s)
    {
        Env = s.Env.Clone();
        Own = s.Own;
        Changed?.Invoke();
    }

    readonly record struct Snapshot(EnvData Env, bool Own);

    sealed class EnvironmentStep(EnvironmentState state, string name, Snapshot before, Snapshot after) : IHistoryStep
    {
        public Snapshot After { get; set; } = after;
        public bool Undone { get; private set; }
        public string Name => name;
        public long Bytes => 256 + 2 * 160L * (before.Env.Spheres.Count + After.Env.Spheres.Count);

        public void Undo()
        {
            Undone = true;
            state.Take(before);
        }

        public void Redo()
        {
            Undone = false;
            state.Take(After);
        }
    }
}

/// <summary>
/// Where the environment's zones lie (docs/remake/map-editor.md §3.3): their centres are in the original's world axes (x, z =
/// Godot's x, −z; <c>EnvSphere</c> +0x34), which a map's vertex lattice maps to by its origin and steps
/// (<see cref="MapGeometry"/>). The whole-map operations work in vertices and convert with these.
/// </summary>
[ModApi(Since = "0.3")]
public static class ZoneSpace
{
    /// <summary>
    /// A point in the original's axes as a vertex position on the lattice (fractional; the odd rows' half step left out, as a
    /// continuous position has none).
    /// </summary>
    public static (float X, float Y) ToVertex(MapGeometry g, float x, float z) => ((x - g.OriginX) / g.StepX, (z - g.OriginZ) / g.StepZ);

    /// <summary>
    /// A vertex position (fractional) as a point in the original's axes; the inverse of <see cref="ToVertex"/>.
    /// </summary>
    public static (float X, float Z) FromVertex(MapGeometry g, float vx, float vy) => (g.OriginX + vx * g.StepX, g.OriginZ + vy * g.StepZ);

    /// <summary>
    /// A Godot position as a point in the original's axes.
    /// </summary>
    public static (float X, float Z) FromGodot(Godot.Vector3 at) => (at.X, -at.Z);
}
