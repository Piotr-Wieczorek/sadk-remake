using Core.Game;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The engine's saving of a mod's [Saved] members (<see cref="SavedFields"/>): every kind of value round-trips, the bytes are
/// the same whatever order a set or dictionary was filled in, an older or newer version of the state still loads, and a mod's
/// system with saved members is saved, loaded and checksummed by the world without code of its own.
/// </summary>
public sealed class SavedFieldsTests
{
    static byte[] Bytes(object o)
    {
        var w = new SaveWriter();
        SavedFields.Save(o, w);
        return w.ToArray();
    }

    static T Read<T>(byte[] bytes) where T : new()
    {
        var o = new T();
        SavedFields.Load(o, new SaveReader(bytes, null), null);
        return o;
    }

    [Fact]
    public void EveryKindOfValueRoundTrips()
    {
        var bag = new SimTestTypes.SavedBag
        {
            Count = 7, Big = long.MaxValue - 3, Flag = true, Ratio = 0.1, Half = 0.5f, Text = "Salz", Day = DayOfWeek.Friday,
            Target = new EntityId(1234), Cell = new MapPos(5, -2), Numbers = { 3, 1, 2 }, Fixed = new[] { 9, 8 },
            Names = { "b", "a" }, PerBuilding = { [new EntityId(9)] = 1, [new EntityId(3)] = 2 },
            Inner = new SimTestTypes.SavedInner { Level = 4, Tags = { "x" } }, NewName = 11, NotSaved = 99,
        };
        var back = Read<SimTestTypes.SavedBag>(Bytes(bag));
        Assert.Equal(7, back.Count);
        Assert.Equal(long.MaxValue - 3, back.Big);
        Assert.True(back.Flag);
        Assert.Equal(0.1, back.Ratio);
        Assert.Equal(0.5f, back.Half);
        Assert.Equal("Salz", back.Text);
        Assert.Equal(DayOfWeek.Friday, back.Day);
        Assert.Equal(new EntityId(1234), back.Target);
        Assert.Equal(new MapPos(5, -2), back.Cell);
        Assert.Equal(new[] { 3, 1, 2 }, back.Numbers);
        Assert.Equal(new[] { 9, 8 }, back.Fixed);
        Assert.Equal(new[] { "a", "b" }, back.Names.Order(StringComparer.Ordinal));
        Assert.Equal(2, back.PerBuilding[new EntityId(3)]);
        Assert.Equal(4, back.Inner!.Level);
        Assert.Equal(new[] { "x" }, back.Inner.Tags);
        Assert.Equal(11, back.NewName);
        Assert.Equal(0, back.NotSaved);
        // a null class and string stay null
        var empty = Read<SimTestTypes.SavedBag>(Bytes(new SimTestTypes.SavedBag()));
        Assert.Null(empty.Inner);
        Assert.Null(empty.Text);
    }

    [Fact]
    public void ASetOrDictionaryWritesTheSameBytesInAnyOrder()
    {
        var a = new SimTestTypes.SavedBag { Names = { "x", "y", "z" }, PerBuilding = { [new EntityId(1)] = 1, [new EntityId(2)] = 2 } };
        var b = new SimTestTypes.SavedBag { Names = { "z", "x", "y" }, PerBuilding = { [new EntityId(2)] = 2, [new EntityId(1)] = 1 } };
        Assert.Equal(Bytes(a), Bytes(b));
        var ca = new ChecksumWriter();
        var cb = new ChecksumWriter();
        SavedFields.WriteChecksum(a, ca);
        SavedFields.WriteChecksum(b, cb);
        Assert.Equal(ca.Value, cb.Value);
        b.PerBuilding[new EntityId(1)] = 5;
        var cc = new ChecksumWriter();
        SavedFields.WriteChecksum(b, cc);
        Assert.NotEqual(ca.Value, cc.Value);
    }

    [Fact]
    public void AnOlderOrNewerVersionOfTheStateStillLoads()
    {
        // the old version's member "Gone" is skipped, the new members the old save lacks keep their defaults
        var old = new SimTestTypes.SavedBagOld { Count = 3, Gone = 4 };
        var newer = Read<SimTestTypes.SavedBag>(Bytes(old));
        Assert.Equal(3, newer.Count);
        Assert.Empty(newer.Numbers);
        var older = Read<SimTestTypes.SavedBagOld>(Bytes(new SimTestTypes.SavedBag { Count = 8 }));
        Assert.Equal(8, older.Count);
        Assert.Equal(0, older.Gone);
    }

    [Fact]
    public void AModsSystemWithSavedMembersIsSavedLoadedAndChecksummedByTheWorld()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.SavedCounter)));
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), catalog);
        var counter = world.System<SimTestTypes.SavedCounter>();
        for (int i = 0; i < 5; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        counter.PerBuilding[new EntityId(77)] = 3;
        counter.Last = world.Registry!.Get("good", "plank");
        uint before = world.ComputeStateHash();
        counter.PerBuilding[new EntityId(77)] = 4;
        Assert.NotEqual(before, world.ComputeStateHash());
        counter.PerBuilding[new EntityId(77)] = 3;
        Assert.Equal(before, world.ComputeStateHash());

        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        var back = loaded.System<SimTestTypes.SavedCounter>();
        Assert.Equal(counter.Ticks, back.Ticks);
        Assert.Equal(3, back.PerBuilding[new EntityId(77)]);
        Assert.Same(counter.Last, back.Last);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.DoesNotContain(loaded.BuildWarnings, w => w.Contains("savedCounter"));
    }
}
