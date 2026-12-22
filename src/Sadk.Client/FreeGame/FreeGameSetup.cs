using System.Globalization;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// The free-game panel's state and rules without Godot (<c>nMenu::FreeGamePanel</c>, sadk-resurrected
/// docs/sim/frontend-screens.md §2.2, §3.4): the descriptor's per-slot setup (<c>MapInfo +0x48..+0xe8</c>) as the eight rows
/// show and change it, each row's chosen start position (the <c>PlayerHQ</c> button's user data), the three options, the
/// start button rule and the descriptor the start hands to the match (<see cref="Slots"/>, <see cref="ToIntent"/>).
/// <para>
/// Row <c>r</c> shows and changes slot <c>r</c> of the descriptor; only the start (<see cref="Slots"/>) moves each row's
/// data to the slot of its chosen start position (<c>StartFreeGame</c> S 005e7350).
/// </para>
/// </summary>
public sealed class FreeGameSetup
{
    /// <summary>
    /// The panel's rows, one per slot of a match (<see cref="MatchSetup.SlotCount"/>): the original's <c>PlayerOne</c> ..
    /// <c>PlayerSix</c> (the name table S 0087f280) and the remake's <c>PlayerSeven</c> and <c>PlayerEight</c> (core.game's
    /// <c>patches/free-game-rows.xml</c>). A map offers the rows of its start positions (<see cref="InRange"/>).
    /// </summary>
    public static int Rows => MatchSetup.SlotCount;

    /// <summary>
    /// The colours <c>PlayerColor</c> cycles through: the palette's (<see cref="Core.Game.Rendering.PlayerPalette.Count"/>, which
    /// the panel sets; the original's eight at first, <c>colour = (colour + 1) mod 8</c>, S 005e8050).
    /// </summary>
    public int Colours { get; init; } = Core.Game.Rendering.PlayerPalette.OriginalCount;

    /// <summary>
    /// Row 0's entries and the other rows' second: a computer plays the row (core.game's <c>!core.game.ai</c>, "AI" and "KI" beside
    /// the original's <c>!Player</c>, the maintainer's words of 2026-12-21; the original's tables have no such plain text); its
    /// difficulty is the row's own list (<see cref="Difficulties"/>).
    /// </summary>
    public const string AiEntry = "!core.game.ai";

    /// <summary>
    /// The original's tribe combo entries by index, as the tribe property names they look up (the table S 0087f328 read by
    /// S 005e6be0); the combo's texts are the layout's (<c>!Bavarian</c>, <c>!Scots</c>, <c>!Egyptian</c>).
    /// </summary>
    public static IReadOnlyList<string> TribeNames { get; } = new[] { "Bavarian", "Scots", "Egyptian" };

    /// <summary>
    /// The tribe id <c>SetMap</c> S 005e8410 writes when a row's tribe combo gives none (−1): the exe's immediate at
    /// S 005e8681, the Bavarians' original id [known]. The command-line map start (S 00401350) writes the same immediate
    /// (S 004013c7) for slot 0; no other instruction carries it.
    /// </summary>
    public static int FallbackTribe => unchecked((int)0xb0d378a3);

    /// <summary>
    /// The start resources <c>SetMap</c> writes (descriptor <c>+0x20</c> = 2, low; S 005e8410).
    /// </summary>
    public const int MapStartResources = 2;

    readonly Sadk.Engine.Registry.Registry registry;
    readonly MatchSlot[] slots = MatchSetup.DefaultSlots.ToArray();
    readonly int[] start = Enumerable.Range(0, Rows).ToArray();
    readonly int[] tribeEntry = new int[Rows];
    IReadOnlyDictionary<int, int> fixedTribes = new Dictionary<int, int>();
    readonly Func<string, string, bool> offeredProfile;

    public FreeGameSetup(Sadk.Engine.Registry.Registry registry)
    {
        this.registry = registry;
        Tribes = TribeNames.Concat(registry.Entries(BaseKinds.Tribe).Select(t => (t.Definition as TribeDef)?.Name)
            .OfType<string>().Where(n => n.Length > 0 && !TribeNames.Contains(n)).Distinct()).ToArray();
        Levels = AiLevels.Of(registry);
        Difficulties = AiDifficulties.Of(registry);
        offeredProfile = AiDifficulties.ProfileCheck(registry);
    }

