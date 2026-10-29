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
    /// The flag's state of a building of such a type now, read from the world's views each frame; null leaves it to the next
    /// provider and the original.
    /// </summary>
    MilitaryFlagState? FlagOf(IWorldView world, EntityId building);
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
    /// A building's flag now: the first provider that draws its type and gives a state, else the original's.
    /// </summary>
    public static MilitaryFlagState? FlagOf(IWorldView world, EntityId building)
    {
        if (world.TryGet<IBuildingView>(building, out var b) && b.Type?.Definition is BuildingDef type)
            lock (providers)
                foreach (var p in providers)
                    if (p.HasFlag(type) && p.FlagOf(world, building) is { } flag) return flag;
        return BuildingRules.FlagOf(world, building);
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
