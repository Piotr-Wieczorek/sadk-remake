using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

// pure wiring at assembly level: at the start, the screen with map "start"
[assembly: On("engine.start", Id = "intentmod.boot", Emit = "intentmod.screen", Set = new[] { "map=start" })]

namespace IntentMod;

/// <summary>
/// Every attribute of the intent system once, for the tests (docs/remake/mods.md §11a). Views are strings: the tests
/// run without Godot.
/// </summary>
public sealed class Entry : IMod
{
    public int Count { get; private set; }
    public List<string> Seen { get; } = new();

    public void OnLoad(ModContext ctx) { }

    [Handler("intentmod.count")]
    void Add(CountParams p) => Count += p.By;

    [Handler("intentmod.note")]
    void Note(Intent i) => Seen.Add(i.ToString());

    /// <summary>
    /// A listener with code: a won round leads to the screen "won".
    /// </summary>
    [On("intentmod.done", Id = "intentmod.afterDone", When = "ok=true")]
    static Intent AfterDone(Done d) => Intent.Of("intentmod.screen", ("map", d.Score > 10 ? "won big" : "won"));

    /// <summary>
    /// A listener that only runs code.
    /// </summary>
    [On("intentmod.done")]
    void Log(Intent e) => Seen.Add("done " + e.Bool("ok"));
}

public sealed record CountParams(int By = 1);

public sealed record ScreenParams(string Map, bool FromMatch = false);

[Event("intentmod.done")]
public sealed record Done(bool Ok, int Score = 0);

[Mode("intentmod.screen")]
public sealed class ScreenMode : Mode<ScreenParams>
{
    readonly Entry entry;
    public ScreenMode(Entry entry) => this.entry = entry;

    protected override object? Enter(ScreenParams p)
    {
        entry.Seen.Add($"enter {p.Map}{(p.FromMatch ? " from match" : "")}");
        return $"screen:{p.Map}";
    }

    public override void Exit() => entry.Seen.Add("exit screen");
}

[Mode("intentmod.altscreen")]
public sealed class AltScreen : Mode<ScreenParams>
{
    protected override object? Enter(ScreenParams p) => $"alt:{p.Map}";
}

/// <summary>
/// Declared in the tests' intents.xml with class= (the XML form binding C# code).
/// </summary>
public sealed class XmlMode : Mode
{
    public override object? Enter(Intent intent) => $"xml:{intent.String("title")}";
}

[Overlay("intentmod.panel")]
public sealed class Panel : Overlay<PanelParams>
{
    readonly Entry entry;
    public Panel(Entry entry) => this.entry = entry;

    protected override object? Open(PanelParams p) { entry.Seen.Add($"open {p.Title}"); return $"panel:{p.Title}"; }
    protected override void Reopen(PanelParams p) => entry.Seen.Add($"reopen {p.Title}");
    public override void Closed() => entry.Seen.Add("closed panel");

    public void CloseSelf() => Close();
}

public sealed record PanelParams(string Title = "");

[Overlay("intentmod.sticky", Keep = true, Modal = true)]
public sealed class Sticky : Overlay
{
    public override object? Open(Intent intent) => "sticky";
}

[Mode("intentmod.broken")]
public sealed class Broken : Mode
{
    public override object? Enter(Intent intent) => throw new InvalidOperationException("broken on purpose");
}