    /// <summary>
    /// The set's slot setting declarations by full name (<c>ModSettings.Find</c>): a row keeps only the values whose setting
    /// applies to its slot's kind (<see cref="MatchSlot.Applicable"/>; a computer's setting goes when the row stops being a
    /// computer's, so a row back to a computer shows the default), and the start's slots hold no other (<see cref="Slots"/>).
    /// Null: every value stays.
    /// </summary>
    public Func<string, Sadk.Engine.Settings.SettingDescriptor?>? SlotSetting { get; init; }

    /// <summary>
    /// The computer levels the registry offers (<see cref="AiLevels"/>: the original's three and those of the mods), the first
    /// entries of <see cref="Difficulties"/>.
    /// </summary>
    public IReadOnlyList<AiLevel> Levels { get; }

    /// <summary>
    /// A computer row's difficulty list (<see cref="AiDifficulties"/>, the row's <c>PlayerDifficulty</c> combo): the levels, then
    /// every AI profile that is no level and that the data offers.
    /// </summary>
    public IReadOnlyList<AiDifficulty> Difficulties { get; }

    /// <summary>
    /// The type combo's entries of rows 1..7: <c>!Closed</c> and the computer (<see cref="AiEntry"/>). The original's combo lists the
    /// three levels after <c>!Closed</c> (S 005e8820); the remake chooses who sits there here and a computer's difficulty in the
    /// row's own list (the maintainer's decision of 2026-12-21).
    /// </summary>
    public IReadOnlyList<string> TypeEntries => ["!Closed", AiEntry];

    /// <summary>
    /// The type combo's entries of row 0 after its first, the player (<c>FreeGamePanel.PlayerEntry</c>; the original has that
    /// one alone): the computer, so a computer plays the row and this machine watches it (<see cref="Watching"/>; the remake's own,
    /// the maintainer's tester 2026-12-14: watching a map's computers without a script).
    /// </summary>
    public IReadOnlyList<string> WatchEntries => [AiEntry];

    /// <summary>
    /// Row 0 is a computer's: no local human plays, the match is watched as row 0's player (the match's <c>watch</c>, its start
    /// position's slot), with the fog of war off (<see cref="RevealsMap"/>). The remake's own.
    /// </summary>
    public bool Watching => slots[0].Kind == SlotKind.Computer;

    /// <summary>
    /// The match reveals the map: the <c>FogOfWar</c> combo's "disabled" (1), or a watched match (<see cref="Watching"/>), which
    /// shows the whole map whatever the combo says.
    /// </summary>
    public bool RevealsMap => FogOfWar == 1 || Watching;

    /// <summary>
    /// The tribe combo's entries by index, as the tribe property names they look up: the original's
    /// <see cref="TribeNames"/>, then every other named tribe of the registry in definition order (a mod's tribes, which
    /// the panel adds after the layout's entries as the text keys <c>!&lt;name&gt;</c>; the original offers only its
    /// table's tribes, docs/sim/tribes-content.md).
    /// </summary>
    public IReadOnlyList<string> Tribes { get; }

    /// <summary>
    /// The tribes the map gives its players and no loaded mod has: those of the mods it brings or needs, which are loaded when the match is
    /// entered (docs/remake/map-editor.md §6.1). Entries of the tribe combo after <see cref="Tribes"/>, so every row may choose them; another
    /// tribe of such a mod is not offered, since nothing names it before the mod is loaded.
    /// </summary>
    public IReadOnlyList<MapTribe> MapTribes { get; private set; } = Array.Empty<MapTribe>();

    /// <summary>
    /// The chosen map: its package's logical path; null before a map was chosen.
    /// </summary>
    public string? Map { get; private set; }

    /// <summary>
    /// The map's size in cells (<c>MapInfo +0x40</c>, <c>+0x44</c>).
    /// </summary>
    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>
    /// The map's start positions (<c>MapInfo +0x08</c>); their count is <c>MaxPlayer</c>.
    /// </summary>
    public IReadOnlyList<MapPos> StartPositions { get; private set; } = Array.Empty<MapPos>();

