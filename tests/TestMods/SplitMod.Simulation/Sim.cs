using Sadk.Engine.Mods;

namespace SplitMod;

/// <summary>
/// The simulation half of a mod of two assemblies (a simulation and a client assembly under one mod.xml).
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
