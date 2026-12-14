using Core.Game.Rendering.FreeGame;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// What a player does to get into a room (<see cref="RoomEntry"/>).
/// </summary>
public enum RoomStep
{
    /// <summary>
    /// The session is made or joined: the right mods are loaded.
    /// </summary>
    Go,

    /// <summary>
    /// The room's map is entered first, with its mods loaded and its code allowed: the overlay is opened again with the map, which the
    /// gate lets in (<see cref="IMapMode"/>).
    /// </summary>
    Enter,

    /// <summary>
    /// The player cannot take part; the text says why.
    /// </summary>
    Refuse,

    /// <summary>
    /// What is missing comes from the host first (<see cref="RoomVerdict.Wanted"/>, docs/remake/multiplayer.md §4): the room's map, or the
    /// mods of the host's set that are not here; then the way in is looked at again.
    /// </summary>
    Fetch,
}

/// <summary>
/// <see cref="RoomEntry"/>'s answer.
/// </summary>
/// <param name="Step">what comes next</param>
/// <param name="Map">the installed map's logical path; empty when there is none</param>
/// <param name="Text">a line for the player, in the game's language: why not, or what the map brings; empty for nothing to say</param>
public sealed record RoomVerdict(RoomStep Step, string Map, string Text)
{
    /// <summary>
    /// What to fetch from the host with <see cref="RoomStep.Fetch"/>.
    /// </summary>
    public IReadOnlyList<AssetRequest> Wanted { get; init; } = Array.Empty<AssetRequest>();
}

/// <summary>
/// The way into a room of the LAN or the lobby when its map brings or needs mods (docs/remake/map-editor.md §6.3; mods.md §9.2): the
/// join hash covers the match set, so the set for the room's map is loaded before the session is made or joined, at the host and at every
/// player. It reads what a room needs (<see cref="RoomNeeds"/>) against this computer's maps and mods and says in words what is
/// missing: the map, another version of it, a mod it requires, the player's word for its code, another mod of the host's, another version of
/// the game.
/// </summary>
public sealed class RoomEntry
{
    /// <summary>
    /// The reason a host closes its room with when it opens again on a map with other mods; a text key.
    /// </summary>
    public const string Reopens = "!core.game.room.reopens";

    readonly VirtualFileSystem vfs;
    readonly MapGate? gate;
    readonly MatchIdentity identity;

    /// <param name="vfs">the game's file system</param>
    /// <param name="gate">the gate maps are entered by; null in a run without modes, whose set stays as it is</param>
    /// <param name="identity">the loaded mod set's (<see cref="MatchIdentity.Of(SimulationCatalog, Sadk.Engine.Registry.Registry?)"/>)</param>
    public RoomEntry(VirtualFileSystem vfs, MapGate? gate, MatchIdentity identity)
    {
        this.vfs = vfs;
        this.gate = gate;
        this.identity = identity;
        Own = RoomNeeds.Of(identity);
    }

    /// <summary>
    /// The way for an overlay of the game's.
    /// </summary>
    public static RoomEntry Of(ModContext ctx) =>
        new(ctx.Vfs, ctx.Maps, ctx.Simulation is { } simulation ? MatchIdentity.Of(simulation, ctx.Registry) : new MatchIdentity());

    /// <summary>
    /// What this peer plays with.
    /// </summary>
    public RoomNeeds Own { get; }

    /// <summary>
    /// The join hash of the loaded set.
    /// </summary>
    public int ContentHash => Own.ContentHash;

    /// <summary>
    /// What a map brings and needs; null for a map that does not read.
    /// </summary>
    public MapOutlook? Look(string map) => gate?.Look(map);

    /// <summary>
    /// The map a room plays as the gate is asked for it: everyone runs its code; a joining player's set takes the host's mods
    /// (<paramref name="needs"/>, mods.md §9.2), a host's is its own.
    /// </summary>
    public static MapUse UseOf(string map, RoomNeeds? needs = null) =>
        new(map, RunsScript: true, CodeRequired: true) { Room = needs is { Mods.Count: > 0 } ? RoomFetch.RoomModsOf(needs) : null };

    /// <summary>
    /// What the host's room on a map needs of its players, with the map's set loaded.
    /// </summary>
    public RoomNeeds NeedsOf(string map, string name, NetGuid guid) =>
        RoomNeeds.Of(identity, name, guid, MatchMaps.HashOf(vfs, map) ?? "", RunsCode(map));

