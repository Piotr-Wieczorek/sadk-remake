using Core.Game.Settlers;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// The carriers' decision points' test mods (CarrierDecisionTests), as a mod of owner "test" brings them: apart from
// Sadk.Tests, whose assembly is a built-in test mod's simulation code, where every [SlotImplementation] class would join the catalog.

/// <summary>
/// A mod's flag admission: planks may not lie on a flag that belongs to no building (a street's own flag); a carrier with a
/// plank waits before such a flag as before a full one. Every other decision is the base game's.
/// </summary>
[SlotImplementation(TransportNames.FlagAdmission)]
public sealed class NoPlanksOnStreetFlags : FlagAdmission
{
    protected override bool CannotTake(in FlagAdmissionContext a) =>
        base.CannotTake(a) || (!a.Flag.Building.IsValid && a.Package.Good.Key.Contains("plank", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// A mod's street carrier with one state of its own: after putting a package down he rests <see cref="RestTicks"/> ticks
/// (<see cref="Rest"/>) before he waits for the next one. The rest's end lives in the mod's system (<see cref="CarrierRest"/>).
/// </summary>
[SlotImplementation(TransportNames.StreetCarrier)]
public sealed class RestingCarrier : StreetCarrier
{
    public static readonly ModState Rest = new("test.carrier.rest");
    public const int RestTicks = 20;

    protected override void OnPutDown(in CarrierContext c)
    {
        base.OnPutDown(c);
        if (c.Carrier.State != SettlerStates.CarrierWaitForPackage) return;
        var rest = c.Transport.World.System<CarrierRest>();
        c.Carrier.State = Rest;
        rest.Until[c.Carrier.Id] = c.Transport.World.Tick + RestTicks;
        rest.Rests++;
    }

    protected override void UpdateState(in CarrierContext c, int state)
    {
        if (state != Rest)
        {
            base.UpdateState(c, state);
            return;
        }
        var rest = c.Transport.World.System<CarrierRest>();
        if (rest.Until.TryGetValue(c.Carrier.Id, out int until) && c.Transport.World.Tick < until) return;
        rest.Until.Remove(c.Carrier.Id);
        c.Carrier.SetStateAndStartMovie(c.Movies.WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }
}

/// <summary>
/// The resting carriers' state: per carrier the tick his rest ends, in the checksum by carrier id.
/// </summary>
[SimSystem("test.carrierRest", After = "core.game.transport", Before = "core.game.resources")]
public sealed class CarrierRest : SimSystem
{
    public SortedDictionary<EntityId, int> Until { get; } = new(Comparer<EntityId>.Create((a, b) => a.Value.CompareTo(b.Value)));

    /// <summary>
    /// The rests begun.
    /// </summary>
    public int Rests { get; set; }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Until.Count);
        foreach (var (id, until) in Until)
        {
            w.Int64(id.Value);
            w.Int32(until);
        }
    }
}
