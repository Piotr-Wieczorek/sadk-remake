using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// One entry of a transport priority list (<c>NPlayer::GoodPriorities</c>, 8 bytes): a good's original id and its rank,
/// lower carried first (streets-transport.md §3.8).
/// </summary>
/// <remarks>
/// <para>
/// The player's transport settings (game-commands.md §3.4 "Goods"): the transport priority list (0x20021, 0x20022) and the
/// goods distribution weights (0x2001F, 0x20020), the settings the in-game settings and distribution panels send. The
/// original's executors check nothing. Where they would index the player table outside its slots, look up a good the property
/// database does not have, use a group the player does not have, or an entry beyond the group, or copy an empty list, the
/// original does not survive the command: a null or stray pointer, the CRT's invalid-parameter path (_invalid_parameter S
/// 006f26de, whose handler pointer only __init_pointers S 006f9cbd sets, to none, so it ends in __invoke_watson), or
/// vector::at's out_of_range (S 005c0f40). [deviation: crash]: the remake refuses those commands and changes nothing (each
/// command cites its executor).
/// </para>
/// </remarks>
public readonly record struct GoodRank(int Good, int Rank);

/// <summary>
/// <c>0x20021 GE_Good_MoveTransportPriority</c> (<c>EventData</c>: <c>count × {i32 good, i32 rank}</c>, the byte count
/// <c>count × 8</c>). The settings panel's confirm sends the whole edited list (<c>SendSetGoodPrioritiesCommand</c>
/// S 00783070); <c>HandleSetGoodPriorities</c> S 007844b0 replaces the sender's list with it, unchecked
/// (<see cref="GoodPriorities.Replace"/>). [deviation: crash] S 007844b0: an empty list is refused; the executor takes the
/// address of the first element of the empty vector it copies into, which reaches <c>_invalid_parameter_noinfo</c>
/// S 006f2702 and ends the original.
/// </summary>
[GameCommand("core.game.transportpriorities", Original = 0x20021)]
public sealed record SetTransportPriorities(IReadOnlyList<GoodRank> Entries) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (!PlayerTable.IsSlot(ctx.Sender)) return CommandResult.Refused("no-such-player");
        return Entries is null || Entries.Count == 0 ? CommandResult.Refused("empty-priorities") : CommandResult.Ok;
    }

    public void Execute(CommandContext ctx) => ctx.World.System<PlayerTable>()[ctx.Sender].Priorities.Replace(Entries);

    public bool Equals(SetTransportPriorities? other) =>
        other is not null && (ReferenceEquals(Entries, other.Entries) || (Entries ?? Array.Empty<GoodRank>()).SequenceEqual(other.Entries ?? Array.Empty<GoodRank>()));

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var e in Entries ?? Array.Empty<GoodRank>()) h.Add(e);
        return h.ToHashCode();
    }
}

/// <summary>
/// <c>0x20022 GE_Good_TransportPriorityReset</c> (<c>EventBase</c>; <c>HandleResetGoodPriorities</c> S 007828d0):
/// <c>GoodPriorities::Clear</c> S 005c28f0, then <c>InitFromGoodTable</c> S 005c2bf0: the sender's tribe defaults, an empty
/// but initialised list without a tribe. The original's interface never sends it.
/// </summary>
[GameCommand("core.game.transportprioritiesreset", Original = 0x20022)]
public sealed record ResetTransportPriorities() : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Senders.Slot(ctx);

    public void Execute(CommandContext ctx)
    {
        var player = ctx.World.System<PlayerTable>()[ctx.Sender];
        player.Priorities.Reset();
        // a good without a rank for the tribe was reported when the world was built
        player.Priorities.InitFromGoodTable(player.TribeDef, _ => { });
    }
}

/// <summary>
/// <c>0x2001F GE_Good_SetModifier</c> (<c>Event3Integer</c>: good id, entry index, weight as the float's bits). The six
/// sliders of the goods distribution panel send it on every change (<c>SendCommand_2001F</c> S 00781f60, from
/// <c>GoodArrangementPanel::OnSliderValueChanged</c> S 006412f0, with the group's id as the good). <c>HandleCommand_2001F</c>
/// S 00782000: the sender's group for the good (<c>FindGroupForGood</c> S 005c10f0), its entry <c>Entry</c>
/// (<c>vector::at</c>, S 005c0f40, unsigned), weight through <see cref="ArrangementEntry.SetWeight"/> (at least 0.001; a
/// NaN stays). The accumulators stay, so the next picks follow the new weight from the current rotation state.
/// </summary>
[GameCommand("core.game.distributionweight", Original = 0x2001F)]
public sealed record SetDistributionWeight(int Good, int Entry, float Weight) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var found = Distribution.Group(ctx, Good, out var group);
        if (!found.Accepted) return found;
        return (uint)Entry < (uint)group!.Entries.Count ? CommandResult.Ok : CommandResult.Refused("no-such-entry");
    }

    public void Execute(CommandContext ctx)
    {
        Distribution.Group(ctx, Good, out var group);
        group!.Entries[Entry].SetWeight(Weight);
    }
}

/// <summary>
/// <c>0x20020 GE_Good_ResetModifier</c> (payload +0x10: the good id; <c>HandleCommand_20020</c> S 00781f20): every entry of
/// the sender's group for the good back to its building type's default weight
/// (<see cref="ArrangementGroup.ResetToDefaults"/>). [known] No sender in this build: the immediate 0x20020 appears only in
/// <c>NComm_InitEventTypeNameMap</c> (S 00423366). The executor S 00781f20 reads only the sender slot and +0x10, and the receiver
/// decodes an event by its class tag, so the remake sends it as an <c>Event1Integer</c>, which the original accepts; the
/// original's own class choice does not exist in the binary.
/// </summary>
[GameCommand("core.game.distributionreset", Original = 0x20020)]
public sealed record ResetDistribution(int Good) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Distribution.Group(ctx, Good, out _);

    public void Execute(CommandContext ctx)
    {
        Distribution.Group(ctx, Good, out var group);
        group!.ResetToDefaults(ctx.World.Registry!);
    }
}

static class Distribution
{
    /// <summary>
    /// The sender's distribution group for a good, as both executors find it, each check a [deviation: crash] (the command is
    /// refused where the original reads out of its tables): a slot of the player table, a good the
    /// registry has (<c>PropertiesDb::GetGoodProperty</c> S 00547560 dereferences <c>end()</c> for an unknown id), a group
    /// for it (<c>FindGroupForGood</c> returns null, which the executors use unchecked).
    /// [decision: closed — the shared validation of the two distribution commands]
    /// </summary>
    public static CommandResult Group(CommandContext ctx, int good, out ArrangementGroup? group)
    {
        group = null;
        if (!PlayerTable.IsSlot(ctx.Sender)) return CommandResult.Refused("no-such-player");
        if (ctx.World.Registry is not { } registry || !registry.TryGetById(BaseKinds.Good, good, out var entry)
            || entry.Definition is not GoodDef def)
            return CommandResult.Refused("no-such-good");
        group = ctx.World.System<PlayerTable>()[ctx.Sender].Arrangement.FindGroupForGood(def);
        return group is null ? CommandResult.Refused("no-such-group") : CommandResult.Ok;
    }
}
