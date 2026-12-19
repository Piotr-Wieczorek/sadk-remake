using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Sadk.Engine.Simulation;
using Sadk.Slots.Generator;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The slots' source generator (docs/remake/mods.md §14, item 7) through Roslyn's generator driver: a <c>[Slot]</c>
/// interface gets its layer class, which compiles, carries the interface's mark and forwards every member (a query by
/// <c>in</c>, a <c>ref</c> and an <c>out</c> parameter, a default value, a member with a default body, a property, a member of a
/// base interface) to the layer below in the shape of the hand-written layers it replaces; a class of the layer's name the
/// project writes itself wins. <see cref="RuleLayerTests"/> holds the generated layers of the engine and core.game to the same
/// rules by reflection.
/// </summary>
public sealed class SlotsGeneratorTests
{
    static readonly ImmutableArray<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
        .Append(typeof(SlotAttribute).Assembly.Location)
        // the [ModApi] mark lives at the bottom of the engine's assemblies (Sadk.Formats), forwarded from Sadk.Engine
        .Append(typeof(Sadk.Engine.ModApiAttribute).Assembly.Location).Distinct()
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();

    static (Compilation Output, string[] Generated) Run(string source)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create("Probe", new[] { CSharpSyntaxTree.ParseText(source, parse) },
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create(new[] { new SlotsGenerator().AsSourceGenerator() }, parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        return (output, driver.GetRunResult().GeneratedTrees.Select(t => t.ToString()).ToArray());
    }

    static string[] Errors(Compilation output) =>
        output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).Select(d => d.ToString()).ToArray();

    const string Rules = """
        using Sadk.Engine;
        using Sadk.Engine.Simulation;
        namespace Probe;

        public readonly record struct CountQuery(int Player, int Amount);

        public interface IBase { int Old(in CountQuery q); }

        [ModApi]
        [Slot("probe.count")]
        public interface ICountRule : IBase
        {
            int Count(in CountQuery query);
            bool Try(ref int value, out string reason, int @default = 3, float scale = 0.5f);
            void Note(string? text);
            int Doubled(in CountQuery query) => Count(query) * 2;
            int Limit { get; }
        }

        [Slot("probe.kept")]
        public interface IKeptRule { int Kept(int x); }

        public abstract class KeptLayer(IKeptRule below) : StackedRule<IKeptRule>(below), IKeptRule
        {
            public virtual int Kept(int x) => Below.Kept(x) + 1000;
        }
        """;

    [Fact]
    public void ARuleInterfaceGetsItsLayerClassAndAHandWrittenOneWins()
    {
        var (output, generated) = Run(Rules);
        Assert.Empty(Errors(output));
        var layer = Assert.Single(generated);
        Assert.Contains("[global::Sadk.Engine.ModApi]", layer);
        Assert.Contains("public abstract class CountLayer(global::Probe.ICountRule below) : global::Sadk.Engine.Simulation.StackedRule<global::Probe.ICountRule>(below), global::Probe.ICountRule", layer);
        // one forwarding virtual per member, in the hand-written layers' shape
        Assert.Contains("public virtual int Count(in global::Probe.CountQuery query) => Below.Count(query);", layer);
        Assert.Contains("public virtual bool Try(ref int value, out string reason, int @default = 3, float scale = 0.5f) => Below.Try(ref value, out reason, @default, scale);", layer);
        Assert.Contains("public virtual void Note(string? text) => Below.Note(text);", layer);
        Assert.Contains("public virtual int Doubled(in global::Probe.CountQuery query) => Below.Doubled(query);", layer);
        Assert.Contains("get => Below.Limit;", layer);
        Assert.Contains("public virtual int Old(in global::Probe.CountQuery q) => Below.Old(q);", layer);
        Assert.DoesNotContain("KeptLayer", layer);
        var countLayer = output.GetTypeByMetadataName("Probe.CountLayer")!;
        Assert.True(countLayer.IsAbstract);
        Assert.Equal(6, countLayer.GetMembers().OfType<IMethodSymbol>().Count(m => m.IsVirtual && m.MethodKind is MethodKind.Ordinary or MethodKind.PropertyGet));
    }

    // the slot's two spellings: a rule under its deprecated name gets its layer as before, a piece registry gets none
    [Fact]
    public void TheDeprecatedNameGetsItsLayerAndAPieceRegistryNone()
    {
        var (output, generated) = Run("""
            using Sadk.Engine.Simulation;
            namespace Probe;

            #pragma warning disable SADK0005
            [GameRule("probe.old")]
            public interface IOldRule { int Old(int x); }
            #pragma warning restore SADK0005

            [Slot("probe.pieces", Pieces = true)]
            public interface IPiece { int Piece(int x); }
            """);
        Assert.Empty(Errors(output));
        var layer = Assert.Single(generated);
        Assert.Contains("public abstract class OldLayer(global::Probe.IOldRule below) : global::Sadk.Engine.Simulation.StackedRule<global::Probe.IOldRule>(below), global::Probe.IOldRule", layer);
        Assert.Null(output.GetTypeByMetadataName("Probe.PieceLayer"));
    }

    [Theory]
    [InlineData("IProductAmountRule", "ProductAmountLayer")]
    [InlineData("IStrikeRule", "StrikeLayer")]
    [InlineData("IAiAttackRule", "AiAttackLayer")]
    [InlineData("IVictoryConditionRule", "VictoryConditionLayer")]
    [InlineData("IChestOpenedRule", "ChestOpenedLayer")]
    public void TheLayerIsNamedAfterTheRule(string contract, string layer) => Assert.Equal(layer, SlotsGenerator.LayerName(contract));
}
