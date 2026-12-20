using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace ComponentMod;

/// <summary>
/// A brewery's yeast stock (mods.md §14.2, the acceptance): <c>&lt;Component use="brewery.yeast" limit="6" every="40"/&gt;</c>
/// grows by one unit per <c>every</c> ticks in which the building's production cycle runs, up to <c>limit</c>; its section
/// shows the stock as a bar and a button that empties it by command (action 1, the owner's only).
/// </summary>
[SlotImplementation(Name)]
public sealed class YeastType : IComponentType
{
    public const string Name = "brewery.yeast";

    /// <summary>
    /// The action of the section's button.
    /// </summary>
    public const int Empty = 1;

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry)
    {
        if (use.Int("limit", 6) < 1) yield return "limit must be 1 or more";
        if (use.Int("every", 40) < 1) yield return "every must be 1 or more";
    }

    public ComponentState Create(in ComponentContext component) => new YeastState(component.Use.Int("limit", 6), component.Use.Int("every", 40));

    public CommandResult Validate(ComponentState state, int action, in ComponentContext component, CommandContext command) =>
        action != Empty ? CommandResult.Refused("component-action")
        : command.World.System<VillageSystem>().ById(component.Entity)?.Owner != command.Sender ? CommandResult.Refused("not-owner")
        : CommandResult.Ok;

    public void Execute(ComponentState state, int action, in ComponentContext component, CommandContext command)
    {
        var yeast = (YeastState)state;
        yeast.Yeast = 0;
        yeast.Progress = 0;
    }
}

/// <summary>
/// The yeast stock of one brewery.
/// </summary>
public sealed class YeastState(int limit, int every) : ComponentState, IInspectable
{
    public int Limit { get; } = limit;

    public int Every { get; } = every;

    public int Yeast { get; set; }

    /// <summary>
    /// The ticks of production towards the next unit.
    /// </summary>
    public int Progress { get; set; }

    public override void Tick(in ComponentContext component)
    {
        if (Yeast >= Limit || component.World.System<VillageSystem>().ById(component.Entity) is not { Production.CycleRunning: true }) return;
        if (++Progress < Every) return;
        Progress = 0;
        Yeast++;
    }

    public override void Save(SaveWriter w)
    {
        w.Int32(Yeast);
        w.Int32(Progress);
    }

    public override void Load(SaveReader r, SaveLoad load)
    {
        Yeast = Math.Clamp(r.Int32(), 0, Limit);
        Progress = r.Int32();
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Yeast);
        w.Int32(Progress);
    }

    public string Title => "!YEAST";

    public void Describe(in ComponentContext component, List<ComponentRow> rows)
    {
        rows.Add(new ComponentBar("!YEAST_STOCK", Yeast, Limit));
        rows.Add(new ComponentButton("!EMPTY", YeastType.Empty));
    }
}
