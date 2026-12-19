using Core.Game.Rendering.Selection;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;

namespace WarehouseBanMod;

/// <summary>
/// The client part of the refusing warehouse: the store box's ware buttons get a third state (<see cref="RefusalBox"/>).
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx) => RefusalBox.Register(ctx.Registrar);

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// What the store box knows of the refusals, read with the box's content on the thread that holds the world
/// (<see cref="RefusalBox.Read"/>): the selected store and its refused wares.
/// </summary>
public sealed class RefusalsShown
{
    /// <summary>
    /// The selected store, none when the selection is no building or the world has no refusals.
    /// </summary>
    public EntityId Depot { get; set; } = EntityId.None;

    /// <summary>
    /// The wares of the box's list the store refuses.
    /// </summary>
    public HashSet<RegistryEntry> Refused { get; } = new();
}

/// <summary>
/// The store box with refusals (an extension of core.game's box with a reader of its content,
/// <see cref="InfoBoxes.Extensions"/>): a ware's button cycles off → pulled in (the original's collection flag,
/// <c>ToggleGoodFlag</c>) → refused (<see cref="Forbid"/>) → off, and a refused ware shows the original's
/// <c>goodNotAvailable</c> icon (<see cref="GoodSlot.NotAvailable"/>). The castle's soldier lists keep the original's click.
/// </summary>
public sealed class RefusalBox : InfoBoxExtension
{
    /// <summary>
    /// The list member of the wares (<c>menuingame.xml</c> <c>infoboxDepot</c>).
    /// </summary>
    public const string Wares = "goods";

    /// <summary>
    /// Registers the extension of the store box and the reader of its content.
    /// </summary>
    public static void Register(Sadk.Engine.Mods.Registrar to) =>
        to.Register(InfoBoxes.Extensions, "warehouseban.refusals", new BoxExtension(SelectionKind.Depot, _ => new RefusalBox(), Read));

    /// <summary>
    /// The content's reader, on the thread that holds the world: the refused wares of the selected store, each marked not
    /// available in the box's list.
    /// </summary>
    [ReadsWorld]
    public static void Read(IWorldView world, SelectionTarget target, int local, BoxContent content)
    {
        var shown = content.Extra<RefusalsShown>();
        shown.Refused.Clear();
        shown.Depot = EntityId.None;
        if (world.View<IBansView>() is not { } bans || target.Kind != GameSelection.Building || content is not DepotBoxContent store) return;
        shown.Depot = target.Id;
        for (int i = 0; i < store.List.Count; i++)
            if (store.List[i].Good is { } good && bans.Forbids(target.Id, good))
            {
                shown.Refused.Add(good);
                store.SetSlot(i, store.List[i] with { NotAvailable = true });
            }
    }

    /// <summary>
    /// The ware's next state: pulled in → refused, refused → off (the command <see cref="Forbid"/>); off → pulled in is the
    /// box's own toggle (false: the click is not taken).
    /// </summary>
    public override bool GoodClicked(string list, RegistryEntry good)
    {
        var shown = Part.Shown.Extra<RefusalsShown>();
        var depot = shown.Depot;
        if (list != Wares || !depot.IsValid || Part is not DepotBoxPart store) return false;
        if (shown.Refused.Contains(good)) Part.Selection?.Send(new Forbid(depot.Value, good.Id, false));
        else if (store.Flags.TryGetValue(good, out bool on) && on) Part.Selection?.Send(new Forbid(depot.Value, good.Id, true));
        else return false;
        return true;
    }
}
