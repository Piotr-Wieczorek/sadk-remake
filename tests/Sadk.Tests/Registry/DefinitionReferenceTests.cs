using System.Runtime.CompilerServices;
using System.Text;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Registry;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// The reference for modders (docs/remake/mods.md §14.1): every entry written as XML (<see cref="DefinitionWriter"/>) and the
/// guide to the fields (<see cref="DefinitionGuide"/>).
/// </summary>
public sealed class DefinitionReferenceTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static Type? TypeOf(string name) =>
        new[] { typeof(BuildingDef).Assembly, typeof(Core.Game.Logic.GoodRulesDef).Assembly }.SelectMany(a => a.GetTypes()).FirstOrDefault(t => t.Name == name);

    /// <summary>
    /// The base game's entries written as updates and read onto entries of the same types with nothing but their defaults are
    /// the base game's entries: the same checksum for each and for the whole, and the same text again (the presentation's
    /// members, which no checksum holds).
    /// </summary>
    [Fact]
    public void TheWrittenEntriesReadBackTheSame()
    {
        if (!MatchKit.Available) return;
        var game = MatchKit.Registry;
        var blank = new Registry();
        BaseKinds.Register(blank, "engine");
        foreach (var e in game.Kinds.SelectMany(k => k.Entries))
            blank.Define(e.Kind.Name, e.Key, (Def)Activator.CreateInstance(e.Definition.GetType())!, e.Owner, e.OriginalId);

        var writer = new DefinitionWriter(game);
        var files = game.Kinds.Select(k => (Name: $"{k.Name}.xml", Text: writer.File(k, k.Name))).ToList();
        var errors = XmlDefinitions.Apply(blank, "reference", DataSubStage.Updates, files.Select(f => (f.Name, Encoding.UTF8.GetBytes(f.Text))), TypeOf);
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(20).Select(d => $"{d.Source}: {d.Message}")));
        blank.Freeze();

        var differ = game.Kinds.SelectMany(k => k.Entries).Where(e => blank.Get(e.Kind.Name, e.Key).Checksum != e.Checksum).Select(e => e.ToString()).ToList();
        Assert.True(differ.Count == 0, $"{differ.Count} entries differ: {string.Join(", ", differ.Take(20))}");
        Assert.Equal(game.Checksum, blank.Checksum);
        var rewriter = new DefinitionWriter(blank);
        foreach (var (kind, file) in blank.Kinds.Zip(files)) Assert.Equal(file.Text, rewriter.File(kind, kind.Name));
    }

    /// <summary>
    /// <c>src/Sdk/definitions.md</c> is the guide the code's types make: every kind, every field of every definition.
    /// </summary>
    [Fact]
    public void TheGuideListsEveryField()
    {
        var registry = new Registry();
        BaseKinds.Register(registry, "engine");
        var guide = new DefinitionGuide(registry, [typeof(TribeDef).Assembly, typeof(Core.Game.Logic.GoodRulesDef).Assembly]).Write(ModdingReference.GuideIntroduction);
        foreach (var kind in registry.Kinds) Assert.Contains($"### `{kind.Name}`: ", guide);
        foreach (var field in new[] { "| `ProductionTime` | number |", "| `Costs` | list of: [GoodAmount](#goodamount) |", "| `DoubledByCornSacrifice` |" }) Assert.Contains(field, guide);
        var file = Path.Combine(Repo(), "src", "Sdk", "definitions.md");
        Assert.True(File.ReadAllText(file).ReplaceLineEndings("\n") == guide,
            "src/Sdk/definitions.md is not what the definitions are now: dotnet run --project src/Sadk.Headless -- defs --guide=src/Sdk/definitions.md");
    }

    /// <summary>
    /// A good exchange's good stands beside the effect's four numbers (a property set after the record's constructor), named by
    /// its key like every other reference.
    /// </summary>
    [Fact]
    public void ASacrificeEffectNamesItsGood()
    {
        var r = new Registry();
        BaseKinds.Register(r, "engine");
        r.Define(BaseKinds.Good, "plank", new GoodDef { Name = "Plank" }, "core.game", 0x303);
        var errors = XmlDefinitions.Apply(r, "mod", DataSubStage.Definitions, [("defs/a.xml", Encoding.UTF8.GetBytes("""
            <Defs>
              <Sacrifice key="mod.planks" Name="Planks" Category="Exchange">
                <Effects><Item Type="FunctionGoodExchange" Arg2="3" Threshold="1" Good="plank"/></Effects>
              </Sacrifice>
            </Defs>
            """))]);
        Assert.Empty(errors);
        r.Freeze();
        var effect = Assert.Single(r.Get(BaseKinds.Sacrifice, "mod.planks").As<SacrificeDef>().Effects);
        Assert.Equal("plank", effect.Good?.Entry?.Key);
        Assert.Equal((3, 1), (effect.Arg2, effect.Threshold));
    }
}
