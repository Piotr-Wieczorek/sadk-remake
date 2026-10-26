using Sadk.Engine.Content;

namespace Core.Game.AI.Needs;

// The construction selection asks the production control (§3.5).
public sealed partial class NeedsConstruction
{
    /// <summary>
    /// <c>ProductionControl::IsProductionWanted</c> S 0058bb80, the hook of <c>SelectConstruction</c> S 00593190.
    /// </summary>
    partial void ProductionWanted(GoodDef g, ref bool wanted) => wanted = player.ProductionControl.IsProductionWanted(g);
}
