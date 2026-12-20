using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace SelectionMod;

/// <summary>
/// A mod's own info box and actions (mods.md §14.3): the box <c>selectionmod.cutter</c> for the local player's wood cutters,
/// chosen by the mod's layer of <c>selection.box</c> over the original's rule (<see cref="CutterBox"/>), built from the default
/// box's element with a part of its own; its action <c>selectionmod.toggle</c>, which sends core.game's typed production toggle;
/// and the same action added to the base game's store box.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public const string Box = "selectionmod.cutter";
    public const string Toggle = "selectionmod.toggle";

    public void OnLoad(ModContext ctx)
    {
        ctx.Register<IInfoBox>(InfoBoxes.Registry, Box, new InfoBox(Box, "infoboxBuildingDefault", () => new CutterPart())
        {
            Members = new BoxMember[] { new("contWorker", "picture", null), new("worker", "goodbutton", "contWorker") },
            ActionsOf = _ => new[] { GameActions.BuildingDestroy, Toggle, null, null },
        });
        SelectionActions.Add(ctx.Registrar, new SelectionAction(Toggle)
        {
            Tooltip = "!PRODUCTION PAUSE",
            Icon = (6, 1),
            Availability = s => s.World.TryGet<IBuildingView>(s.Target.Id, out _) ? (true, 0) : (false, 1),
            Command = s => new ToggleProduction(s.Target.Id.Value),
        }, SelectionKind.Depot);
    }

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// The mod's layer of <c>selection.box</c>: the local player's wood cutters open the mod's box, every other selection what the
/// rule below says. With both constructors it wraps the rule below it, and alone in a set (one without core.game's client code,
/// a test) it stands over the base game's rule itself.
/// </summary>
[SlotImplementation]
public sealed class CutterBox : SelectionBoxLayer
{
    public CutterBox() : base(new CoreGameSelectionBox()) { }

    public CutterBox(ISelectionBoxRule below) : base(below) { }

    public override string? Box(in SelectionBoxQuery q) =>
        q.Target.Kind == GameSelection.Building && q.World.TryGet<IBuildingView>(q.Target.Id, out var b) && b.Owner == q.Local
        && b.Type?.Key == "woodCutter" ? ClientEntry.Box : base.Box(q);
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
