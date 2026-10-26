
namespace Core.Game.AI.Military;

/// <summary>
/// The order of the attack candidates (<c>Stl_MapFloatDesc</c>): descending float keys.
/// </summary>
sealed class DescendingFloat : IComparer<float>
{
    public static readonly DescendingFloat Instance = new();

    public int Compare(float a, float b) => b.CompareTo(a);
}