    bool RunsCode(string map) => Look(map) is { } look && (look.Set.Code.Count > 0 || look.Map.Scripts.Count > 0);

    /// <summary>
    /// Whether a host can open a room on one of its maps, and whether the map's set has to be loaded first.
    /// </summary>
    public RoomVerdict Host(string map)
    {
        if (Look(map) is not { } look) return new(RoomStep.Go, map, "");
        if (look.Refused) return new(RoomStep.Refuse, map, string.Join(" ", look.Reasons));
        return new(gate!.Peek(UseOf(map)).Step == MapStep.Enter ? RoomStep.Go : RoomStep.Enter, map, look.Line);
    }

    /// <summary>
    /// Whether this player can join a room that needs <paramref name="needs"/>. Only with the map's set loaded is the host's set
    /// compared; before that, what the map itself asks for is.
    /// </summary>
    public RoomVerdict Join(RoomNeeds needs)
    {
        if (needs.MapGuid.Value == Guid.Empty) return Compare(needs, "", "");
        // without the gate (a run without modes) nothing is fetched, nor a set switched
        var share = gate?.Share;
        if (MatchMaps.FindByGuid(vfs, needs.MapGuid.Value, needs.MapHash) is not { } map)
        {
            if (share is not null)
                return new(RoomStep.Fetch, "", Locale.Format("!core.game.room.fetchmap", needs.MapName))
                {
                    Wanted = new[] { new AssetRequest(SharedAsset.Map, needs.MapGuid.Value.ToString("N"), "", needs.MapHash) },
                };
            if (MatchMaps.FindByGuid(vfs, needs.MapGuid.Value) is { } other)
                return new(RoomStep.Refuse, other.Path, Locale.Format("!core.game.room.othermap", other.Name));
            return new(RoomStep.Refuse, "", needs.Mods.Count == 0
                ? Locale.Format("!core.game.room.nomap", needs.MapName)
                : Locale.Format("!core.game.room.nomapmods", needs.MapName, string.Join(", ", needs.Mods.Select(m => $"{m.Id} {m.Version}"))));
        }
        if (Look(map.Path) is not { } look) return Compare(needs, map.Path, "");
        var decision = gate!.Peek(UseOf(map.Path, share is null ? null : needs));
        var missing = decision.Set.Missing.Where(m => m.Reason == MissingReason.FromHost).ToList();
        if (missing.Count > 0)
            return new(RoomStep.Fetch, map.Path, Locale.Format("!core.game.room.fetchmods", string.Join(", ", missing.Select(m => $"{m.Need.Id} {VersionOf(needs, m.Need.Id)}"))))
            {
                Wanted = missing.Select(m => new AssetRequest(SharedAsset.Mod, m.Need.Id, VersionOf(needs, m.Need.Id), m.Need.ContentHash)).ToList(),
            };
        return decision.Step switch
        {
            MapStep.Enter => Compare(needs, map.Path, look.Line),
            MapStep.Ask => new(RoomStep.Enter, map.Path, Locale.Format("!core.game.room.asks", look.Line)),
            MapStep.Refuse when decision.CodeRequired => new(RoomStep.Refuse, map.Path, Locale.Fetch("!core.game.room.declined")),
            // the player's words for what is missing when the map's own needs refuse it, else what the gate found
            MapStep.Refuse => new(RoomStep.Refuse, map.Path, look.Refused || decision.Problems.Count == 0 ? string.Join(" ", look.Reasons)
                : string.Join(" ", decision.Problems.Select(p => p.Message))),
            _ => new(RoomStep.Enter, map.Path, look.Line),
        };
    }

    static string VersionOf(RoomNeeds needs, string id) => needs.Mods.FirstOrDefault(m => m.Id == id).Version ?? "";

    /// <summary>
    /// Keeps what a fetch brought and lets the game take it in; the text of what went wrong, null when all is kept.
    /// </summary>
    public string? Keep(RoomFetch fetch)
    {
        if (gate?.Share is not { } share) return null;
        if (fetch.Failure is { } failure) return Say(failure);
        try { fetch.Store(share.ModsFolder); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Locale.Format("!core.game.room.fetchfailed", e.Message);
        }
        share.Refresh();
        return null;
    }

    /// <summary>
    /// A host's refusal or a failed fetch in words.
    /// </summary>
    public static string Say(string refusal) => AssetRefusal.Parse(refusal) switch
    {
        ({ } key, var args) when key.StartsWith('!') => Locale.Format("!core.game.room.fetchfailed", Locale.Format(key, args)),
        var (text, _) => Locale.Format("!core.game.room.fetchfailed", text),
    };

