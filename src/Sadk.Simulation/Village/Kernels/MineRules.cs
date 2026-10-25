namespace Core.Game.Village.Kernels;

/// <summary>
/// The food rule and the resource yield of mines (<c>size == 8 &amp;&amp; workingMode == 6</c>; village-buildings.md §3.8) as
/// pure functions of their inputs.
/// </summary>
public static class MineRules
{
    /// <summary>
    /// The building size of a mine site (<c>SizeMine</c>); the mine tests compare <c>size</c> with exactly this value
    /// (S 00565bd0, S 005657c0, S 00565a70).
    /// </summary>
    public static int MineSize => 8;

    /// <summary>
    /// The player kind of a computer player (<c>Player+0x08</c>; players-victory.md §2).
    /// </summary>
    public static int ComputerPlayerKind => 1;

    /// <summary>
    /// The start-resources level that is "default" for a computer player (3, campaign only; S 005be330).
    /// </summary>
    public static int ComputerDefaultLevel => 3;

    /// <summary>
    /// The start-resources level that is "default" for every other player kind (0, "high"; S 005be330).
    /// </summary>
    public static int OtherDefaultLevel => 0;

    /// <summary>
    /// The amount of a resource cell that never runs out (S 00674650).
    /// </summary>
    public static int UnlimitedAmount => 1000;

    /// <summary>
    /// The cap a used cell's amount is cut to (<c>min(7, amount - 1)</c>, S 00674650).
    /// </summary>
    public static int UsedAmountCap => 7;

    /// <summary>
    /// <c>ai::player::Player::IsStateNotDefault</c> S 005be330: kind 1 (computer) → <c>level != 3</c>; any other kind →
    /// <c>level != 0</c>. <c>level</c> is the match's start-resources level (<c>Player+0xec</c>: 0 high, 1 medium, 2 low,
    /// 3 campaign). Only mines of such a player file input requests.
    /// </summary>
    public static bool IsStateNotDefault(int playerKind, int startResourcesLevel) =>
        playerKind == ComputerPlayerKind ? startResourcesLevel != ComputerDefaultLevel : startResourcesLevel != OtherDefaultLevel;

    /// <summary>
    /// "Must eat" (S 00565bd0, S 005657c0): the owner's sacrifice modifier flag 7 (<c>Effect_MinerNeedNoFood</c>, 0 by
    /// default, 1 under an own effect) is not 1, and <see cref="IsStateNotDefault"/> holds.
    /// </summary>
    public static bool MustEat(int playerKind, int startResourcesLevel, int minerNeedNoFoodFlag) =>
        minerNeedNoFoodFlag != 1 && IsStateNotDefault(playerKind, startResourcesLevel);

    /// <summary>
    /// The mine branch of <c>CanStartProduction</c> S 00565bd0: false when the mine must eat and the input stock's
    /// <c>totalUnits</c> (all goods together, <c>Stock+0x14</c>) is below the amount of the first recipe entry; otherwise
    /// whether a resource cell is linked (<c>fieldConnection.x != -1</c>).
    /// </summary>
    public static bool CanStart(bool resourceCellLinked, int inputTotalUnits, int firstRecipeAmount, bool mustEat) =>
        !(inputTotalUnits < firstRecipeAmount && mustEat) && resourceCellLinked;

    /// <summary>
    /// <c>MapModifier::ConsumeAnyResourceAtCell</c> S 00674e70 with <c>ConsumeResourceAtCell</c> S 00674650 on a cell's
    /// <c>{amount, type}</c>: a cell without a type answers false. Otherwise an amount of 1000 stays; a positive amount
    /// becomes <c>min(7, amount - 1)</c>; an amount of 0 loses the type. The answer (the mine delivers) is true when the
    /// amount afterwards is 1000 or not 0. So a cell of amount <c>n</c> gives <c>min(n, 8) - 1</c> products.
    /// </summary>
    public static bool ConsumeAnyResourceAtCell(ref int amount, ref bool hasType)
    {
        if (!hasType) return false;
        if (amount != UnlimitedAmount)
        {
            if (amount > 0) amount = Math.Min(UsedAmountCap, amount - 1);
            if (amount == 0) hasType = false;
        }
        return amount == UnlimitedAmount || amount != 0;
    }
}
