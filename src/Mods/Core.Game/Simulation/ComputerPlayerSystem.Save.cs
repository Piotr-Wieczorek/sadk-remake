using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The computer players' section, after the street net's (<c>GameFile_SaveLogic</c> S 005a9ec0 item 8; save-format.md §3.3,
/// ai-player.md §7). The remake's AI is not built and holds no state, so the section is the original's for a game without
/// computer players: every AI player inactive, and the parts a running original game fills (the military maps of the active
/// players, the two resource maps) in their constructors' form.
/// <para>
/// A compatibility gap for the original reading a remake save: in a running original game the military map of every active
/// player and the resource maps are sized to the map and filled; the constructor form written here is what the original
/// holds before its AI system's first initialisation. Whether <c>MilitaryMap::UpdateStep</c> accepts such a map was not
/// read.
/// </para>
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.streetnet")]
public sealed partial class ComputerPlayerSystem : ISaveSection
{
    /// <summary>
    /// <c>NAI::System::Store</c> S 00581ad0: the tag <c>AI System</c> v2; <c>initialized</c> (set by <c>CreatePlayers</c>
    /// S 00581830 at the set-up: 1); per slot 0..7 the AI player (<c>AI Player</c> v7: active 0, profile −1, nothing more,
    /// <c>Player::Store</c> S 00583180) and, when the slot's player of the player table is active, its military map; the AI
    /// tick (<c>NAI::System::Tick</c> S 00581a30 counts every logic tick while the system is enabled, which it always is here:
    /// the ticks run so far); the resource map; the low-resolution resource map; <c>enabled</c> (1).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("AI System", 2);
        w.Bool(true);
        var table = World.TryGetSystem<PlayerTable>(out var t) ? t : null;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            w.Section("AI Player", 7);
            w.Bool(false);
            w.Int32(-1);
            if (table?.IsActive(i) == true) SaveEmptyMilitaryMap(w);
        }
        w.UInt32(unchecked((uint)(World.Tick + 1)));
        // NAI::ResourceMap::ctor S 00588270: not initialised, 0 × 0, scan position and scan block (−1, −1), one cell per step
        w.Section("Ai ResourceMap", 1);
        w.Bool(false);
        w.Int32(0);
        w.Int32(0);
        LowResPosition(w, -1, -1);
        LowResPosition(w, -1, -1);
        w.Int32(1);
        // NAI::LowResResourceMap::ctor S 00589160: not initialised, 0 × 0, cursor (−1, −1)
        w.Section("Ai LowResResourceMap", 0);
        w.Bool(false);
        w.Int32(0);
        w.Int32(0);
        LowResPosition(w, -1, -1);
        w.Bool(true);
    }

    /// <summary>
    /// <c>NAI::MilitaryMap::Store</c> S 005862c0 of a map as <c>MilitaryMap::ctor</c> S 005864e0 leaves it: the tag
    /// <c>Ai Military Map</c> v0, not initialised, 0 × 0, no elements, the cursor (−1, −1).
    /// </summary>
    static void SaveEmptyMilitaryMap(SaveWriter w)
    {
        w.Section("Ai Military Map", 0);
        w.Bool(false);
        w.Int32(0);
        w.Int32(0);
        LowResPosition(w, -1, -1);
    }

    /// <summary>
    /// An AI grid position (<c>CellPosition</c>, <c>LowResPosition</c>, <c>ResourcePosition</c>, <c>LowResResourcePosition</c>
    /// share <c>Store</c> S 00582400): x and y, no tag (ai-player.md §7).
    /// </summary>
    static void LowResPosition(SaveWriter w, int x, int y)
    {
        w.Int32(x);
        w.Int32(y);
    }

    /// <summary>
    /// <c>NAI::System::Load</c> S 005821f0 for version 2, without a computer player: the records are read and dropped (the
    /// remake rebuilds nothing of them; [TODO] S 005821f0: the military maps and the resource maps are not restored), the cell
    /// data sized after the players as there. A save with an active computer player cannot be read until the AI is built.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("AI System", 2);
        r.Bool();
        var table = World.TryGetSystem<PlayerTable>(out var t) ? t : null;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            r.Section("AI Player", 7);
            if (r.Bool()) throw r.Fail($"the computer player of slot {i} is active: the remake's AI cannot read it yet");
            r.Int32();
            if (table?.IsActive(i) == true) SkipMilitaryMap(r);
        }
        if (World.TryGetSystem<MapSystem>(out _)) ResizeCellData();
        r.UInt32();
        r.Section("Ai ResourceMap", 1);
        r.Bool();
        SkipResourceCells(r);
        r.Bytes(8 + 8 + 4);
        r.Section("Ai LowResResourceMap", 0);
        r.Bool();
        SkipResourceCells(r);
        r.Bytes(8);
        r.Bool();
    }

    /// <summary>
    /// <c>Ai Military Map</c> v0 (ai-player.md §7): initialised, width, height, width × height elements (<c>AI Military Map
    /// Element</c> v2: five ints, then a vector of harbour cells), the cursor.
    /// </summary>
    static void SkipMilitaryMap(SaveReader r)
    {
        r.Section("Ai Military Map", 0);
        r.Bool();
        long n = Area(r);
        for (long i = 0; i < n; i++)
        {
            r.Section("AI Military Map Element", 2);
            r.Bytes(5 * 4);
            r.Cells();
        }
        r.Bytes(8);
    }

    /// <summary>
    /// Width, height and width × height element lists (<c>AI ResourceMapElements</c> v0: count, each <c>AI ResourceMapElement</c>
    /// v0 of four ints).
    /// </summary>
    static void SkipResourceCells(SaveReader r)
    {
        long n = Area(r);
        for (long i = 0; i < n; i++)
        {
            r.Section("AI ResourceMapElements", 0);
            int m = r.Count(28);
            for (int j = 0; j < m; j++)
            {
                r.Section("AI ResourceMapElement", 0);
                r.Bytes(4 * 4);
            }
        }
    }

    static long Area(SaveReader r)
    {
        int width = r.Int32(), height = r.Int32();
        long n = (long)width * height;
        if (width < 0 || height < 0 || n * 12 > r.Remaining) throw r.Fail($"an AI grid of {width} × {height}");
        return n;
    }
}
