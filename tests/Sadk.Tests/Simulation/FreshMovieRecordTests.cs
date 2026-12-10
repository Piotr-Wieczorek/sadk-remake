using System.Reflection;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The fresh movie records (<c>Settlers/FreshMovieRecords.cs</c>): a settler that has not made its movies yet writes the
/// world's kept record of fresh movies, made once from the first settler that needed it. That is only right while a fresh
/// movie's record holds nothing of its settler. Here every settler of a played match is written twice: once with the records
/// kept from whichever settler came first, once with the records made from its own fresh movies.
/// </summary>
public sealed class FreshMovieRecordTests
{
    [Heavy]
    [Fact]
    public void EverySettlersOwnFreshMoviesWriteTheKeptRecord()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(2000);
        var settlers = world.System<SettlerSystem>();
        var all = settlers.All.ToList();
        Assert.Contains(all, s => s is Worker { Movies: null });
        Assert.Contains(all, s => s is Soldier);
        var kept = all.Select(Record).ToList();
        for (int i = 0; i < all.Count; i++)
        {
            Forget(settlers);
            Assert.True(kept[i] == Record(all[i]), $"settler {all[i].Id} ({all[i].GetType().Name}): its own fresh movies write another record");
        }
    }

    static uint Record(Settler s)
    {
        var w = new ChecksumWriter();
        s.WriteUntagged(w);
        return w.Value;
    }

    // empties the world's kept records, so the next settler that needs one makes it from its own fresh movies
    static void Forget(SettlerSystem settlers)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var records = typeof(SettlerSystem).GetProperty("FreshMovies", Instance)!.GetValue(settlers)!;
        foreach (var part in records.GetType().GetProperties(Instance))
        {
            var record = part.GetValue(records)!;
            foreach (var field in record.GetType().GetFields(Instance)) field.SetValue(record, null);
        }
    }
}