    /// <summary>
    /// <c>StartResources</c> combo, descriptor <c>+0x20</c> (<see cref="StartResourceLevels"/>): 0 high, 1 medium, 2 low, and the
    /// remake's 3 hardcore, the campaign's diamond (core.game's <c>patches/free-game.xml</c>; the original's combo has the first three).
    /// </summary>
    public int StartResources { get; set; } = MapStartResources;

    /// <summary>
    /// <c>WinCondition</c> combo, descriptor <c>+0x244</c>: 0 endless, 1 destroy all enemies, 2 conquer, 3 coin.
    /// </summary>
    public int WinCondition { get; set; }

    /// <summary>
    /// A mod's victory condition chosen in the <c>WinCondition</c> combo after the original's four (its name), or null: the
    /// win condition number decides (a remake addition, <see cref="MatchSetup.Victory"/>).
    /// </summary>
    public string? Victory { get; set; }

    /// <summary>
    /// <c>FogOfWar</c> combo, descriptor <c>+0x28</c>: 0 enabled, 1 disabled (the whole map revealed).
    /// </summary>
    public int FogOfWar { get; set; }

    /// <summary>
    /// The remake's own option, not the original's (<see cref="FreeGamePanel.GodModeElement"/>): 0 off, 1 the local player is a
    /// god (<see cref="MatchSetup.GodPlayers"/>, the match's <c>god=true</c>). Kept when the map changes, as the other options.
    /// </summary>
    public int GodMode { get; set; }

    /// <summary>
    /// The descriptor's slot <paramref name="index"/> as the rows show it (before the start re-indexes them).
    /// </summary>
    public MatchSlot Slot(int index) => slots[index];

    /// <summary>
    /// The tribe the map fixes for the row's start position (<see cref="FixedTribes"/>, docs/remake/map-editor.md §6), which the
    /// row shows and nobody changes; null when the map leaves it free. The row keeps its own choice under it, for a start position
    /// or a map that fixes none. The remake's own.
    /// </summary>
    public int? FixedTribe(int row) => fixedTribes.TryGetValue(start[row], out int tribe) ? tribe : null;

    /// <summary>
    /// The tribe the row plays: the map's where it fixes one, else the row's choice.
    /// </summary>
    public int TribeOfRow(int row) => FixedTribe(row) ?? slots[row].Tribe;

    /// <summary>
    /// The row's start position (the <c>PlayerHQ</c> button's user data).
    /// </summary>
    public int StartOf(int row) => start[row];

