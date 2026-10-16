namespace Core.Game.AI;

// TEMPORARY: the declaration of the economy group's seam (AI/Economy/CellEconomy.cs declares it), only so that the expansion
// worktree compiles. Delete this file at the merge.
public sealed partial class CellSystem
{
    partial void ResourceAmountForCell(AiCell cell, int resource, ref int amount);
}
