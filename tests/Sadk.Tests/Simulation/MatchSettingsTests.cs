using Core.Game.Rules;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The match settings (<see cref="MatchSettings"/>, docs/remake/mods.md §6.2, §10): match state taken at the setup and fixed for
/// the match, deciding the match's game rules (a switch puts a layer in or leaves it out, a parameter is set), kept by saves
/// and command logs.
/// </summary>
public sealed class MatchSettingsTests
{
    static SimulationCatalog AnswerCatalog(params (string Name, string Value)[] values)
    {
        var settings = new ModSettings();
        settings.Declare("m", new AnswerMatchSettings());
        settings.SetValues(values.Select(v => ($"m.{v.Name}", v.Value)));
        var c = SimKit.Build(new[]
        {
            new SimulationSource("base", Array.Empty<System.Reflection.Assembly>(), new[] { typeof(AnswerIdentity) }),
            new SimulationSource("m", Array.Empty<System.Reflection.Assembly>(), new[] { typeof(AnswerMatchTimes), typeof(AnswerMatchReplaced) }),
        }, settings);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    static World With(SimulationCatalog catalog, params (string Name, string Value)[] values) =>
        new(catalog, new MatchSetup { Players = new[] { 0 } }, new WorldInputs { MatchSettings = values });

    [Fact]
    public void EachMatchMakesItsRulesFromItsOwnSettings()
    {
        var catalog = AnswerCatalog();
        var world = new World(catalog, new MatchSetup { Players = new[] { 0 } });
        Assert.Equal(10, world.Rules.Get<IAnswerRule>().Answer(5));           // times on, factor 2 (the defaults)
        Assert.Equal("test.answer=base:SimTestTypes.AnswerIdentity>m:SimTestTypes.AnswerMatchTimes[factor=2]", world.Rules.Fingerprint);
        Assert.Equal(15, With(catalog, ("m.factor", "3")).Rules.Get<IAnswerRule>().Answer(5));
        // switched off: the layer is not in that match's chain, the base answers
        var off = With(catalog, ("m.times", "false"));
        Assert.Equal(5, off.Rules.Get<IAnswerRule>().Answer(5));
        Assert.False(off.Rules.Layered);
        Assert.Equal("test.answer=base:SimTestTypes.AnswerIdentity", off.Rules.Fingerprint);
        Assert.Single(off.Rules.Find("test.answer")!.Layers);
        Assert.NotEqual(world.ComputeStateHash(), off.ComputeStateHash());
        // the replacement comes first in the mod's load order (by full name), the wrapper over it when on
        Assert.Equal(42, With(catalog, ("m.replace", "true"), ("m.times", "false")).Rules.Get<IAnswerRule>().Answer(5));
        Assert.Equal(84, With(catalog, ("m.replace", "true")).Rules.Get<IAnswerRule>().Answer(5));
        // the first world keeps its own rules
        Assert.Equal(10, world.Rules.Get<IAnswerRule>().Answer(5));
    }

    [Fact]
    public void ASettingNoRuleReadsEntersTheChecksumByItsValue()
    {
        var catalog = AnswerCatalog();
        var world = new World(catalog, new MatchSetup { Players = new[] { 0 } });
        Assert.Equal(new[] { "m.factor", "m.replace", "m.times" }, world.Rules.MatchBound.Order(StringComparer.Ordinal));
        Assert.Equal(4, world.MatchSettings.Get<int>("m.unread"));
        Assert.NotEqual(world.ComputeStateHash(), With(catalog, ("m.unread", "5")).ComputeStateHash());
    }

    [Fact]
    public void ANewMatchTakesTheProfilesValuesAndARecordTakesItsOwn()
    {
        var catalog = AnswerCatalog(("factor", "4"));
        Assert.Equal(4, new World(catalog, new MatchSetup { Players = new[] { 0 } }).MatchSettings.Get<int>("m.factor"));
        // a log's record: its values over the defaults, whatever the profile says
        var replayed = new World(catalog, new MatchSetup { Players = new[] { 0 } }, new WorldInputs { MatchSettings = new[] { ("m.times", "false") } });
        Assert.Equal(2, replayed.MatchSettings.Get<int>("m.factor"));
        Assert.False(replayed.MatchSettings.Get<bool>("m.times"));
        var odd = new World(catalog, new MatchSetup { Players = new[] { 0 } }, new WorldInputs { MatchSettings = new[] { ("m.gone", "1"), ("m.factor", "99") } });
        Assert.Contains(odd.BuildWarnings, w => w.Contains("m.gone") && w.Contains("declared by no mod"));
        Assert.Contains(odd.BuildWarnings, w => w.Contains("m.factor=99"));
        Assert.Equal(2, odd.MatchSettings.Get<int>("m.factor"));
    }

    [Fact]
    public void AModWithEveryLayerSwitchedOffRunsCoreGamesChecksums()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var original = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), MatchKit.Catalog()));
        var off = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), MatchKit.RuleLayersCatalog(MatchKit.RuleLayersOff)));
        var on = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), MatchKit.RuleLayersCatalog()));
        for (int i = 0; i < 6; i++)
        {
            original.Step(40);
            off.Step(40);
            on.Step(40);
            Assert.Equal(original.World.ComputeStateHash(), off.World.ComputeStateHash());
            Assert.NotEqual(original.World.ComputeStateHash(), on.World.ComputeStateHash());
        }
        // switched off, the match's rule is core.game's
        Assert.IsType<CoreGameProductAmount>(original.World.Rules.Get<IProductAmountRule>());
        Assert.IsType<CoreGameProductAmount>(off.World.Rules.Get<IProductAmountRule>());
        Assert.Equal(new[] { "core.game:Core.Game.Rules.CoreGameProductAmount" },
            off.World.Rules.Find("production.productAmount")!.Layers.Select(l => l.ToString()));
    }

    [Fact]
    public void AMatchKeepsItsSettingsThroughSavesAndReplays()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        // the match starts with the doubled harvest off and shorter water streets; the profile of the machine that loads and
        // replays has the defaults (all on, 6)
        var started = MatchKit.RuleLayersCatalog(("doubleHarvest", "false"), ("streetLength", "7"));
        var world = MatchKit.Build(map, MatchKit.Setup(map), started);
        var host = MatchKit.Host(world);
        host.Step(60);
        Assert.False(world.MatchSettings.Get<bool>("rulelayers.doubleHarvest"));
        Assert.Equal("net.waterStreet=core.game:Core.Game.Net.OriginalWaterStreet>rulelayers:RuleLayers.ShortWaterStreets[streetLength=7]",
            world.Rules.Find("net.waterStreet")!.ToString());

        // the save keeps the match's values; a load takes them, not the profile's
        var defaults = MatchKit.RuleLayersCatalog();
        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        Assert.Contains(("rulelayers.doubleHarvest", "false"), save.Identity!.MatchSettings!);
        // the file says which map it needs before any mod of it is loaded (a map's own mods, map-editor.md §6.1)
        var file = Path.Combine(Path.GetTempPath(), $"sadk-start-{Guid.NewGuid():N}.aavx");
        try
        {
            SaveGame.WriteFile(file, save.Data);
            var (setup, identity) = SaveGame.ReadStart(file);
            Assert.Equal((map.Ref.Path, save.Identity.RegistryChecksum), (setup!.Map!.Path, identity!.RegistryChecksum));
        }
        finally { File.Delete(file); }
        var loaded = World.Load(defaults, MatchKit.Registry, save);
        Assert.False(loaded.MatchSettings.Get<bool>("rulelayers.doubleHarvest"));
        Assert.Equal(7, loaded.MatchSettings.Get<int>("rulelayers.streetLength"));
        Assert.Equal(world.Rules.Fingerprint, loaded.Rules.Fingerprint);
        Assert.DoesNotContain(loaded.BuildWarnings, w => w.Contains("rules") || w.Contains("match settings") || w.Contains("engine"));

        // the log's header has the match's values: a replay under the default profile runs to the same checksums
        host.Step(60);
        host.FinishLog();
        using var stream = new MemoryStream();
        host.Log.Write(stream, started.Commands);
        var log = CommandLog.Read(stream.ToArray(), started.Commands);
        Assert.Contains(("rulelayers.doubleHarvest", "false"), log.Identity.MatchSettings!);
        var result = Replay.Run(defaults, log, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, map.Map));
        Assert.True(result.Matches, string.Join("; ", result.Mismatches));
        Assert.Equal(log.Checksums.Count, result.Compared);
    }

    [Fact]
    public void AnOlderSaveAndLogStartWithEachMatchSettingsDefault()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var profileOff = MatchKit.RuleLayersCatalog(("doubleHarvest", "false"));
        var host = MatchKit.Host(MatchKit.Build(map, MatchKit.Setup(map), profileOff));
        host.Step(20);
        var bytes = host.Save();
        var save = SaveGame.Parse(bytes, MatchKit.Registry);

        // the remake part of version 3: an identity of form 2 (without the engine's version and the match settings)
        // (written with the records' remake fields inline, as such saves were)
        var inline = host.World.SaveInlineForm(host.CurrentLogicClock);
        var v3 = SaveGame.Parse(AsVersion3(inline, SaveGame.Parse(inline, MatchKit.Registry)), MatchKit.Registry);
        Assert.Null(v3.Identity!.MatchSettings);
        Assert.Equal("", v3.Identity.EngineVersion);
        var loaded = World.Load(profileOff, MatchKit.Registry, v3);
        Assert.True(loaded.MatchSettings.Get<bool>("rulelayers.doubleHarvest"));
        Assert.Equal(host.World.Tick, loaded.Tick);

        // a command log of format 7 replays with the defaults as well
        host.FinishLog();
        using var stream = new MemoryStream();
        host.Log.Write(stream, profileOff.Commands);
        var seven = CommandLog.Read(AsFormat7(SimKit.WithoutChecks(host.Log, profileOff.Commands), host.Log), profileOff.Commands);
        Assert.Null(seven.Identity.MatchSettings);
        Assert.Equal(host.Log.Commands, seven.Commands);
        var onByDefault = Replay.Run(profileOff, seven, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, map.Map));
        // a log of format 7 has the original's checksums, which this build does not compare; its end state shows the layer: it ran
        // with the layer off, the replay with it on
        Assert.False(onByDefault.Proven);
        Assert.NotEqual(host.Log.EndStateHash, onByDefault.EndStateHash);
    }

    static MatchIdentity Older(MatchIdentity identity) => identity with { EngineVersion = "", MatchSettings = null };

    /// <summary>
    /// The save with its remake part in version 3: the identity of form 2, the rest unchanged.
    /// </summary>
    static byte[] AsVersion3(byte[] bytes, SaveGame save)
    {
        int at = save.RemakeOffset;
        int identityLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 12));
        var identity = new SimBinaryWriter();
        Older(save.Identity!).Write(identity);
        var w = new SaveWriter();
        w.Bytes(bytes.AsSpan(0, at));
        w.Section("Remake Save", 3);
        w.Block(b => b.Bytes(identity.Written));
        w.Bytes(bytes.AsSpan(at + 16 + identityLength));
        return w.ToArray();
    }

    /// <summary>
    /// The log with its header in format 7: the identity of form 2, then the setup; the rest unchanged.
    /// </summary>
    static byte[] AsFormat7(byte[] bytes, CommandLog log)
    {
        var r = new SimBinaryReader(bytes, 10, bytes.Length - 10);
        r.Block();
        var header = new SimBinaryWriter();
        Older(log.Identity).Write(header);
        log.Setup.Write(header);
        var w = new SimBinaryWriter();
        w.Bytes(bytes.AsSpan(0, 8));
        w.UInt16(7);
        w.Block(header.Written);
        w.Bytes(bytes.AsSpan(r.Position));
        return w.ToArray();
    }
}