    /// <summary>
    /// What a host serves of its room on the file channel (<see cref="AssetServer"/>); null in a run without the gate.
    /// </summary>
    public AssetServer? Serve(NetSession session) =>
        gate?.Share is { } share ? new AssetServer(session.Files, new RoomAssets(vfs, () => session.Description.Needs, share.Loaded).Provide) : null;

    RoomVerdict Compare(RoomNeeds needs, string map, string line)
    {
        if (needs.ContentHash == ContentHash) return new(RoomStep.Go, map, line);
        var mods = needs.Differences(Own);
        if (mods.Count > 0)
            return new(RoomStep.Refuse, map, Locale.Format("!core.game.room.othermods", string.Join("; ", mods.Select(Text))));
        return new(RoomStep.Refuse, map, needs.Engine != Own.Engine
            ? Locale.Format("!core.game.room.otherengine", needs.Engine, Own.Engine)
            : Locale.Fetch("!core.game.room.otherbuild"));
    }

    static string Text(ModDifference d) =>
        d.Own is null ? Locale.Format("!core.game.room.mod.missing", d.Id, d.Host!)
        : d.Host is null ? Locale.Format("!core.game.room.mod.extra", d.Id, d.Own)
        : d.Host == d.Own ? Locale.Format("!core.game.room.mod.otherfiles", d.Id, d.Own)
        : Locale.Format("!core.game.room.mod.otherversion", d.Id, d.Host, d.Own);

    /// <summary>
    /// The loaded set is a room's map's: outside the room the player's own is loaded again.
    /// </summary>
    public bool HoldsMapSet => gate?.Peek(null).Step == MapStep.Switch;

    /// <summary>
    /// Leaves something to the overlay that opens after the set was switched; without a gate nothing switches it.
    /// </summary>
    public void Leave(string overlay, RoomCarry carry)
    {
        if (gate is null) carry.Dispose();
        else gate.Handover.Put(overlay, carry);
    }

    /// <summary>
    /// What the overlay before the switch left.
    /// </summary>
    public RoomCarry? Take(string overlay) => gate?.Handover.Take<RoomCarry>(overlay);

    /// <summary>
    /// The map a new room opens with: the first the original's lobby would offer (<c>MP_</c>) that asks for nothing.
    /// </summary>
    public FreeGameMap? FirstMap(IReadOnlyList<FreeGameMap> maps)
    {
        bool Plain(FreeGameMap m) => Look(m.Path) is not { Map.Any: true };
        return maps.FirstOrDefault(m => m.IsMp && Plain(m)) ?? maps.FirstOrDefault(Plain) ?? (maps.Count > 0 ? maps[0] : null);
    }
}

/// <summary>
/// What a room's host goes on with when the room opens again on a map with other mods.
/// </summary>
/// <param name="StartResources">the room's start resources</param>
/// <param name="WinCondition">its win condition</param>
/// <param name="FogOfWar">its fog of war</param>
/// <param name="Password">its password, empty for none</param>
public sealed record RoomSettings(sbyte StartResources, sbyte WinCondition, sbyte FogOfWar, string Password);

/// <summary>
/// A line for the list of rooms.
/// </summary>
/// <param name="Text">the line, in the game's language</param>
/// <param name="IsError">shown in red</param>
/// <param name="Box">shown in a box as well: a reason the line may be too short for</param>
public sealed record RoomStatus(string Text, bool IsError = false, bool Box = false);

/// <summary>
/// What an overlay of rooms leaves to the one that opens after the mod set was switched for a room's map, or back
/// (<see cref="SetHandover"/>). None of it belongs to a mod.
/// </summary>
public sealed class RoomCarry : IDisposable
{
    /// <summary>
    /// The lobby's connection, logged in, without handlers; null for the LAN.
    /// </summary>
    public Sadk.Net.Lobby.TinCatLobbyClient? Lobby { get; init; }

    /// <summary>
    /// The settings of the host's room that closed for the switch.
    /// </summary>
    public RoomSettings? Room { get; init; }

    /// <summary>
    /// The password typed for the room that is joined after the switch.
    /// </summary>
    public string? JoinPassword { get; init; }

    /// <summary>
    /// What the list says.
    /// </summary>
    public RoomStatus? Status { get; init; }

    public void Dispose() => Lobby?.Dispose();
}
