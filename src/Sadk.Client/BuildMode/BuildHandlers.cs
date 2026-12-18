using Core.Game.Village;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build mode's intents (docs/remake/mods.md §11a.2): how its keys and its menu reach the match, and how a test or an
/// unattended run drives it.
/// <list type="bullet">
/// <item><description><c>core.game.build {type, x, y}</c>: submits <see cref="PlaceBuilding"/> (<c>0x20002</c>) for the local
/// player: <c>type</c> is the building type's original id. The way the menu's buttons send.</description></item>
/// <item><description><c>core.game.infomap</c>: info-map mode on or off (space).</description></item>
/// <item><description><c>core.game.infomap.productivity</c>, <c>core.game.infomap.military</c>: the overlay layers 0 and 1
/// on or off (<c>btInfoMap2</c>, <c>btInfoMap3</c>).</description></item>
/// <item><description><c>core.game.buildmenu {x?, y?}</c>: with a cell, a left click on it (the build menu opens there when
/// something fits); without one, the menu opens type first (B).</description></item>
/// </list>
/// <code><![CDATA[
/// "--emit=core.game.match?map=MP_2P_steinfjord;core.game.infomap;core.game.buildmenu?x=40&y=60" --shot-after=15 --shot=menu.png
/// ]]></code>
/// </summary>
public sealed class BuildHandlers
{
    readonly CurrentMatch match;

    public BuildHandlers(CurrentMatch match) => this.match = match;

    /// <summary>
    /// The match's build mode, bound by its installer while the match runs.
    /// </summary>
    internal MatchBinding<BuildController> Build { get; } = new();

    /// <summary>
    /// Sends the placement command, as the original's <c>nGame::System::SendPlaceBuilding</c> S 007818b0 queues it.
    /// </summary>
    [Handler("core.game.build")]
    void Place(BuildParams p)
    {
        if (match.Host is not { } host) return;
        var result = host.Submit(p.Command());
        GD.Print($"core.game.build: type {p.Type} at ({p.X}, {p.Y}): {result}");
    }

    [Handler("core.game.infomap")]
    void InfoMap() => Build.Target?.ToggleInfoMap();

    [Handler(BuildController.ProductivityAction)]
    void Productivity() => Build.Target?.ToggleInfoLayer(InfoMaps.InfoMapRules.Productivity);

    [Handler(BuildController.MilitaryAction)]
    void Military() => Build.Target?.ToggleInfoLayer(InfoMaps.InfoMapRules.Military);

    [Handler("core.game.buildmenu")]
    void Menu(BuildMenuParams p)
    {
        if (Build.Target is not { } b) return;
        if (p.X >= 0 && p.Y >= 0)
        {
            b.Click(new MapPos(p.X, p.Y), () =>
                GD.Print($"core.game.buildmenu: click at ({p.X}, {p.Y}): mode {b.Mode}, menu {(b.Menu.Visible ? "open" : "closed")}"));
        }
        else b.OpenTypeFirst();
    }
}

/// <summary>
/// A building to place: the type's id and the anchor cell.
/// </summary>
public sealed record BuildParams(int Type, int X, int Y)
{
    /// <summary>
    /// What a menu button sends for a cell, or null when the original sends nothing: the ids 0 and −1, which
    /// <c>InfoBoxCreateBuilding::OnChildClicked</c> S 006340b0 ignores (it tests the button's id against 0 and −1).
    /// </summary>
    public static BuildParams? For(BuildMenuEntry entry, MapPos cell) =>
        entry.Entry.Id is var id && id != 0 && id != -1 ? new BuildParams(id, cell.X, cell.Y) : null;

    /// <summary>
    /// The command: <c>0x20002</c> with the type id and the cell (<c>Event3Integer</c>, game-commands.md §3.4).
    /// </summary>
    public PlaceBuilding Command() => new(Type, X, Y);
}

/// <summary>
/// Where the build menu opens: a cell, or none (−1) for the type-first menu.
/// </summary>
public sealed record BuildMenuParams(int X = -1, int Y = -1);
