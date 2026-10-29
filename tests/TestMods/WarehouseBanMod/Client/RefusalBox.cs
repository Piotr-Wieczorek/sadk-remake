using Core.Game.Rendering.Selection;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace WarehouseBanMod;

/// <summary>
/// The client part of the refusing warehouse (idea 2): the store box's ware buttons get a third state (<see cref="RefusalBox"/>).
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx) => ctx.Own(RefusalBox.Register());

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// The store box with refusals (an extension of core.game's box, <see cref="InfoBoxes.Extend"/>): a ware's button cycles off →
/// pulled in (the original's collection flag, <c>ToggleGoodFlag</c>) → refused (<see cref="Forbid"/>) → off, and a refused ware
/// shows the original's <c>goodNotAvailable</c> icon (<see cref="GoodSlot.NotAvailable"/>). The castle's soldier lists keep the
/// original's click.
/// </summary>
public sealed class RefusalBox : InfoBoxExtension
{
    /// <summary>
    /// The list member of the wares (<c>menuingame.xml</c> <c>infoboxDepot</c>).
    /// </summary>
    public const string Wares = "goods";

    IBansView? bans;
    EntityId depot = EntityId.None;

    /// <summary>
    /// Registers the extension of the store box.
    /// </summary>
    public static IDisposable Register() => InfoBoxes.Extend(SelectionKind.Depot, _ => new RefusalBox());

    public override void Update(IWorldView world, SelectionTarget target, int local)
    {
        bans = world.View<IBansView>();
        depot = target.Kind == GameSelection.Building ? target.Id : EntityId.None;
        if (bans is null || !depot.IsValid || Part is not DepotBoxPart store) return;
        for (int i = 0; i < store.List.Count; i++)
            if (store.List[i].Good is { } good && bans.Forbids(depot, good)) store.SetSlot(i, store.List[i] with { NotAvailable = true });
    }

    /// <summary>
    /// The ware's next state: pulled in → refused, refused → off (the command <see cref="Forbid"/>); off → pulled in is the
    /// box's own toggle (false: the click is not taken).
    /// </summary>
    public override bool GoodClicked(string list, RegistryEntry good)
    {
        if (list != Wares || bans is null || !depot.IsValid || Part is not DepotBoxPart store) return false;
        if (bans.Forbids(depot, good)) Part.Selection?.Send(new Forbid(depot.Value, good.Id, false));
        else if (store.Flags.TryGetValue(good, out bool on) && on) Part.Selection?.Send(new Forbid(depot.Value, good.Id, true));
        else return false;
        return true;
    }
}
