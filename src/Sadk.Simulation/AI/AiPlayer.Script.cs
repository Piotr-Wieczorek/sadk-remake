using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The lists the map script changes (ai-player.md §2.5; logic.ai_forbidHarborPosition and its kin, LogicLibrary.Ai.cs).
/// </para>
/// </remarks>
public sealed partial class AiPlayer
{
    /// <summary>
    /// <c>NAI::Player::ForbidHarborPosition</c> S 005824b0: the cell appended to <see cref="ForbiddenHarborPositions"/> (+0xb0;
    /// <c>Stl_VectorPair8_PushBack</c> S 005c2b60), without a duplicate test.
    /// </summary>
    public void ForbidHarborPosition(MapPos cell) => ForbiddenHarborPositions.Add(cell);

    /// <summary>
    /// S 005824c0 → <c>Stl_VectorMapPos_EraseValue</c> S 00674ed0: the first equal cell erased from
    /// <see cref="ForbiddenHarborPositions"/>. For a cell not in the list the original's shift loop starts past the end and
    /// never meets it (undefined, a crash); [deviation: crash] S 00674ed0: here nothing changes.
    /// </summary>
    public void AllowHarborPosition(MapPos cell)
    {
        int i = ForbiddenHarborPositions.IndexOf(cell);
        if (i >= 0) ForbiddenHarborPositions.RemoveAt(i);
    }

    /// <summary>
    /// <c>NAI::Player::AddEnemyExclusion</c> S 00584840: <c>other</c> appended to <see cref="EnemyExclusions"/> (+0xc0, without a
    /// duplicate test), then <c>NPlayer::Military::SetFlag(other, true)</c> S 005c09b0 on the game player's military settings
    /// (the ignore-distance flag of <see cref="MilitarySettings"/>, +0x14 + other).
    /// </summary>
    public void AddEnemyExclusion(int other)
    {
        EnemyExclusions.Add(other);
        GamePlayer.Military.SetIgnoreDistance(other, true);
    }

    /// <summary>
    /// <c>NAI::Player::RemoveEnemyExclusion</c> S 00583650: the first <c>other</c> erased from <see cref="EnemyExclusions"/>, then
    /// the ignore-distance flag for <c>other</c> cleared (also when a duplicate stays in the list). For a player not in the list
    /// the original's shift loop runs past the vector's end (undefined, a crash) before the flag is reached;
    /// [deviation: crash] S 00583650: here nothing changes.
    /// </summary>
    public void RemoveEnemyExclusion(int other)
    {
        int i = EnemyExclusions.IndexOf(other);
        if (i < 0) return;
        EnemyExclusions.RemoveAt(i);
        GamePlayer.Military.SetIgnoreDistance(other, false);
    }
}
