using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;
using static Core.Game.Net.StreetNetSaveRecords;

namespace Core.Game.Net;

/// <remarks>
/// <para>
/// The flag's serialisation (streets-transport.md §7), in one place: the save record, the load, the checksum's head and
/// record, the state hash's part.
/// </para>
/// </remarks>
public sealed partial class Flag
{
    /// <summary>
    /// <c>NNet::Flag::Store</c> S 0066a370 (streets-transport.md §7): the tag <c>Flag</c> v3; the building reference; the
    /// flag's <c>Unique</c>; the cell; the i32 link count and per link <c>FlagLink::Store</c> S 00671160 (tag
    /// <c>Net FlagLink</c> v0, the other flag's and the street's references); the two net continents; the package stacks
    /// (<see cref="Transport.Kernels.FlagStacks{TPackage}.Save"/>); the specialists (tag <c>Net Specialist</c> v0 around a
    /// settler container, S 0066cee0); the orders (an order container); the i32 <c>lastServedTicket</c>; the harbour
    /// reference; the waiting settlers (a settler container); the parking (<c>FlagParking::Store</c> S 0066d0a0: tag
    /// <c>Net Parking</c> v0, u32 count, the fine positions, S 0066d030).
    /// <para>
    /// The remake's own field after them: <see cref="SearchMark"/> (the original saves none and its load constructor leaves 0;
    /// every flood fill and search sets the marks it reads first, but the state hash covers them).
    /// </para>
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Flag", 3);
        w.Unique(Building);
        w.Unique(Id);
        w.Cell(Cell);
        w.Int32(links.Count);
        foreach (var l in links)
        {
            w.Section("Net FlagLink", 0);
            w.Unique(l.Other.Id);
            w.Unique(l.Street.Id);
        }
        w.Unique(NetContinent(0));
        w.Unique(NetContinent(1));
        Stacks.Save(w, p => p.Id);
        w.Section("Net Specialist", 0);
        SettlerRefs(w, Specialists);
        OrderRefs(w, Orders);
        w.Int32(LastServedTicket);
        w.Unique(Harbour);
        SettlerRefs(w, WaitingSettlers);
        w.Section("Net Parking", 0);
        w.Count(Parking.Count);
        foreach (var p in Parking) w.Fine(p);
        w.Int32(SearchMark);
    }

    /// <summary>
    /// The flag's head in the street net's checksum, the remake's canonical form (<see cref="StreetNetSystem.WriteChecksum"/>):
    /// id, cell, the two net continents, the building.
    /// </summary>
    internal void WriteChecksumHead(ChecksumWriter w)
    {
        w.Int64(Id.Value);
        w.Int32(Cell.X);
        w.Int32(Cell.Y);
        w.Int64(NetContinent(0).Value);
        w.Int64(NetContinent(1).Value);
        w.Int64(Building.Value);
    }

    /// <summary>
    /// The rest of <c>Flag::Store</c> S 0066a370 in the checksum, in the order of <see cref="Save"/> (the tags left out): the
    /// links (the other flag's and the street's ids), the stacks, the specialists, the orders, <c>lastServedTicket</c>, the
    /// harbour, the waiting settlers, the parking.
    /// </summary>
    internal void WriteChecksumRecord(ChecksumWriter w)
    {
        w.Int32(links.Count);
        foreach (var l in links)
        {
            w.Int64(l.Other.Id.Value);
            w.Int64(l.Street.Id.Value);
        }
        Stacks.WriteChecksum(w, pkg => unchecked((ulong)pkg.Id.Value));
        Refs(w, Specialists);
        Refs(w, Orders);
        w.Int32(LastServedTicket);
        w.Int64(Harbour.Value);
        Refs(w, WaitingSettlers);
        w.Int32(Parking.Count);
        foreach (var p in Parking)
        {
            w.Int32(p.X);
            w.Int32(p.Y);
        }
    }

    /// <summary>
    /// The flag's part of the state hash beyond the checksum (the street net writes it per flag in id order):
    /// <see cref="SearchMark"/>, <c>lastServedTicket</c>, the harbour.
    /// </summary>
    internal void WriteState(ChecksumWriter w)
    {
        w.Int32(SearchMark);
        w.Int32(LastServedTicket);
        w.Int64(Harbour.Value);
    }

    /// <summary>
    /// <c>NNet::Flag::Load</c> S 0066b470 into a flag made with the owner and the stacks' capacity (the load constructor): the
    /// fields of <see cref="Save"/>; with the <c>Flag</c> version <c>fv</c>, the harbour and the waiting settlers only when
    /// <c>fv ≥ 2</c>, the parking only when <c>fv ≥ 3</c>; the remake's field only from a remake save. The links and the
    /// stacks' packages come back as ids (<see cref="LoadedLinks"/>, <see cref="LoadedStackPackages"/>) for the street net's
    /// load and relink.
    /// </summary>
    internal void LoadFrom(SaveReader r, bool remakeFields)
    {
        int fv = r.Section("Flag", 0, 1, 2, 3);
        Building = r.Unique();
        Id = r.Unique();
        Cell = r.Cell();
        FinePos = Cell.SampleVertex;
        int n = r.Int32();
        if (n < 0 || (long)n * 52 > r.Remaining) throw r.Fail($"a flag with {n} links");
        LoadedLinks = new (EntityId, EntityId)[n];
        for (int i = 0; i < n; i++)
        {
            r.Section("Net FlagLink", 0);
            var other = r.Unique();
            LoadedLinks[i] = (other, r.Unique());
        }
        SetNetContinent(0, r.Unique());
        SetNetContinent(1, r.Unique());
        LoadedStackPackages = Stacks.LoadFrom(r);
        r.Section("Net Specialist", 0);
        ReadSettlerRefs(r, Specialists);
        ReadOrderRefs(r, Orders);
        LastServedTicket = r.Int32();
        if (fv >= 2)
        {
            Harbour = r.Unique();
            ReadSettlerRefs(r, WaitingSettlers);
        }
        Parking.Clear();
        if (fv >= 3)
        {
            r.Section("Net Parking", 0);
            int k = r.Count(20);
            for (int i = 0; i < k; i++) Parking.Add(r.Fine());
        }
        if (remakeFields) SearchMark = r.Int32();
    }

    /// <summary>
    /// The links read by <see cref="LoadFrom"/> (the other flag's id, the street's id), until the street net's load joins
    /// them.
    /// </summary>
    internal (EntityId Other, EntityId Street)[]? LoadedLinks { get; set; }

    /// <summary>
    /// The package ids of the six stacks read by <see cref="LoadFrom"/>, until the street net's relink resolves them.
    /// </summary>
    internal EntityId[][]? LoadedStackPackages { get; set; }
}
