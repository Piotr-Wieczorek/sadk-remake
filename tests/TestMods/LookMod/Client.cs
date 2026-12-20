using Core.Game.Map;
using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Selection;
using Sadk.Presentation.Audio;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace LookMod;

/// <summary>
/// One entry of each registry of the look opened in 0.4 and one layer of a selection rule:
/// <list type="bullet">
/// <item><description>a message kind (<see cref="MessageKinds.Registry"/>) for the type 9, with the letter's icon and the
/// military's sound and minimap symbol, at the filter's eighth entry;</description></item>
/// <item><description>a map script interface handler (<see cref="ScriptUiHandlers.Registry"/>) <c>lookmod.ping</c>, which posts a
/// message of that kind;</description></item>
/// <item><description>a hover tip source (<see cref="HoverTips.Registry"/>) before the flag's: an own flag on the cursor cell is
/// named <c>!lookmod.flag</c>;</description></item>
/// <item><description>the mine class's look (<see cref="PlotLooks.Registry"/>) replaced: a mine falls in the large dust;</description></item>
/// <item><description>a layer of <c>selection.actions</c> (<see cref="NoDestroyOnStores"/>).</description></item>
/// </list>
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public const int Kind = 9;
    public const string Kind9 = "lookmod.message.ping", Ping = "lookmod.ping", Hover = "lookmod.hover.flag", FlagText = "!lookmod.flag";

    public void OnLoad(ModContext ctx)
    {
        ctx.Register(MessageKinds.Registry, Kind9, new MessageKind(Kind)
        {
            Icon = MessageKinds.IconAt(0), Sound = UiSounds.Message1, MinimapSymbol = 1, FilterEntry = 7,
        });
        ctx.Register<ScriptUiHandler>(ScriptUiHandlers.Registry, Ping, static (ui, u, _) => ui.Post(u.Text(0), Kind, MapPos.None));
        ctx.Register<HoverTipSource>(HoverTips.Registry, Hover, FlagTip, before: HoverTips.Flag);
        ctx.Register(PlotLooks.Registry, PlacementClassNames.Mine,
            new PlotLook { Tab = 3, Icon = 3, HelpKey = "!Infobox_Mine_Help", Dust = "DemolitionDust" });
    }

    public void OnUnload(ModContext ctx) { }

    // the mod's hover tip: an own flag on the cursor cell, read on the thread that holds the world
    [ReadsWorld]
    static HoverTip? FlagTip(in HoverTipQuery q) =>
        q.World.Map is { } map && map.InMap(q.Cell) && map.ObjectAt(q.Cell, CellLayer.Flag) is { IsValid: true } flag
        && q.World.TryGet<IFlagView>(flag, out var f) && f.Owner == q.Local ? new HoverTip(q.Text(FlagText), true, EntityId.None) : null;
}

/// <summary>
/// A layer of <c>selection.actions</c>: the store box (<see cref="SelectionKind.Depot"/>) hides its destroy button, every other
/// box keeps what the rule below says. Alone in a set (one without core.game's client code, a test) it stands over the base
/// game's rule itself.
/// </summary>
[SlotImplementation]
public sealed class NoDestroyOnStores : SelectionActionsLayer
{
    public NoDestroyOnStores() : base(new CoreGameSelectionActions()) { }

    public NoDestroyOnStores(ISelectionActionsRule below) : base(below) { }

    public override IReadOnlyList<string?> Actions(in SelectionActionsQuery q)
    {
        var below = base.Actions(q);
        if (q.Box != SelectionKind.Depot) return below;
        var actions = below.ToArray();
        for (int i = 0; i < actions.Length; i++)
            if (actions[i] == GameActions.BuildingDestroy) actions[i] = null;
        return actions;
    }
}