    /// <summary>
    /// <c>SetMap</c> S 005e8410: the map's slots into the descriptor; slot 0 the local human (or the watched computer with its
    /// difficulty); rows 1..7 that the map gives a human closed; each row on its own start position, the original's six rows on
    /// their own team (team = row; the remake's seventh and eighth row on none: each a side of its own, as a team of its own would
    /// be, and the button reaches their own teams, <see cref="CycleTeam"/>); start resources low. The map's colours, computer levels and closed or computer kinds stay,
    /// so the map decides which rows start closed and which as computers. The fog and win options keep their values.
    /// <para>
    /// A computer row's tribe is the map's when the tribe list has it (the map editor sets it per start position,
    /// map-editor.md §4.3); the player's row and every other row take their tribe combo's (the Bavarians when the combo gives
    /// none). The remake's own: the original writes every row's combo tribe over the map's, so the tribes stored in a map (each
    /// shipped map has one per slot) reach only its campaign start (the maintainer, 2026-12-11: a map's default tribe per start
    /// position, for the computers; the player keeps the tribe they chose).
    /// </para>
    /// </summary>
    /// <param name="path">the package's logical path</param>
    /// <param name="map">its world part</param>
    /// <param name="content">what the map notes of its mods' content: the names of <see cref="MapTribes"/></param>
    public void SetMap(string path, S2mMap map, MapContent? content = null)
    {
        Map = path;
        Width = map.Info.Width;
        Height = map.Info.Height;
        StartPositions = map.Info.StartPositions.Select(p => new MapPos(p.X, p.Y)).ToArray();
        fixedTribes = FixedTribes.Of(map);
        var fromMap = MatchSetups.MapSlots(map);
        MapTribes = fromMap.Take(StartPositions.Count).Where(s => s.Kind != SlotKind.Closed).Select(s => s.Tribe).Concat(fixedTribes.Values)
            .Distinct().Where(t => t != -1 && !registry.TryGetById(BaseKinds.Tribe, t, out _))
            .Select(t => content?.Find(BaseKinds.Tribe, t) is { } noted ? new MapTribe(t, noted.Key, noted.Name) : new MapTribe(t, $"{(uint)t:x8}", ""))
            .ToList();
        // a row that had chosen a tribe of the map before
        for (int r = 0; r < Rows; r++)
            if (tribeEntry[r] >= Tribes.Count) tribeEntry[r] = 0;
        // row 0 keeps the player's choice of who plays it (the remake's own: a computer the machine watches)
        var watched = Watching ? slots[0] : null;
        for (int i = 0; i < slots.Length; i++) slots[i] = fromMap[i];
        slots[0] = watched is { } w
            ? slots[0] with { Kind = SlotKind.Computer, AiLevel = w.AiLevel, Values = w.Values }
            : slots[0] with { Kind = SlotKind.LocalHuman };
        for (int r = 0; r < Rows; r++)
        {
            var s = slots[r];
            if (r > 0 && s.Kind is SlotKind.LocalHuman or SlotKind.RemoteHuman) s = s with { Kind = SlotKind.Closed };
            start[r] = r;
            int? mapTribe = r > 0 && s.Kind == SlotKind.Computer && s.Tribe != -1 && Enumerable.Range(0, TribeCount).Any(t => TribeOf(t) == s.Tribe)
                ? s.Tribe
                : null;
            // the original's team = row index for its six rows (as many as its team emblems, S 0087a7c8); the remake's seventh and
            // eighth none, a side of its own
            slots[r] = s with { Team = r < TeamEmblems.OriginalCount ? r : -1, Tribe = mapTribe ?? TribeOf(tribeEntry[r]) ?? FallbackTribe };
            Refresh(r);
        }
        StartResources = MapStartResources;
    }

    /// <summary>
    /// The row's type combo entry (<c>PlayerRow_Refresh</c> S 005e7830): 1 for a computer, else 0 (closed; row 0's player).
    /// </summary>
    public int TypeEntry(int row) => slots[row].Kind == SlotKind.Computer ? 1 : 0;

    /// <summary>
    /// Whether the row shows its difficulty list: a computer's row the map offers (<see cref="Active"/>). A human's or a closed
    /// row shows none, its place stays empty.
    /// </summary>
    public bool ShowsDifficulty(int row) => Active(row) && slots[row].Kind == SlotKind.Computer;

    /// <summary>
    /// The row's entry of <see cref="Difficulties"/> (<see cref="AiDifficulties.EntryOf(IReadOnlyList{AiDifficulty}, Sadk.Engine.Registry.Registry?, int, string?)"/>:
    /// its chosen profile's, else its level's); −1 for a row that is no computer's or a level the list lacks.
    /// </summary>
    public int DifficultyEntry(int row) => slots[row].Kind != SlotKind.Computer ? -1
        : AiDifficulties.EntryOf(Difficulties, registry, slots[row].AiLevel, slots[row].Values.GetValueOrDefault(AiDifficulties.Setting));

    /// <summary>
    /// The row's <c>PlayerDifficulty</c> (the remake's): a computer row's level and chosen profile from entry
    /// <paramref name="entry"/> of <see cref="Difficulties"/> (<see cref="AiDifficulties.Apply"/>: a level clears the profile, a
    /// profile sets it). Nothing for a row that shows no list or an entry past the list.
    /// </summary>
    public void SetDifficulty(int row, int entry)
    {
        if (row < 0 || row >= Rows || !ShowsDifficulty(row) || entry < 0 || entry >= Difficulties.Count) return;
        slots[row] = AiDifficulties.Apply(slots[row], Difficulties[entry]);
    }

