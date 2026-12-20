using Sadk.Engine.Mods;

namespace BalancePatch;

/// <summary>
/// The balance patch's entry point. Its changes are data: the buildings', soldiers' and sacrifices' values in
/// <c>data/data-updates.lua</c> and <c>defs/</c>, the scholars' wider search for a place to dig in <c>defs/gatherers.xml</c>
/// (the game configuration's <c>Gatherers.DigSearchRadius</c>, 5 in the original).
/// </summary>
public sealed class BalancePatchMod : IMod
{
    public void OnLoad(ModContext ctx) { }
}
