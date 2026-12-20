using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The rule layer classes (docs/remake/mod-surface.md §3.1 P2), written by the slots' source generator: every game rule of
/// the engine and core.game has one abstract layer class whose members forward to the layer below, a layer that leaves a member to the interface's default while a layer
/// below answers it is warned of, the shipped mods' wrapping layers derive from the layer classes, and their recorded stacks
/// stay what they were.
/// </summary>
public sealed class RuleLayerTests
{
    /// <summary>
    /// The assemblies that declare the game's rules: the engine's and core.game's, the presentation rules' too (the engine's
    /// presentation and core.game's client code).
    /// </summary>
    static IEnumerable<Assembly> RuleAssemblies() => new[]
    {
        typeof(RuleSet).Assembly, typeof(Core.Game.CoreGameMod).Assembly,
        typeof(Sadk.Presentation.Audio.AudioService).Assembly, typeof(Core.Game.Rendering.Audio.CoreGameAudible).Assembly,
    };

    /// <summary>
    /// The name of the simulation or presentation rule a type declares, or null.
    /// </summary>
    static string? RuleName(Type t) => RuleSet.NameOf(t) ?? PresentationRules.NameOf(t);

    /// <summary>
    /// The rule a layer class is for: <c>TRule</c> when the class derives from <see cref="StackedRule{TRule}"/> directly.
    /// </summary>
    static Type? RuleOf(Type t) =>
        t.BaseType is { IsGenericType: true } b && b.GetGenericTypeDefinition() == typeof(StackedRule<>) ? b.GetGenericArguments()[0] : null;

    /// <summary>
    /// The layer class's name for a rule interface: without the leading <c>I</c> and the trailing <c>Rule</c>, with <c>Layer</c>.
    /// </summary>
    static string LayerName(Type contract)
    {
        var name = contract.Name[1..];
        return (name.EndsWith("Rule", StringComparison.Ordinal) ? name[..^4] : name) + "Layer";
    }

