using Sadk.Engine.Mods;

namespace SplitMod;

/// <summary>
/// The simulation half of a mod of two assemblies (as core.game: Core.Game.Simulation and Core.Game.Renderer).
/// </summary>
public sealed class SimEntry : IMod
{
    public void OnLoad(ModContext ctx) { }
}

/// <summary>
/// A type the client half uses.
/// </summary>
public sealed class Shared
{
    public static string Where => typeof(Shared).Assembly.GetName().Name!;
}
