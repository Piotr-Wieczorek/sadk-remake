using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace PanelMod;

// The components on screen (docs/remake/mod-api.md §5.6): a treasury on every player, whose section shows in the player's
// panel of the top bar with a row of the mod's own kind (ComponentStars, drawn by the client part's StarsRow) and a button
// that spends it for the player; a season on the world, whose section shows beside the quest log.

/// <summary>
/// A row of the mod's own: <see cref="Count"/> stars of <see cref="Of"/>.
/// </summary>
public sealed record ComponentStars(int Count, int Of) : ComponentRow;

/// <summary>
/// The treasury of every player: a coin every <c>every</c> ticks (a parameter, 10 by default) up to 100; action 1 spends it,
/// for its own player only.
/// </summary>
[SlotImplementation(Name)]
public sealed class TreasuryType : IComponentType
{
    public const string Name = "panelmod.treasury";

    public string? AttachTo => ComponentHolder.PlayerKind;

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new TreasuryState(component.Use.Int("every", 10));

    public CommandResult Validate(ComponentState state, int action, in ComponentContext component, CommandContext command) =>
        action != 1 ? CommandResult.Refused("component-action")
        : component.Holder.Id != command.Sender ? CommandResult.Refused("not-owner")
        : CommandResult.Ok;

    public void Execute(ComponentState state, int action, in ComponentContext component, CommandContext command) => ((TreasuryState)state).Coins = 0;
}

/// <summary>
/// The treasury's coins and the ticks toward the next.
/// </summary>
public sealed class TreasuryState(int every) : ComponentState, IInspectable
{
    public const int Most = 100;

    public int Coins { get; set; }

    int ticks;

    public override void Tick(in ComponentContext component)
    {
        if (Coins >= Most || ++ticks < every) return;
        ticks = 0;
        Coins++;
    }

    public override void Save(SaveWriter w)
    {
        w.Int32(Coins);
        w.Int32(ticks);
    }

    public override void Load(SaveReader r, SaveLoad load)
    {
        Coins = r.Int32();
        ticks = r.Int32();
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Coins);
        w.Int32(ticks);
    }

    public string Title => "Treasury";

    public void Describe(in ComponentContext component, List<ComponentRow> rows)
    {
        rows.Add(new ComponentText("Coins put by for the realm"));
        rows.Add(new ComponentBar("Coins", Coins, Most));
        if (component.World.Registry is { } registry && registry.TryGet(BaseKinds.Good, "pretzel", out var pretzel))
            rows.Add(new ComponentGood(pretzel, Coins / 10));
        rows.Add(new ComponentStars(Coins / 20, Most / 20));
        rows.Add(new ComponentButton("Spend", 1));
    }
}

/// <summary>
/// The season of the world: the days of the match, a day every 100 ticks, in seasons of 30 days.
/// </summary>
[SlotImplementation(Name)]
public sealed class SeasonType : IComponentType
{
    public const string Name = "panelmod.season";

    public string? AttachTo => ComponentHolder.WorldKind;

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new SeasonState();
}

/// <summary>
/// The season's ticks.
/// </summary>
public sealed class SeasonState : ComponentState, IInspectable
{
    public int Ticks { get; set; }

    public override void Tick(in ComponentContext component) => Ticks++;

    public override void Save(SaveWriter w) => w.Int32(Ticks);

    public override void Load(SaveReader r, SaveLoad load) => Ticks = r.Int32();

    public override void WriteChecksum(ChecksumWriter w) => w.Int32(Ticks);

    public string Title => "Season";

    public void Describe(in ComponentContext component, List<ComponentRow> rows)
    {
        int day = Ticks / 100;
        rows.Add(new ComponentText($"Season {day / 30 + 1}"));
        rows.Add(new ComponentBar("Days", day % 30, 30));
    }
}