    /// <summary>
    /// The row's tribe combo entry: the index of the slot's tribe name in <see cref="Tribes"/>, the last entry otherwise; where the
    /// map fixes the tribe (<see cref="FixedTribe"/>) that tribe's, −1 for one the list does not have.
    /// </summary>
    public int TribeEntry(int row) => FixedTribe(row) is { } tribe
        ? Enumerable.Range(0, TribeCount).Where(t => TribeOf(t) == tribe).DefaultIfEmpty(-1).First()
        : tribeEntry[row];

    /// <summary>
    /// <c>slotIndex &lt; startPositionCount</c>: the type combo is enabled.
    /// </summary>
    public bool InRange(int row) => (uint)row < (uint)StartPositions.Count;

    /// <summary>
    /// <c>InRange</c> and the row is a computer or row 0: the tribe combo is enabled and the team, colour and start buttons
    /// are shown (S 005e7ba4..005e7c26).
    /// </summary>
    public bool Active(int row) => InRange(row) && (slots[row].Kind == SlotKind.Computer || row == 0);

    /// <summary>
    /// <c>PlayerType</c> of rows 1..7 (S 005e8200): entry 0 closes the slot, entry 1 makes it a computer; the row's start position
    /// goes back to its index. Row 0 (the remake's own, the original's one entry does nothing): entry 0 the local human, entry 1 a
    /// computer, which this machine watches (<see cref="Watching"/>); its start position stays. A row that becomes a computer keeps
    /// the level its slot holds (a map's computer level) where the set-ups offer it, else takes the lowest offered
    /// (<see cref="AiDifficulties.StartLevel"/>); a row that is one already keeps its difficulty. The original's entries 1..3 set
    /// the level 0..2 here; the remake's row chooses it in <see cref="SetDifficulty"/>. Nothing for an entry past the two.
    /// </summary>
    public void SetType(int row, int entry)
    {
        if (row < 0 || row >= Rows || entry < 0 || entry > 1) return;
        var s = slots[row];
        if (entry == 0) s = s with { Kind = row == 0 ? SlotKind.LocalHuman : SlotKind.Closed };
        else if (s.Kind != SlotKind.Computer) s = s with { Kind = SlotKind.Computer, AiLevel = AiDifficulties.StartLevel(Difficulties, s.AiLevel) };
        slots[row] = s.Applicable(SlotSetting);
        if (row == 0) return;
        start[row] = row;
        Refresh(row);
    }

    /// <summary>
    /// <c>PlayerTribe</c> (S 005e8200, S 005e6be0): the tribe whose property name is the entry's, −1 when none. Nothing where the
    /// map fixes the tribe (<see cref="FixedTribe"/>).
    /// </summary>
    public void SetTribe(int row, int entry)
    {
        if (row < 0 || row >= Rows || FixedTribe(row) is not null) return;
        tribeEntry[row] = entry;
        slots[row] = slots[row] with { Tribe = TribeOf(entry) ?? -1 };
    }

    /// <summary>
    /// <c>PlayerTeam</c>: <c>team + 1</c>, and −1 (no team) once that reaches the rows that play (<see cref="Occupied"/>): a team per
    /// player at most, as the room's team button reaches (<c>OnCycleTeam</c> S 00453290). The original's free game wraps at 6
    /// (S 005e8050), the count of its rows and team icons; the remake's rows have eight, each with a team of its own when every
    /// player wants one (the maintainer, 2026-12-21: no cap). A team past the emblems shows its number (<see cref="TeamEmblems"/>).
    /// </summary>
    public void CycleTeam(int row)
    {
        int team = slots[row].Team + 1;
        slots[row] = slots[row] with { Team = team >= Math.Max(1, Occupied()) ? -1 : team };
    }

    /// <summary>
    /// The rows that play: those the map offers (<see cref="InRange"/>) that are not closed.
    /// </summary>
    public int Occupied()
    {
        int n = 0;
        for (int r = 0; r < Rows; r++)
            if (InRange(r) && slots[r].Kind != SlotKind.Closed) n++;
        return n;
    }

    /// <summary>
    /// <c>PlayerColor</c>: <c>(colour + 1) mod</c> the palette's colours (the original's <c>mod 8</c>).
    /// </summary>
    public void CycleColour(int row) => slots[row] = slots[row] with { Colour = (slots[row].Colour + 1) % Colours };

