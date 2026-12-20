using Core.Game.AI.Expansion;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

public sealed partial class ComputerPlayerSystem
{
    IExpansionProducer[]? expansionProducers;

    /// <summary>
    /// The match's expansion producers (<see cref="IExpansionProducer"/>, resolved once) in the order of their ids: the
    /// original's four, a mod's after them.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<IExpansionProducer> ExpansionProducers => ExpansionProducerTable;

    internal IExpansionProducer[] ExpansionProducerTable => expansionProducers ??= ResolveExpansionProducers(World.Named);

    /// <summary>
    /// The expansion producers of a mod set's pieces, in the order of their ids.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base producer is missing or under another id, a mod's id is not above 4,
    /// or two producers share an id</exception>
    public static IExpansionProducer[] ResolveExpansionProducers(NamedImplementations named)
    {
        var kinds = new List<(string Name, IExpansionProducer Kind)>();
        if (named.Registry(ExpansionProducerNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<IExpansionProducer>(ExpansionProducerNames.Registry, e.Name, out var kind)) kinds.Add((e.Name, kind));
        kinds.Sort((a, b) => a.Kind.Id.CompareTo(b.Kind.Id));
        for (int i = 1; i < kinds.Count; i++)
            if (kinds[i].Kind.Id == kinds[i - 1].Kind.Id)
                throw new InvalidOperationException($"the expansion producers {kinds[i - 1].Name} and {kinds[i].Name} share the id {kinds[i].Kind.Id}");
        string[] baseNames = { ExpansionProducerNames.Resources, ExpansionProducerNames.Cells, ExpansionProducerNames.NeedsArrangement,
            ExpansionProducerNames.AttackFallback };
        for (int i = 0; i < baseNames.Length; i++)
            if (i >= kinds.Count || kinds[i].Kind.Id != i + 1 || kinds[i].Name != baseNames[i])
                throw new InvalidOperationException($"the expansion producer {baseNames[i]} (id {i + 1}) of the base game is missing or has another id (a mod's producer needs an id of {baseNames.Length + 1} or more)");
        return kinds.Select(k => k.Kind).ToArray();
    }
}
