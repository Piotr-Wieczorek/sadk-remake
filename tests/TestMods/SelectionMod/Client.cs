using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace SelectionMod;

/// <summary>
/// A mod's own info box and actions (mods.md §14.3): the box <c>selectionmod.cutter</c> for the local player's wood cutters,
/// chosen by the mod's rule in front of the original's, built from the default box's element with a part of its own; its action
/// <c>selectionmod.toggle</c>, which sends core.game's typed production toggle; and the same action added to the base game's
/// store box.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public const string Box = "selectionmod.cutter";
    public const string Toggle = "selectionmod.toggle";

    public void OnLoad(ModContext ctx)
    {
        ctx.Own(InfoBoxes.Register(new InfoBox(Box, "infoboxBuildingDefault", () => new CutterPart())
        {
            Members = new BoxMember[] { new("contWorker", "picture", null), new("worker", "goodbutton", "contWorker") },
            ActionsOf = _ => new[] { GameActions.BuildingDestroy, Toggle, null, null },
        }));
        ctx.Own(InfoBoxes.RegisterChoice((world, local, target) =>
            target.Kind == GameSelection.Building && world.TryGet<IBuildingView>(target.Id, out var b) && b.Owner == local
            && b.Type?.Key == "woodCutter" ? Box : null));
        ctx.Own(SelectionActions.Register(new SelectionAction(Toggle)
        {
            Tooltip = "!PRODUCTION PAUSE",
            Icon = (6, 1),
            Availability = s => s.World.TryGet<IBuildingView>(s.Target.Id, out _) ? (true, 0) : (false, 1),
            Command = s => new ToggleProduction(s.Target.Id.Value),
        }));
        ctx.Own(SelectionActions.AddToBox(SelectionKind.Depot, Toggle));
    }

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// The cutter box's content, read on the thread that holds the world: the building's headline and its open requests.
/// </summary>
public sealed class CutterShown : BoxContent
{
    public int Requests { get; private set; }

    public override bool HeadlineFromBuilding => true;

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        Requests = world.TryGet<IBuildingView>(target.Id, out var b) ? b.Requests.Count : 0;
    }
}

/// <summary>
/// The cutter box's shown part: it shows its content (<see cref="CutterShown"/>).
/// </summary>
public sealed class CutterPart : InfoBoxPart<CutterShown>
{
    public int Requests => Shown.Requests;
}
