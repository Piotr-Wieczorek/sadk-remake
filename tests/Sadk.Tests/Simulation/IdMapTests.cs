using Core.Game.Entities;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The entities by id (<see cref="IdMap{T}"/>): after any history of adds and removals it answers and walks as the sorted map
/// alone does.
/// </summary>
public sealed class IdMapTests
{
    [Fact]
    public void ItAnswersAndWalksAsASortedMap()
    {
        var random = new Random(7);
        var map = new IdMap<string>();
        var expected = new SortedDictionary<EntityId, string>();
        for (int i = 0; i < 4000; i++)
        {
            var id = new EntityId(random.Next(200));
            string entity = $"{id} {i}";
            switch (random.Next(7))
            {
                case 0 or 1:
                    map[id] = entity;
                    expected[id] = entity;
                    break;
                case 2 or 3:
                    Assert.Equal(expected.TryAdd(id, entity), map.TryAdd(id, entity));
                    break;
                case 4:
                    Assert.Equal(expected.Remove(id), map.Remove(id));
                    break;
                case 5:
                    Assert.Equal(expected.Remove(id, out var was), map.Remove(id, out var removed));
                    Assert.Equal(was, removed);
                    break;
                case 6 when random.Next(150) == 0:
                    map.Clear();
                    expected.Clear();
                    break;
            }
            var asked = new EntityId(random.Next(200));
            Assert.Equal(expected.GetValueOrDefault(asked), map.GetValueOrDefault(asked));
            Assert.Equal(expected.ContainsKey(asked), map.ContainsKey(asked));
            Assert.Equal(expected.Count, map.Count);
            if (i % 50 != 0) continue;
            Assert.Equal(expected.Keys, map.Keys);
            Assert.Equal(expected.Values, map.Values);
        }
    }
}