    /// <summary>
    /// The remake's slot column (<see cref="SlotColumn"/>): the slot setting <paramref name="name"/> (its full name) of the row's
    /// slot at <paramref name="value"/>, as text; null takes the row's own value away (the declared default). The value goes with
    /// the row to its start position (<see cref="Slots"/>). A chosen AI profile (<see cref="AiDifficulties.Setting"/>) is taken
    /// only as the difficulty list offers it (<see cref="AiDifficulties.ProfileCheck"/>), so a row never holds a profile not offered.
    /// </summary>
    public void SetValue(int row, string name, string? value)
    {
        // a row the map has no start position for shows no slot column and takes no value
        if (!InRange(row)) return;
        if (value is not null && !offeredProfile(name, value)) return;
        slots[row] = slots[row].WithValue(name, value);
    }

    /// <summary>
    /// <c>PlayerHQ</c>: <c>(start + 1) mod startPositionCount</c>. The original divides by a count of 0 unchecked; the remake
    /// leaves the start then.
    /// </summary>
    public void CycleStart(int row)
    {
        if (StartPositions.Count > 0) start[row] = (int)((uint)(start[row] + 1) % (uint)StartPositions.Count);
    }

    /// <summary>
    /// The start button rule (S 005e77c0): no two non-closed rows on the same start position or with the same colour, and
    /// endless or more than one side (over slots 0..7 with a kind: each without a team one side, each distinct team one). Only the
    /// rows the map has a start position for count (<see cref="InRange"/>): the start writes no other (<see cref="Slots"/>).
    /// </summary>
    public bool CanStart
    {
        get
        {
            var positions = new HashSet<int>();
            var colours = new HashSet<int>();
            for (int r = 0; r < Rows; r++)
            {
                if (slots[r].Kind == SlotKind.Closed || !InRange(r)) continue;
                if (!positions.Add(start[r]) || !colours.Add(slots[r].Colour)) return false;
            }
            return WinCondition == 0 || Sides() > 1;
        }
    }

    int Sides()
    {
        int sides = 0;
        var teams = new HashSet<int>();
        for (int r = 0; r < Rows; r++)
        {
            var s = slots[r];
            if (s.Kind == SlotKind.Closed || !InRange(r)) continue;
            if (s.Team < 0) sides++;
            else if (teams.Add(s.Team)) sides++;
        }
        return sides;
    }

    /// <summary>
    /// The slots the start hands to the world (<c>StartFreeGame</c> S 005e7350, step 3): the rows' data (kind, tribe, colour,
    /// team, computer level, name) copied first, then for each row in order written into the slot of its start position;
    /// a slot no row names keeps what it held. A row on a start position whose tribe the map fixes has the map's. The original writes closed rows as well, so an active row that chose a
    /// closed row's position is overwritten by it or exists twice (frontend-screens.md §3.4); <paramref name="activeOnly"/>
    /// is the fix the document recommends, which the free game's start uses (core.game fixes the original's bugs): only rows
    /// with a kind that the map has a start position for are written (a row past them is disabled and carries nothing, its kind
    /// from the map's data included) and every slot no active row names is closed. Each slot holds only the values its kind takes
    /// (<see cref="SlotSetting"/>).
    /// </summary>
    public IReadOnlyList<MatchSlot> Slots(bool activeOnly = false)
    {
        var copies = Enumerable.Range(0, Rows).Select(r => slots[r] with { Tribe = TribeOfRow(r) }).ToArray();
        var result = slots.ToArray();
        if (activeOnly)
            for (int i = 0; i < result.Length; i++) result[i] = result[i] with { Kind = SlotKind.Closed };
        for (int r = 0; r < Rows; r++)
        {
            if (activeOnly && (copies[r].Kind == SlotKind.Closed || !InRange(r))) continue;
            int p = start[r];
            if (p >= 0 && p < result.Length) result[p] = copies[r];
        }
        for (int i = 0; i < result.Length; i++) result[i] = result[i].Applicable(SlotSetting);
        return result;
    }

