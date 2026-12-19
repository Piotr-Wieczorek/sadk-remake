using Core.Game.Entities;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The entities' id index (<see cref="IdIndex{T}"/>) answers what a dictionary by id answers, through adds, replacements and
/// removals: ids in the counter's order, ids far apart (a page made and dropped again), ids beyond the paged range and the
/// map editor's set-up ids from 2^62, and no id.
/// </summary>
public sealed class IdIndexTests
{
    [Fact]
    public void TheIndexAnswersWhatADictionaryAnswers()
    {
        var index = new IdIndex<string>();
        var dictionary = new Dictionary<EntityId, string>();
        var random = new Random(5);
        var ids = new List<EntityId>();
        long next = 0;
        for (int step = 0; step < 200_000; step++)
        {
            int op = random.Next(10);
            EntityId id;
            if (op < 4)
            {
                // a new id: mostly the counter's next ones, sometimes far ahead, beyond the pages or in the set-up range
                int kind = random.Next(50);
                id = kind switch
                {
                    0 => new EntityId((1L << 31) + random.Next(1000)),
                    1 => new EntityId((1L << 62) + random.Next(1000)),
                    2 => new EntityId(next += random.Next(5000, 50_000)),
                    _ => new EntityId(next++),
                };
                ids.Add(id);
                Assert.Equal(dictionary.TryAdd(id, $"v{step}"), index.TryAdd(id, $"v{step}"));
            }
            else if (op < 5 && ids.Count > 0)
            {
                id = ids[random.Next(ids.Count)];
                dictionary[id] = $"r{step}";
                index[id] = $"r{step}";
            }
            else if (op < 7 && ids.Count > 0)
            {
                id = ids[random.Next(ids.Count)];
                Assert.Equal(dictionary.Remove(id, out var a), index.Remove(id, out var b));
                Assert.Equal(a, b);
            }
            else
            {
                id = random.Next(20) == 0 ? EntityId.None : ids.Count > 0 ? ids[random.Next(ids.Count)] : new EntityId(random.Next(100));
                Assert.Equal(dictionary.TryGetValue(id, out var a), index.TryGetValue(id, out var b));
                Assert.Equal(a, b);
                Assert.Equal(dictionary.ContainsKey(id), index.ContainsKey(id));
            }
            Assert.Equal(dictionary.Count, index.Count);
        }
        Assert.Equal(dictionary.Values.Order(StringComparer.Ordinal), index.Values.Order(StringComparer.Ordinal));
        foreach (var id in ids) Assert.Equal(dictionary.GetValueOrDefault(id), index.GetValueOrDefault(id));
        index.Clear();
        Assert.Equal(0, index.Count);
        Assert.All(ids, id => Assert.False(index.ContainsKey(id)));
    }
}
