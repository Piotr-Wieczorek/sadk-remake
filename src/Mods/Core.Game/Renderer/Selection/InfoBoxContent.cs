using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What an info box shows, from the world's views (ingame-ui.md §3.6, "What each box shows"): the headline (a text key: the
/// box's own from the layout, else the building's name), the help button's tooltip, and per kind the goods at a flag, the
/// construction's progress and the building whose icon the box shows. Parts the views do not hold yet are left out: the
/// construction's material and builder, a production's inputs, worker, products and productivity, a store's stock.
/// </summary>
public sealed record InfoBoxContent(int Kind, string Headline, string? Help, BuildingDef? Building, float? Progress,
    IReadOnlyList<(RegistryEntry Good, int Count)> Goods)
{
    /// <summary>
    /// The content of the box of <paramref name="kind"/> for the selected object; <paramref name="boxHeadline"/> is the
    /// layout's headline of that box (empty when the layout gives none).
    /// </summary>
    public static InfoBoxContent For(IWorldView world, int kind, SelectionTarget target, string boxHeadline)
    {
        var goods = new List<(RegistryEntry, int)>();
        BuildingDef? building = null;
        float? progress = null;
        string? help = null;
        string headline = boxHeadline;
        if (target.Kind == GameSelection.Flag && world.TryGet<IFlagView>(target.Id, out var flag))
        {
            // InfoBoxFlag S 00638b10: the goods lying at the flag; the help text of a flag or of a harbour flag
            help = flag.Harbour.IsValid ? "!Infobox_Harbor_Help" : "!Infobox_Flag_Help";
            var stacks = new List<FlagStackView>();
            if (world.View<IStreetNetView>() is { } net && net.StacksOf(target.Id, stacks))
                foreach (var s in stacks)
                    if (s.Good is { } g && s.Count > 0) goods.Add((g, s.Count));
        }
        else if (target.Kind == GameSelection.Building && world.TryGet<IBuildingView>(target.Id, out var b))
        {
            building = b.Type?.Definition as BuildingDef;
            if (headline.Length == 0 && building is not null) headline = building.Name;
            // InfoBoxConstruction reads the effective construction (S 0055bf90): the upgrade's while one runs
            if (kind == SelectionKind.Construction)
                progress = b.Upgrading ? ProgressOf(b.UpgradeRemainingA, b.UpgradeRemainingB) : ProgressOf(b.RemainingA, b.RemainingB);
        }
        return new InfoBoxContent(kind, headline, help, building, progress, goods);
    }

    /// <summary>
    /// The construction box's progress (<c>InfoBoxConstruction</c> S 006397e0): <c>((1 − a) + (1 − b)) / 2</c> of the two
    /// remaining fractions.
    /// </summary>
    public static float ProgressOf(float remainingA, float remainingB) => ((1f - remainingA) + (1f - remainingB)) / 2f;

    /// <summary>
    /// The progress as the box writes it, <c>N%</c> [inferred: the number truncated].
    /// </summary>
    public static string Percent(float progress) => $"{(int)(Math.Clamp(progress, 0f, 1f) * 100f)}%";
}
