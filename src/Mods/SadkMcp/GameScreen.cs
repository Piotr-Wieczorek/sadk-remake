using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.FreeGame;
using Core.Game.Rendering.Hud;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace SadkMcp;

/// <summary>
/// What is on the screen, found in the scene tree by node type: core.game's match view (its tick driver <see cref="SimDriver"/> with the host, the build controller with the selection, the info box and the build menu, the game
/// screen's frame <see cref="HudFrame"/> with the goods bar, the statistics, the messages and the quest log, the end-of-game
/// dialog) and the free-game panel. These are public node types of core.game's client; the mod needs no other access to the
/// match. A node found once is kept until it leaves the tree.
/// </summary>
public sealed class GameScreen
{
    readonly SceneTree tree;
    readonly Dictionary<Type, Node> found = new();
    readonly HashSet<Type> missing = new();

    public GameScreen(SceneTree tree) => this.tree = tree;

    /// <summary>
    /// Forgets the misses of the last frame (nodes come and go between frames); found nodes are checked when asked for.
    /// </summary>
    public void Forget() => missing.Clear();

    /// <summary>
    /// The first node of the type in the tree (depth first), or null.
    /// </summary>
    public T? Find<T>() where T : Node
    {
        if (found.TryGetValue(typeof(T), out var n))
        {
            if (GodotObject.IsInstanceValid(n) && n.IsInsideTree()) return (T)n;
            found.Remove(typeof(T));
        }
        if (missing.Contains(typeof(T))) return null;
        var hit = Search<T>(tree.Root);
        if (hit is null) missing.Add(typeof(T));
        else found[typeof(T)] = hit;
        return hit;
    }

    static T? Search<T>(Node node) where T : Node
    {
        foreach (var child in node.GetChildren())
        {
            if (child is T t) return t;
            if (Search<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>
    /// The match's tick driver node, whose host runs the match; null outside a match or while it loads.
    /// </summary>
    /// <summary>
    /// The running match's context, as core.game hands it to the match's parts (<c>MatchParts.Register</c>): its roster, its
    /// map's facts and its questions of the world. Null without a match.
    /// </summary>
    public MatchContext? Context { get; set; }

    public SimDriver? Driver => Find<SimDriver>();

    public ISimHost? Host => Driver?.Host;

    public IWorldView? World => Host?.World;

    public BuildController? Build => Find<BuildController>();

    public HudFrame? Hud => Find<HudFrame>();

    public GameEndDialog? GameEnd => Find<GameEndDialog>();

    public FreeGamePanel? FreeGame => Find<FreeGamePanel>();

    public MatchView? Match => Find<MatchView>();

    /// <summary>
    /// The local player's slot (the selection's), −1 outside a match.
    /// </summary>
    public int Local => Build?.Selection.Local ?? -1;

    /// <summary>
    /// A match is on the screen and its world runs: the host, the build controller and the HUD exist.
    /// </summary>
    public bool InMatch => Context is not null && Host is not null && Build is not null && Hud is not null;
}
