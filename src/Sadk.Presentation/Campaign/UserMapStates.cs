using Sadk.Engine;

namespace Sadk.Presentation.Campaign;

/// <summary>
/// A map state's <c>state</c> field (<c>MapState +0x20</c>, app-shell.md §3.8).
/// </summary>
[ModApi]
public enum MapStateKind
{
    /// <summary>
    /// 0: completed, the end dialog not shown yet (<c>RecordMapCompleted</c> S 0057b330).
    /// </summary>
    CompletionPending = 0,

    /// <summary>
    /// 1: completed and the end dialog shown (S 0057b450, from <c>Game::Update</c> S 005efea0).
    /// </summary>
    CompletionShown = 1,

    /// <summary>
    /// 2: started, not completed in this run (the default; <c>UserMapStates_MarkCurrentMapStarted</c> S 0057b270).
    /// </summary>
    Started = 2,
}

/// <summary>
/// The record of one map (<c>MapState</c>, S 0057a490, S 00579e80): one per map name, whatever the difficulty.
/// </summary>
[ModApi]
public sealed class UserMapState
{
    public UserMapState(string name) => Name = name;

    /// <summary>
    /// <c>+0x04</c>: the map's name (<c>MapInfo +0x24</c>; the campaign table's <c>name</c>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// <c>+0x20</c>: started, completed with the end dialog pending, or completed and shown.
    /// </summary>
    public MapStateKind State { get; set; } = MapStateKind.Started;

    /// <summary>
    /// <c>+0x2c</c>: the map was ever won; the unlock rule reads only this (<c>Map::ArePrerequisitesCompleted</c> S 005decf0).
    /// </summary>
    public bool Completed { get; set; }

    /// <summary>
    /// <c>+0x28</c>: the highest difficulty the map was won with (−1 for never; a version-0 record of the original reads as 2),
    /// which picks the tile's badge <c>PicPlayed&lt;n&gt;</c> (S 005df440).
    /// </summary>
    public int Difficulty { get; set; } = -1;

    /// <summary>
    /// <c>+0x24</c>: the winning match's win condition (a copy of <c>MapInfo +0x1c8</c>; default 4). Not stored in the file, as
    /// in the original's.
    /// </summary>
    public int WinCondition { get; set; } = 4;
}

/// <summary>
/// The map states of the profile (<c>UserMapStates</c>, <c>UserProfile +0xb0</c>; app-shell.md §3.8): a record for every map
/// ever loaded (a campaign's, a free game's, a save's), keyed by the map's name in the original's <c>std::map</c> order
/// (ordinal). Every change writes the profile.
/// </summary>
[ModApi]
public sealed class UserMapStates
{
    readonly SortedDictionary<string, UserMapState> states = new(StringComparer.Ordinal);

    /// <summary>
    /// A record changed.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The records in name order.
    /// </summary>
    public IEnumerable<UserMapState> All => states.Values;

    internal void Read(IEnumerable<UserMapState> records)
    {
        states.Clear();
        foreach (var r in records)
            if (r.Name.Length > 0) states[r.Name] = r;
    }

    /// <summary>
    /// The record of <paramref name="map"/>, or null (<c>HasMapState</c> S 0057a5c0).
    /// </summary>
    public UserMapState? Get(string map) => states.GetValueOrDefault(map);

    /// <summary>
    /// <paramref name="map"/> has a record that is completed.
    /// </summary>
    public bool IsCompleted(string map) => Get(map) is { Completed: true };

    /// <summary>
    /// <c>UserMapStates_MarkCurrentMapStarted</c> S 0057b270, at every world load: the record made when missing, its state
    /// <see cref="MapStateKind.Started"/>; <c>completed</c> and the difficulty are kept. The original does not write the file
    /// here; the remake writes it as after any change.
    /// </summary>
    public void MarkStarted(string map)
    {
        bool known = states.ContainsKey(map);
        var s = GetOrAdd(map);
        if (known && s.State == MapStateKind.Started) return;
        s.State = MapStateKind.Started;
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>RecordMapCompleted</c> S 0057b330 (from <c>RecordCurrentMapCompleted</c> S 0057b680 on a win of the local player and
    /// the <c>DontWantToLose</c> cheat): the record made when missing, completed, the win condition copied, the difficulty
    /// raised to <paramref name="difficulty"/> (the local player's <c>+0xec</c>), the state 0 unless it is 1 already; then the
    /// file is written (<c>UserProfile_SaveMapStates</c> S 00579430).
    /// </summary>
    public void RecordCompleted(string map, int difficulty, int winCondition = 4)
    {
        var s = GetOrAdd(map);
        s.Completed = true;
        s.WinCondition = winCondition;
        if (s.Difficulty < difficulty) s.Difficulty = difficulty;
        if (s.State != MapStateKind.CompletionShown) s.State = MapStateKind.CompletionPending;
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>IsCurrentMapCompletionPending</c> S 0057a510: the map's record has state 0.
    /// </summary>
    public bool IsCompletionPending(string map) => Get(map) is { State: MapStateKind.CompletionPending };

    /// <summary>
    /// S 0057b450, when <c>Game::Update</c> S 005efea0 opens the end dialog for a pending completion: the state 1.
    /// </summary>
    public void MarkCompletionShown(string map)
    {
        if (Get(map) is not { } s || s.State == MapStateKind.CompletionShown) return;
        s.State = MapStateKind.CompletionShown;
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>Map::ArePrerequisitesCompleted</c> S 005decf0: every name has a record that is completed (none: true). Only
    /// <see cref="UserMapState.Completed"/> counts, not the state nor the difficulty.
    /// </summary>
    public bool AreCompleted(IEnumerable<string> maps) => maps.All(IsCompleted);

    UserMapState GetOrAdd(string map)
    {
        if (!states.TryGetValue(map, out var s)) states[map] = s = new UserMapState(map);
        return s;
    }
}