    [Fact]
    public void EveryGameRuleHasExactlyOneLayerClass()
    {
        var types = RuleAssemblies().SelectMany(a => a.GetTypes()).ToList();
        var contracts = types.Where(t => RuleName(t) is not null).ToList();
        Assert.True(contracts.Count >= 20, $"{contracts.Count} rules");
        var layers = types.Where(t => t.IsClass && RuleOf(t) is not null).ToList();
        var problems = new List<string>();
        foreach (var contract in contracts)
        {
            var mine = layers.Where(l => RuleOf(l) == contract).ToList();
            if (mine.Count != 1)
            {
                problems.Add($"{RuleName(contract)} ({contract.Name}) has {mine.Count} layer classes: {string.Join(", ", mine.Select(l => l.FullName))}");
                continue;
            }
            var layer = mine[0];
            if (layer.Name != LayerName(contract)) problems.Add($"{layer.FullName} should be named {LayerName(contract)}");
            if (layer.Namespace != contract.Namespace) problems.Add($"{layer.FullName} is not in {contract.Namespace}, beside its rule");
            if (!layer.IsPublic || !layer.IsAbstract) problems.Add($"{layer.FullName} is not public and abstract");
            if (!layer.IsDefined(typeof(ModApiAttribute), false)) problems.Add($"{layer.FullName} carries no [ModApi]");
            if (!contract.IsAssignableFrom(layer)) problems.Add($"{layer.FullName} does not implement {contract.Name}");
            if (layer.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, new[] { contract }) is null)
                problems.Add($"{layer.FullName} has no constructor that takes {contract.Name}");
        }
        foreach (var layer in layers.Where(l => !contracts.Contains(RuleOf(l)!)))
            problems.Add($"{layer.FullName} is a layer class of {RuleOf(layer)!.Name}, which is no game rule");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// Every member of every layer class is a public virtual (not sealed) the class itself declares, and asks the layer below:
    /// a probe derived from the layer class over a recording implementation hands each call down once, with the same arguments,
    /// and returns the answer below.
    /// </summary>
    [Fact]
    public void EveryLayerMemberIsVirtualAndForwardsToTheLayerBelow()
    {
        var problems = new List<string>();
        var layers = RuleAssemblies().SelectMany(a => a.GetTypes()).Where(t => t.IsClass && RuleOf(t) is not null).ToList();
        Assert.NotEmpty(layers);
        foreach (var layer in layers)
        {
            var contract = RuleOf(layer)!;
            var map = layer.GetInterfaceMap(contract);
            var below = DispatchProxy.Create(contract, typeof(RecordingRule));
            var recorder = (RecordingRule)below;
            var probe = Probe(layer, contract, below);
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                var member = map.InterfaceMethods[i];
                var target = map.TargetMethods[i];
                var where = $"{layer.Name}.{member.Name}";
                if (target.DeclaringType != layer) problems.Add($"{where} is declared by {target.DeclaringType?.Name}, not the layer class");
                if (!target.IsPublic || !target.IsVirtual || target.IsFinal) problems.Add($"{where} is not public and virtual");
                recorder.Calls.Clear();
                var args = member.GetParameters().Select(p => Sample(p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType)).ToArray();
                var answer = member.Invoke(probe, args.ToArray());
                if (recorder.Calls.Count != 1 || recorder.Calls[0].Method != member)
                {
                    problems.Add($"{where} asked below {string.Join(", ", recorder.Calls.Select(c => c.Method.Name))} instead of {member.Name} once");
                    continue;
                }
                if (!recorder.Calls[0].Args.SequenceEqual(args)) problems.Add($"{where} handed other arguments down");
                if (!Equals(answer, RecordingRule.Answer(member.ReturnType))) problems.Add($"{where} did not return the answer below");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// A concrete class over the abstract <paramref name="layer"/> that overrides nothing, made over <paramref name="below"/>.
    /// </summary>
    static object Probe(Type layer, Type contract, object below)
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Probe." + layer.Name), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("probe");
        var type = module.DefineType("Probe" + layer.Name, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class, layer);
        var baseConstructor = layer.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, new[] { contract })!;
        var il = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, new[] { contract }).GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, baseConstructor);
        il.Emit(OpCodes.Ret);
        return Activator.CreateInstance(type.CreateType(), below)!;
    }

    /// <summary>
    /// A value of <paramref name="t"/> that differs from its default where it can: a struct (a query) with each of its numeric
    /// and bool fields set, a number, true; null for a reference type.
    /// </summary>
    static object? Sample(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return Sample(inner);
        if (!t.IsValueType) return t == typeof(string) ? "below" : null;
        if (t.IsEnum) return Enum.ToObject(t, 1);
        if (Number(t, 3) is { } n) return n;
        var value = Activator.CreateInstance(t)!;
        int k = 3;
        foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            if (Number(f.FieldType, k++) is { } v) f.SetValue(value, v);
        return value;
    }

    static object? Number(Type t, int k) =>
        t == typeof(int) ? k : t == typeof(uint) ? (uint)k : t == typeof(long) ? (long)k : t == typeof(float) ? k + 0.5f
        : t == typeof(double) ? k + 0.25 : t == typeof(bool) ? true : null;

    /// <summary>
    /// The layer below in <see cref="EveryLayerMemberIsVirtualAndForwardsToTheLayerBelow"/>: records every call and answers
    /// with <see cref="Answer"/> of the member's return type.
    /// </summary>
    public class RecordingRule : DispatchProxy
    {
        public List<(MethodInfo Method, object?[] Args)> Calls { get; } = new();

        public static object? Answer(Type t) => t == typeof(void) ? null : Sample(t);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add((targetMethod!, args ?? Array.Empty<object?>()));
            return Answer(targetMethod!.ReturnType);
        }
    }

    static RuleSet Resolve(Diagnostics diagnostics, params (string Owner, Type[] Types)[] sources) =>
        RuleSet.Resolve(sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)), null, diagnostics);

    static List<string> Warnings(params (string Owner, Type[] Types)[] sources)
    {
        var diagnostics = new Diagnostics();
        Resolve(diagnostics, sources);
        Assert.Empty(diagnostics.Errors);
        return diagnostics.Warnings.Texts();
    }

    /// <summary>
    /// A rule grew a member with a default body: a wrapper that implements the interface itself runs the default and silences
    /// the layer below that answers the member, which the resolve warns of, naming both; on the layer class the member reaches
    /// below and nothing is warned of. Nothing is silenced where nothing below answers the member, or where a replacement ends
    /// the chain.
    /// </summary>
    [Fact]
    public void ALayerThatLeavesAMemberToTheDefaultOverOneThatAnswersItIsWarnedOf()
    {
        var silencing = Warnings(("base", new[] { typeof(GrownOriginal) }), ("a", new[] { typeof(GrownDirect) }));
        var warning = Assert.Single(silencing);
        Assert.Contains("[a] SimTestTypes.GrownDirect: leaves test.grown.More to the interface's default", warning);
        Assert.Contains("base:SimTestTypes.GrownOriginal below answers it", warning);
        var direct = Resolve(new Diagnostics(), ("base", new[] { typeof(GrownOriginal) }), ("a", new[] { typeof(GrownDirect) })).Get<IGrownRule>();
        Assert.Equal(6, direct.Base(5));
        Assert.Equal(106, direct.More(5));                          // the default over the wrapper's Base: the original's 1005 is lost
        var diagnostics = new Diagnostics();
        var layered = Resolve(diagnostics, ("base", new[] { typeof(GrownOriginal) }), ("a", new[] { typeof(GrownLayered) })).Get<IGrownRule>();
        Assert.Empty(diagnostics);
        Assert.Equal(6, layered.Base(5));
        Assert.Equal(1005, layered.More(5));                        // through the layer class to the original's
        Assert.Empty(Warnings(("base", new[] { typeof(GrownBeforeMore) }), ("a", new[] { typeof(GrownDirect) })));
        Assert.Empty(Warnings(("base", new[] { typeof(GrownOriginal) }), ("r", new[] { typeof(GrownReplaced) }), ("a", new[] { typeof(GrownDirect) })));
        // the nearest layer below that answers the member is named
        Assert.Contains("a:SimTestTypes.GrownLayered below answers it",
            Assert.Single(Warnings(("base", new[] { typeof(GrownOriginal) }), ("a", new[] { typeof(GrownLayered) }), ("b", new[] { typeof(GrownDirect) }))));
        // the shipped rules have no default members yet: the base game and a mod's layers resolve without a warning
        Assert.Empty(MatchKit.CoreGameCatalog().Diagnostics.Warnings);
        Assert.Empty(MatchKit.RuleLayersCatalog().Diagnostics.Warnings);
    }

    /// <summary>
    /// The rule stacks of every shipped mod and test mod that wraps a rule, resolved together over core.game (none wraps a rule
    /// another one wraps, so each rule has core.game's layer and at most one more), every switch on (the hill's, off by
    /// default, set): what a save, a command log and the match identity record. Moving the layers onto their layer classes
    /// keeps the class names, so the recorded stacks are the ones of the layers that implemented the interfaces directly.
    /// </summary>
    [Fact]
    public void TheShippedModsRecordTheirRuleStacksAsBefore()
    {
        var context = new AssemblyLoadContext("rule-stacks", isCollectible: true);
        try
        {
            Assembly TestMod(string name) =>
                context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", name, "bin", name + ".dll"));
            var mods = new (string Id, Assembly Code)[]
            {
                ("rulelayers", typeof(global::RuleLayers.RuleLayersMod).Assembly),
                ("builderprofession", typeof(global::BuilderProfession.BuilderProfessionMod).Assembly),
                ("scotsroads", typeof(global::ScotsRoadsMod.ScotsRoads).Assembly),
                ("antistall", typeof(global::AntiStallMod.OneOverflowPlace).Assembly),
                ("hill", TestMod("HillMod")),
                ("fleet", TestMod("FleetMod")),
                ("humanwave", TestMod("HumanWaveMod")),
                ("highestfirst", typeof(global::HighestFirst.HighestFirstMod).Assembly),
            };
            var settings = new ModSettings();
            foreach (var (id, code) in mods) settings.DeclareMod(id, new[] { code });
            // the hill's switch is off by default
            settings.SetValues(new[] { ("hill.holdTheHill", "true") });
            var catalog = SimKit.Build(new[] { SimKit.CoreGame }.Concat(mods.Select(m => new SimulationSource(m.Id, new[] { m.Code }))), settings);
            Assert.Empty(catalog.Diagnostics.Texts());
            Assert.Equal(ExpectedStacks, catalog.Rules.Fingerprint.Split(';'));
        }
        finally
        {
            context.Unload();
        }
    }

    // the stacks as master recorded them before the layers moved onto their layer classes (5dd7098; military.promotionOrder
    // from 90ee462, military.attackReach from the sea link, military.regeneration and navy.shipCapacity from api-30; the fixes
    // once in the retired Refined mod are core.game's own rules since 0.3, its long water streets core.game's match setting)
    static readonly string[] ExpectedStacks =
    {
        "ai.attack=core.game:Core.Game.AI.Military.OriginalAiAttack>hill:Hill.CarefulAttackers",
        "ai.buildingRole=core.game:Core.Game.AI.Economy.CoreGameAiBuildingRole",
        "ai.constructionScore=core.game:Core.Game.AI.Needs.CoreGameAiConstructionScore",
        "ai.goodPriority=core.game:Core.Game.AI.Needs.OriginalAiGoodPriority>hill:Hill.BannersMatter",
        "ai.militaryRanking=core.game:Core.Game.AI.Expansion.CoreGameAiMilitaryRanking",
        "ai.producer=core.game:Core.Game.AI.Needs.OriginalAiProducer",
        "ai.profile=core.game:Core.Game.AI.CoreGameAiProfile",
        "ai.siteRank=core.game:Core.Game.AI.Expansion.CoreGameAiSiteRank",
        "ai.siteScore=core.game:Core.Game.AI.Construction.CoreGameAiSiteScore",
        "ai.soldierKind=core.game:Core.Game.AI.Military.CoreGameAiSoldierKind",
        "ai.streetKind=core.game:Core.Game.AI.Streets.CoreGameAiStreetKind",
        "ai.strength=core.game:Core.Game.AI.Military.OriginalAiStrength",
        "chests.opened=core.game:Core.Game.Chests.OriginalChestOpened",
        "construction.builderFinished=core.game:Core.Game.Settlers.OriginalBuilderFinished>builderprofession:BuilderProfession.BuilderBecomesWorker",
        "map.cellOwner=core.game:Core.Game.Map.CoreGameCellOwner",
        "map.patternFlush=core.game:Core.Game.Entities.CoreGamePatternFlush",
        "map.resourceConsume=core.game:Core.Game.Entities.CoreGameResourceConsume",
        "map.siteTest=core.game:Core.Game.Map.CoreGameSiteTest",
        "match.playerStart=core.game:Core.Game.CoreGamePlayerStart",
        "military.attackReach=core.game:Core.Game.Military.OriginalAttackReach",
        "military.groupSuperiority=core.game:Core.Game.Military.OriginalGroupSuperiority>humanwave:HumanWaveMod.HumanWave",
        "military.promotionOrder=core.game:Core.Game.Military.Barracks.OriginalPromotionOrder>highestfirst:HighestFirst.HighestFirst",
        "military.regeneration=core.game:Core.Game.Military.CoreGameRegeneration",
        "military.soldierUpgrade=core.game:Core.Game.Military.Barracks.CoreGameSoldierUpgrade",
        "military.strike=core.game:Core.Game.Military.CoreGameStrike",
        "movement.stepSpeed=core.game:Core.Game.Settlers.OriginalStepSpeed>scotsroads:ScotsRoadsMod.ScotsCarriersRun",
        "navy.routeCapacity=core.game:Core.Game.Navy.OriginalRouteCapacity>fleet:Fleet.FerriesPerRoute[ferriesPerRoute=2]",
        "navy.shipCapacity=core.game:Core.Game.Navy.CoreGameShipCapacity",
        "net.routing=core.game:Core.Game.Net.CoreGameRouting",
        "net.streetSplit=core.game:Core.Game.Net.CoreGameStreetSplit",
        "net.streetUpgrade=core.game:Core.Game.Net.CoreGameStreetUpgrade>scotsroads:ScotsRoadsMod.ScotsUpgradeTheirStreets",
        "net.waterStreet=core.game:Core.Game.Net.OriginalWaterStreet>rulelayers:RuleLayers.ShortWaterStreets[streetLength=6]",
        "players.hostility=core.game:Core.Game.CoreGameHostility",
        "players.lowStock=core.game:Core.Game.CoreGameLowStock",
        "players.startLevel=core.game:Core.Game.CoreGameStartLevel",
        "production.mustEat=core.game:Core.Game.Village.CoreGameMustEat",
        "production.productAmount=core.game:Core.Game.Rules.CoreGameProductAmount>rulelayers:RuleLayers.DoubleHarvest",
        "resources.depositGrowth=core.game:Core.Game.Entities.CoreGameDepositGrowth",
        "sacrifice.abort=core.game:Core.Game.Sacrifices.CoreGameSacrificeAbort",
        "sacrifice.order=core.game:Core.Game.Sacrifices.CoreGameSacrificeOrder",
        "sacrifice.research=core.game:Core.Game.Sacrifices.CoreGameSacrificeResearch",
        "sacrifice.start=core.game:Core.Game.Sacrifices.CoreGameSacrificeStart",
        "sacrifice.targets=core.game:Core.Game.Sacrifices.CoreGameSacrificeTargets",
        "settlers.home=core.game:Core.Game.Settlers.CoreGameSettlerHome",
        "terrain.walk=core.game:Core.Game.Map.CoreGameTerrainWalk",
        "transport.flagOverflow=core.game:Core.Game.Transport.OriginalFlagOverflow>antistall:AntiStallMod.OneOverflowPlace",
        "transport.groupMembership=core.game:Core.Game.Rules.CoreGameGroupMembership",
        "victory.condition=core.game:Core.Game.Victory.OriginalVictoryCondition>hill:Hill.HillMatches",
        "village.levelPlot=core.game:Core.Game.Village.CoreGameLevelPlot",
        "village.placeBuilding=core.game:Core.Game.Village.CoreGamePlaceBuilding",
        "village.upgradeTarget=core.game:Core.Game.Village.CoreGameUpgradeTarget",
        "work.area=core.game:Core.Game.Work.CoreGameWorkArea",
        "work.restTime=core.game:Core.Game.Work.CoreGameRestTime",
    };
}
