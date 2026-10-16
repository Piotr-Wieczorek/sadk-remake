namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation and the panels read of one ship (<c>NNavy::Ship</c>, navy.md §2.4; sim-boundary.md §6.1): what the
/// original's renderer reads of the logic (navy.md §9, "Rendering needs"): its state, whether it is finished, the two
/// remaining-work values and the cell the constructor hammers at, whether its cargo is empty, its name number. Its position
/// comes as motion samples (<see cref="IMotionSource"/>).
/// </summary>
public interface IShipView : IEntityView
{
    /// <summary>
    /// <c>EShipState</c> (<c>Ship +0x28</c>): 0 idle, 1 waiting for passengers, 2 loading, 3 unloading, 4 expedition, 5 military
    /// mission, 6 sinking, 7 sunk, 8 sinking scheduled.
    /// </summary>
    int State { get; }

    /// <summary>
    /// Both remaining-work values are at or below 0 (<c>Construction</c>, navy.md §2.5): the ship is no longer on the slipway.
    /// </summary>
    bool Finished { get; }

    /// <summary>
    /// <c>Construction +0x4c</c>, the frame phase: 1 → 0, consumed first.
    /// </summary>
    float RemainingFrame { get; }

    /// <summary>
    /// <c>Construction +0x48</c>, the planking phase: 1 → 0.
    /// </summary>
    float RemainingMain { get; }

    /// <summary>
    /// <c>Construction +0x50</c>: the shore cell the constructor hammers at; (−1, −1) for a ship not built at a site.
    /// </summary>
    MapPos BuildCell { get; }

    /// <summary>
    /// <c>NavyCargo::IsEmpty</c> S 005bcc60: no package and no settler aboard.
    /// </summary>
    bool CargoEmpty { get; }

    /// <summary>
    /// <c>Ship +0x34</c>: the name number 0..20; the name key is <c>"!" + tribe name + "ShipName" + number</c>
    /// (<c>Ship::GetNameKey</c> S 005bb8b0).
    /// </summary>
    int ShipNumber { get; }

    /// <summary>
    /// <c>NavyCondition +0x04</c>: 100 at the start, −100 once sinking.
    /// </summary>
    int Condition { get; }
}

/// <summary>
/// A harbour got or lost its flag (sim-boundary.md §5.1, navy group): <c>Harbor::AttachFlag</c> S 005b49f0 when a flag is placed on
/// the harbour cell, <c>Harbor::DetachFlag</c> S 005b5370 when that flag goes. The harbour's owner is the flag's owner, −1 without
/// a flag; the presentation swaps the street flag for the harbour flag and colours the harbour.
/// </summary>
/// <param name="Harbour">The harbour.</param>
/// <param name="Flag">The flag on its cell; none after a detach.</param>
/// <param name="Owner">The new owner, −1 for none.</param>
public sealed record HarbourLinked(EntityId Harbour, EntityId Flag, int Owner) : SimEvent;