    /// <summary>
    /// The slot list of <c>core.game.match</c> (<see cref="MatchSetups.ParseSlots"/>): every slot as
    /// <c>kind:tribe:team:level:colour</c>, the tribe as its registry key (empty, the map's, for none), then its values of slot
    /// settings as <c>;name=value</c> (the base game's slots have none). Names are left to the map: the world names its computer
    /// players itself.
    /// </summary>
    public string SlotSpec(bool activeOnly = false) => string.Join(",", Slots(activeOnly).Select(s =>
    {
        var kind = s.Kind switch
        {
            SlotKind.Computer => "computer",
            SlotKind.LocalHuman => "human",
            SlotKind.RemoteHuman => "remote",
            _ => "closed",
        };
        var tribe = registry.TryGetById(BaseKinds.Tribe, s.Tribe, out var e) ? e.Key : MapTribes.FirstOrDefault(t => t.Id == s.Tribe)?.Key ?? "";
        var values = string.Concat(s.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $";{v.Key}={v.Value}"));
        return string.Create(CultureInfo.InvariantCulture, $"{kind}:{tribe}:{s.Team}:{s.AiLevel}:{s.Colour}{values}");
    }));

    /// <summary>
    /// The start: <c>core.game.match</c> with the chosen map, the slots of <see cref="Slots"/>, the start resources, the
    /// win condition and the fog option (disabled reveals the map; a watched match always, <see cref="RevealsMap"/>), the
    /// remake's god mode, <paramref name="back"/> as the way back, the loading panel while the world is built, and for a watched
    /// match the slot it shows (<c>watch</c>: row 0's start position, where <see cref="Slots"/> puts row 0).
    /// </summary>
    public Intent ToIntent(string back, bool activeOnly = false) => Intent.Of("core.game.match",
        ("map", Map ?? ""), ("slots", SlotSpec(activeOnly)), ("resources", StartResources), ("win", WinCondition),
        ("reveal", RevealsMap), ("god", GodMode == 1 ? "true" : "false"), ("back", back), ("loading", true), ("victory", Victory ?? ""),
        ("watch", Watching ? start[0] : -1));

    /// <summary>
    /// A start marker's place in a preview of <paramref name="previewWidth"/> × <paramref name="previewHeight"/>
    /// (<c>MapPreview_PlaceStartMarkers</c> S 005e7cc0): <c>x = w · startX / mapWidth</c>, <c>y = h · (mapHeight − startY − 1) /
    /// mapHeight</c>.
    /// </summary>
    public static (float X, float Y) MarkerAt(MapPos start, int width, int height, float previewWidth, float previewHeight) =>
        (previewWidth * start.X / width, previewHeight * (height - start.Y - 1) / height);

    int TribeCount => Tribes.Count + MapTribes.Count;

    void Refresh(int row)
    {
        var s = slots[row];
        for (int t = 0; t < TribeCount; t++)
            if (TribeOf(t) == s.Tribe) { tribeEntry[row] = t; break; }
    }

    /// <summary>
    /// The tribe whose property name is the entry's (<c>FindTribeIdByName</c> S 00546050 over <see cref="Tribes"/>), or the one of
    /// <see cref="MapTribes"/>.
    /// </summary>
    public int? TribeOf(int entry)
    {
        if (entry < 0 || entry >= TribeCount) return null;
        if (entry >= Tribes.Count) return MapTribes[entry - Tribes.Count].Id;
        foreach (var t in registry.Entries(BaseKinds.Tribe))
            if (t.Definition is TribeDef d && d.Name == Tribes[entry]) return t.Id;
        return null;
    }
}

/// <summary>
/// A tribe the chosen map gives a player and no loaded mod has (<see cref="FreeGameSetup.MapTribes"/>).
/// </summary>
/// <param name="Id">the id the map stores</param>
/// <param name="Key">its registry key, once its mod is loaded; the id in hex where the map does not note it</param>
/// <param name="Name">its name as the map notes it (<see cref="MapContentRow.Name"/>); empty where it does not</param>
public sealed record MapTribe(int Id, string Key, string Name)
{
    /// <summary>
    /// What the combo shows: the name, or that it is the map's.
    /// </summary>
    public string Text => Name.Length > 0 ? Name : "!core.game.freegame.maptribe";
}
