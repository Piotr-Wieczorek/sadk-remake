using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Settler classes of a mod that answer the work views (SettlerWorkViewTests), and construction builders over the piece and
// over the deprecated rule (ConstructionBuilderTests).

/// <summary>
/// <c>settler.npc</c> replaced: every NPC is a <see cref="Surveyor"/>, a class of its own.
/// </summary>
[SlotImplementation(SettlerClassNames.Npc)]
public sealed class SurveyorClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new Surveyor(init);
}

/// <summary>
/// A settler of a mod's own class (<see cref="NamedSettler"/>) that faces the cell it surveys: its work target, its site (one
/// cell east), a street of its own and an animation speed, all from its saved members; it marks its render inputs where it
/// writes them, unless <see cref="Unmarked"/> (a test of the check).
/// </summary>
public sealed class Surveyor(SettlerInit init) : NamedSettler(init)
{
    [Saved] public MapPos Surveyed = MapPos.None;

    [Saved] public EntityId Street = EntityId.None;

    /// <summary>
    /// Writes without the mark.
    /// </summary>
    public bool Unmarked;

    public void Survey(MapPos cell, EntityId street)
    {
        Surveyed = cell;
        Street = street;
        if (!Unmarked) MarkRenderInputs();
    }

    static FinePos At(MapPos c) => new(c.X * 64, c.Y * 64);

    public override FinePos? WorkTarget => Surveyed.IsNone ? null : At(Surveyed);

    public override FinePos? SiteTarget => Surveyed.IsNone ? null : At(new MapPos(Surveyed.X + 1, Surveyed.Y));

    public override EntityId CarrierStreet => Street;

    public override float? WorkAnimSpeed => Surveyed.IsNone ? null : 1.5f;

    protected override void UpdateState(int state) { }
}

/// <summary>
/// <c>settler.npc</c> replaced: every NPC is a <see cref="PointingNpc"/>, derived from the base game's NPC.
/// </summary>
[SlotImplementation(SettlerClassNames.Npc)]
public sealed class PointingNpcClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new PointingNpc(init);
}

/// <summary>
/// The base game's NPC that faces a cell it points at as its site, and keeps the NPC's answers (none) for the rest.
/// </summary>
public sealed class PointingNpc(SettlerInit init) : Npc(init)
{
    [Saved] public MapPos Pointed = MapPos.None;

    public void Point(MapPos cell)
    {
        Pointed = cell;
        MarkRenderInputs();
    }

    public override FinePos? SiteTarget => Pointed.IsNone ? null : new FinePos(Pointed.X * 64, Pointed.Y * 64);
}

/// <summary>
/// <c>construction.builder</c> over core.game's: counts the finished builders, then the base game's (or the deprecated rule's)
/// handling below.
/// </summary>
[SlotImplementation(ConstructionNames.Builder)]
public sealed class CountingConstructionBuilder(IConstructionBuilder below) : CoreGameConstructionBuilder(below)
{
    public static int Finishes;

    public override void Finished(in ConstructionBuilderContext c)
    {
        Finishes++;
        base.Finished(c);
    }
}

#pragma warning disable SADK0006 // a mod written for 0.3: its layer of the deprecated rule
/// <summary>
/// A layer of the deprecated rule <c>construction.builderFinished</c>, as a mod written for 0.3 has it: counts, then the rule
/// below (the original's).
/// </summary>
[SlotImplementation]
public sealed class CountingBuilderFinished(IBuilderFinishedRule below) : BuilderFinishedLayer(below)
{
    public static int Finishes;

    public override void Finish(in BuilderFinishedQuery query)
    {
        Finishes++;
        base.Finish(query);
    }
}
#pragma warning restore SADK0006
