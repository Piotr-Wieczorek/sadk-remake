using Sadk.Engine.Simulation;
using static Core.Game.Net.StreetNetSaveRecords;

namespace Core.Game.Net;

/// <remarks>
/// <para>
/// The street's serialisation (streets-transport.md §7), in one place: the save record, the load and the checksum part.
/// </para>
/// </remarks>
public sealed partial class Street
{
    /// <summary>
    /// <c>NNet::Street::Store</c> S 00669090 (streets-transport.md §7): the tag <c>NetStreet</c> v0; the <c>Unique</c>; the
    /// u32 path count and the cells; the i32 length; the start and end flag references; the first and second carrier
    /// references; the map updater (only its tag <c>Net Street Map Updater</c> v0, S 00670b90); the orders (an order
    /// container); the i32 traffic count and tick counter; the float32 average; the two <c>usable</c> bools; the i32 type;
    /// for a sea street (type 3) the ship route reference.
    /// [decision: closed — the save format; a mod's state on a street is a component]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("NetStreet", 0);
        w.Unique(Id);
        w.Count(path.Count);
        foreach (var c in path) w.Cell(c);
        w.Int32(Length);
        w.Unique(StartFlag);
        w.Unique(EndFlag);
        w.Unique(Carrier);
        w.Unique(SecondCarrier);
        w.Section("Net Street Map Updater", 0);
        OrderRefs(w, Orders);
        w.Int32(Traffic.TrafficCount);
        w.Int32(Traffic.TickCounter);
        w.Single(Traffic.AvgTraffic);
        w.Bool(Usable[0]);
        w.Bool(Usable[1]);
        w.Int32((int)StreetType);
        // Find: a type no kind has (set by hand) is written, and refused at the load
        if (net.StreetKinds.Find(StreetType) is { IsRoute: true }) w.Unique(ShipRoute);
    }

    /// <summary>
    /// <c>NNet::Street::Load</c> S 00669b30 for the street net's load: a street of the owner with the stored id and fields,
    /// its middle cell recomputed; the flag references resolved through <paramref name="flagById"/> (the flags are read
    /// before the streets).
    /// [decision: closed — the load path; a mod's state on a street is a component]
    /// </summary>
    internal static Street Load(SaveReader r, StreetNetSystem net, int owner, Func<EntityId, Flag?> flagById, Action<string> warn)
    {
        r.Section("NetStreet", 0);
        var id = r.Unique();
        int n = r.Count(20);
        var cells = new MapPos[n];
        for (int i = 0; i < n; i++) cells[i] = r.Cell();
        int length = r.Int32();
        var start = r.Unique();
        var end = r.Unique();
        var carrier = r.Unique();
        var second = r.Unique();
        r.Section("Net Street Map Updater", 0);
        var orders = new List<EntityId>();
        ReadOrderRefs(r, orders);
        int traffic = r.Int32(), ticks = r.Int32();
        float average = r.Single();
        bool goods = r.Bool(), walking = r.Bool();
        var type = (StreetType)r.Int32();
        var route = net.StreetKinds.Of(type).IsRoute ? r.Unique() : EntityId.None;
        var s = new Street(net, owner, type) { Id = id };
        s.path.AddRange(cells);
        if (n > 0) s.SetMid();
        s.Length = length;
        s.Start = Resolve(start);
        s.End = Resolve(end);
        s.Carrier = carrier;
        s.SecondCarrier = second;
        s.Orders.AddRange(orders);
        s.Traffic.TrafficCount = traffic;
        s.Traffic.TickCounter = ticks;
        s.Traffic.AvgTraffic = average;
        s.Usable[0] = goods;
        s.Usable[1] = walking;
        s.ShipRoute = route;
        return s;

        Flag? Resolve(EntityId flag)
        {
            if (!flag.IsValid) return null;
            if (flagById(flag) is { } f) return f;
            warn($"street {id}: its flag {flag} is not in the save");
            return null;
        }
    }
}
