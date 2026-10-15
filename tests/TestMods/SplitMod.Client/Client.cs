using Sadk.Engine.Mods;

namespace SplitMod;

/// <summary>
/// The client half: uses the simulation half's type, which must be the copy already loaded in the mod's context.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public Type? SharedType { get; private set; }

    public void OnLoad(ModContext ctx) => SharedType = typeof(Shared);
}
