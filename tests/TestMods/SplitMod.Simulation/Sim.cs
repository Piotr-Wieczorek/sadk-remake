using Sadk.Engine.Mods;

namespace SplitMod;

/// The simulation half of a mod of two assemblies (as core.game: Core.Game.Simulation and Core.Game.Renderer).
public sealed class SimEntry : IMod
{
    public void OnLoad(ModContext ctx) { }
}

/// A type the client half uses.
public sealed class Shared
{
    public static string Where => typeof(Shared).Assembly.GetName().Name!;
}
