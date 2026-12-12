using Core.Game.Map;
using Core.Game.Victory;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

public abstract partial class MapScript
{
    // ── Places ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The cell of a point the map's author named in the map editor (<see cref="MapPoints"/>).
    /// </summary>
    public MapPos Place(string name)
    {
        var points = World.System<MapPoints>();
        return points.Find(name)?.Cell ?? throw new ArgumentException(points.All.Count == 0
            ? $"the map has no point \"{name}\": it names none (map editor: Add, Points)"
            : $"the map has no point \"{name}\"{Nearest(name, points.All.Select(p => p.Name))}");
    }

    /// <summary>
    /// Whether the map has a point of the name.
    /// </summary>
    public bool HasPlace(string name) => World.System<MapPoints>().Find(name) is not null;

    /// <summary>
    /// The map's named points whose names begin so, in the order of their names: <c>Places("wave")</c> for wave1, wave2, wave3.
    /// </summary>
    public IReadOnlyList<MapPos> Places(string beginning) =>
        World.System<MapPoints>().All.Where(p => p.Name.StartsWith(beginning, StringComparison.Ordinal)).OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Cell).ToList();

    /// <summary>
    /// The steps from one cell to another over the map's hexagons.
    /// </summary>
    public static int Distance(MapPos from, MapPos to) => HexGrid.Distance(from, to);

    // ── Players ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The slots of the match's players.
    /// </summary>
    public IReadOnlyList<int> Players => System<PlayerTable>()?.ActivePlayers.Select(p => p.Index).ToList() ?? new List<int>();

    /// <summary>
    /// The slots people play, on whichever machine.
    /// </summary>
    public IReadOnlyList<int> HumanPlayers => Script.HumanPlayers;

    /// <summary>
    /// The player of a slot, with its name, tribe, team and settings (<see cref="Core.Game.Player"/>); null for a slot without one.
    /// </summary>
    public Player? PlayerOf(int player)
    {
        if (!PlayerTable.IsSlot(player)) throw new ArgumentException($"there is no player slot {player}: they are 0 to {PlayerTable.SlotCount - 1}");
        return System<PlayerTable>() is { } table && table[player].Active ? table[player] : null;
    }

    /// <summary>
    /// Whether the two are enemies: different players, not of one team.
    /// </summary>
    public bool AreEnemies(int player, int other) => PlayerOf(player) is { } a && PlayerOf(other) is { } b && a.IsEnemyOf(b);

    // ── Messages ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A message in a player's message list.
    /// </summary>
    /// <param name="player">the player's slot</param>
    /// <param name="text">a text key of the map (each player reads it in their language) or the text itself</param>
    /// <param name="at">the place the message jumps to</param>
    /// <param name="about">a second text the message shows behind the first: a name, a number</param>
    public void Tell(int player, string text, MapPos? at = null, string about = "")
    {
        if (PlayerOf(player) is null) return;
        World.Emit(new MessagePosted(player, text, LogicLibrary.QuestMessageType, at ?? MapPos.None) { Args = about.Length > 0 ? new[] { about } : Array.Empty<string>() });
    }

    /// <summary>
    /// <see cref="Tell"/> to every human player.
    /// </summary>
    public void TellAll(string text, MapPos? at = null, string about = "")
    {
        foreach (int player in HumanPlayers) Tell(player, text, at, about);
    }

    // ── Victory and defeat ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The player has won, with the players of its team: their enemies have lost, and the match is decided. It can be played on.
    /// Nothing when the player has already won or lost.
    /// </summary>
    public void Win(int player)
    {
        if (PlayerOf(player) is not null && IsPlaying(player)) System<VictorySystem>()?.DeclareWinner(player);
    }

    /// <summary>
    /// The player has lost; the others play on. Nothing when the player has already won or lost.
    /// </summary>
    public void Lose(int player)
    {
        if (PlayerOf(player) is not null && IsPlaying(player)) System<VictorySystem>()?.DeclareLoser(player);
    }

    /// <summary>
    /// The player is in the match and has neither won nor lost.
    /// </summary>
    public bool IsPlaying(int player) =>
        PlayerOf(player) is not null && System<VictorySystem>() is { } v && v.Conditions.State[player] == VictoryConditions.Playing && !v.Conditions.Won[player];

    /// <summary>
    /// The player has won.
    /// </summary>
    public bool HasWon(int player) => PlayerOf(player) is not null && System<VictorySystem>()?.Conditions.Won[player] == true;
}
