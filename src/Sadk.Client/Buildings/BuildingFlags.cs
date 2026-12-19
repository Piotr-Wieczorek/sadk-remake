using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A mod's say over the military flags (<see cref="BuildingFlags.Register"/>): which building types carry one and what it
/// shows, asked before the original's rule (<see cref="BuildingRules.HasMilitaryFlag"/>, <see cref="BuildingRules.FlagOf"/>).
/// </summary>
[ModApi]
public interface IMilitaryFlagProvider
{
    /// <summary>
    /// The type carries a military flag this provider draws (false leaves the type to the next provider and the original).
    /// </summary>
    bool HasFlag(BuildingDef type);

    /// <summary>
    /// The flag's state of a building of such a type from its render inputs, as the tick records gave them last
    /// (<see cref="BuildingRenderInputsChanged"/>; docs/remake/sim-boundary.md §4.4): asked when they change, never per frame,
    /// so the answer is a function of the type and the inputs alone. Null leaves it to the next provider and the original.
    /// </summary>
    MilitaryFlagState? FlagOf(BuildingDef type, BuildingRenderInputs inputs);
}

/// <summary>
/// The military flags of the buildings: the providers mods register, the last registered asked first, then the original's
/// (<c>NVillage::Military::HasMilitaryFlag</c> S 0055fd00, <c>CMilitaryFlagRenderer::DrawFlags</c> S 006d2820), so the base
/// game's flags stay as they are without a provider. A mod's archery tower without soldiers shows the bow flag this way:
/// <code><![CDATA[
/// ctx.Own(BuildingFlags.Register(new ArcheryFlag()));   // in the client part's OnLoad
/// ]]></code>
/// </summary>
[ModApi]
public static class BuildingFlags
{
    static readonly List<IMilitaryFlagProvider> providers = new();

    /// <summary>
    /// Registers a provider in front of the ones before it; dispose the result to take it away.
    /// </summary>
    public static IDisposable Register(IMilitaryFlagProvider provider)
    {
        lock (providers) providers.Insert(0, provider);
        return new Unregister(() =>
        {
            lock (providers) providers.Remove(provider);
        });
    }

    /// <summary>
    /// The type carries a military flag: a provider's, or the original's rule.
    /// </summary>
    public static bool HasFlag(BuildingDef type)
    {
        lock (providers)
            foreach (var p in providers)
                if (p.HasFlag(type)) return true;
        return BuildingRules.HasMilitaryFlag(type);
    }

    /// <summary>
    /// The flag of a building of a type with the given render inputs: the first provider that draws the type and gives a
    /// state, else the original's (<see cref="BuildingRules.FlagOf"/>).
    /// </summary>
    public static MilitaryFlagState? FlagOf(BuildingDef type, BuildingRenderInputs inputs)
    {
        lock (providers)
            foreach (var p in providers)
                if (p.HasFlag(type) && p.FlagOf(type, inputs) is { } flag) return flag;
        return BuildingRules.FlagOf(type, inputs);
    }

    sealed class Unregister(Action undo) : IDisposable
    {
        Action? undo = undo;

        public void Dispose()
        {
            undo?.Invoke();
            undo = null;
        }
    }
}
