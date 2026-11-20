using System.Buffers.Binary;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The match identity (<see cref="MatchIdentity"/>; docs/remake/mods.md §10, §14 item 7): a save and a command log record the
/// registry checksum, the mods with their versions, the systems, the rules and the startup settings; a load or replay with a
/// mod set that differs warns of each part that differs; the formats before it are still read.
/// </summary>
public sealed class MatchIdentityTests
{
    static readonly (string, string)[] Mods = { ("core.game", "1.0.0"), ("refined", "1.0.0") };

    static MatchIdentity Sample => new()
    {
        RegistryChecksum = "0123456789abcdef0123",
        Mods = Mods,
        Systems = new[] { ("core.game.players", "core.game"), ("refined.x", "refined") },
        Rules = new (string, IReadOnlyList<RuleLayer>)[] { ("a.rule", new[] { new RuleLayer("core.game", "A"), new RuleLayer("refined", "B") }) },
        StartupSettings = new[] { ("refined.fieldBlessing", "True") },
    };

    [Fact]
    public void ARuleOnlyOneSideRecordsIsTheSameWhileItRunsItsBaseAlone()
    {
        var before = new MatchIdentity { Rules = new (string, IReadOnlyList<RuleLayer>)[] { ("a.rule", new[] { new RuleLayer("core.game", "A") }) } };
        // a file from before a new rule of core.game existed ran the rule's base code
        var newRule = new MatchIdentity
        {
            Rules = new (string, IReadOnlyList<RuleLayer>)[]
                { ("a.rule", new[] { new RuleLayer("core.game", "A") }), ("b.rule", new[] { new RuleLayer("core.game", "B") }) },
        };
        Assert.Empty(before.Compare(newRule, "the save"));
        Assert.Empty(newRule.Compare(before, "the save"));
        // a mod's layer over it is a difference
        var layered = new MatchIdentity
        {
            Rules = new (string, IReadOnlyList<RuleLayer>)[]
                { ("a.rule", new[] { new RuleLayer("core.game", "A") }), ("b.rule", new[] { new RuleLayer("core.game", "B"), new RuleLayer("refined", "C") }) },
        };
        Assert.Single(before.Compare(layered, "the save"));
    }

    [Fact]
    public void TheIdentityRoundTripsAndComparesPartByPart()
    {
        var w = new SimBinaryWriter();
        Sample.Write(w);
        var r = new SimBinaryReader(w.ToArray());
        var back = MatchIdentity.Read(r);
        Assert.True(r.AtEnd);
        Assert.Empty(back.Compare(Sample, "the save"));
        Assert.Equal(Mods, back.Mods);
        Assert.Equal(Sample.StartupSettings, back.StartupSettings);

        var other = Sample with
        {
            RegistryChecksum = "fedcba9876543210",
            Mods = new[] { ("core.game", "1.0.0"), ("refined", "1.1.0") },
            Systems = new[] { ("core.game.players", "core.game") },
            Rules = new (string, IReadOnlyList<RuleLayer>)[] { ("a.rule", new[] { new RuleLayer("core.game", "A") }) },
            StartupSettings = new[] { ("refined.fieldBlessing", "False") },
        };
        var warnings = Sample.Compare(other, "the log");
        Assert.Equal(5, warnings.Count);
        Assert.Contains(warnings, x => x.StartsWith("the log's registry checksum 0123456789abcdef… differs"));
        Assert.Contains("the log ran with the mods core.game 1.0.0, refined 1.0.0; this mod set's are core.game 1.0.0, refined 1.1.0", warnings);
        Assert.Contains("the log's systems differ from this mod set's: refined.x missing, none added", warnings);
        Assert.Contains(warnings, x => x.StartsWith("the log ran by the rules"));
        Assert.Contains("the log ran with the startup settings refined.fieldBlessing=True; this mod set's are refined.fieldBlessing=False", warnings);

        // a part one side does not record is not compared
        var unrecorded = new MatchIdentity { Rules = Sample.Rules };
        Assert.Empty(unrecorded.Compare(other with { Rules = Sample.Rules }, "the save"));
        var u = new SimBinaryWriter();
        unrecorded.Write(u);
        var read = MatchIdentity.Read(new SimBinaryReader(u.ToArray()));
        Assert.Null(read.Mods);
        Assert.Null(read.StartupSettings);
        Assert.NotNull(read.Rules);
    }

    static SimulationCatalog Catalog(IReadOnlyList<(string, string)> matchSet, params (string Name, string Value)[] settings)
    {
        var values = new Sadk.Engine.Mods.ModSettings();
        values.Declare("refined", new global::Refined.RefinedSettings());
        values.SetValues(settings.Select(s => ($"refined.{s.Name}", s.Value)));
        var c = SimulationCatalog.Build(new[] { SimKit.CoreGame, SimKit.Refined }, values, matchSet);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    [Fact]
    public void ASaveAndALogRecordTheModSetAndAnotherOneWarns()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = Catalog(Mods);
        var world = MatchKit.Build(map, MatchKit.Setup(map), catalog);
        var host = MatchKit.Host(world);
        host.Step(4);
        var bytes = host.Save();

        var save = SaveGame.Parse(bytes, MatchKit.Registry);
        Assert.Empty(save.Identity!.Compare(world.Identity, "the save"));
        Assert.Equal(Mods, save.Identity.Mods);
        Assert.Equal(catalog.StartupSettings, save.Identity.StartupSettings);
        Assert.Equal(MatchKit.Registry.Checksum, save.Identity.RegistryChecksum);
        var same = World.Load(catalog, MatchKit.Registry, save);
        Assert.DoesNotContain(same.BuildWarnings, w => w.Contains("ran with") || w.Contains("ran by") || w.Contains("systems"));

        Assert.Equal(Sadk.Engine.Mods.EngineInfo.Version.ToString(), save.Identity.EngineVersion);
        Assert.Equal(world.MatchSettings.Record, save.Identity.MatchSettings);

        // another mod version warns; the match settings are the match's: the save's value, not the profile's of the set
        var newer = Catalog(new[] { ("core.game", "1.0.0"), ("refined", "1.1.0") }, ("fieldBlessing", "false"));
        var other = World.Load(newer, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Contains("the save ran with the mods core.game 1.0.0, refined 1.0.0; this mod set's are core.game 1.0.0, refined 1.1.0", other.BuildWarnings);
        Assert.True(other.MatchSettings.Get<bool>("refined.fieldBlessing"));
        Assert.DoesNotContain(other.BuildWarnings, w => w.StartsWith("the save ran by the rules") || w.Contains("match settings"));

        // a save of the remake part's version 2 (checksum, systems, rules) is still read; it records no mods
        // (written with the records' remake fields inline, as such saves were)
        var inline = host.World.SaveInlineForm(host.CurrentLogicClock);
        var v2 = AsVersion2(inline, SaveGame.Parse(inline, MatchKit.Registry));
        var old = SaveGame.Parse(v2, MatchKit.Registry);
        Assert.Null(old.Identity!.Mods);
        Assert.Equal(RuleSet.FingerprintOf(save.Identity.Rules!), RuleSet.FingerprintOf(old.Identity.Rules!));
        Assert.Equal(save.Extensions.Keys, old.Extensions.Keys);
        var loaded = World.Load(newer, MatchKit.Registry, old);
        Assert.Equal(world.Tick, loaded.Tick);
        Assert.DoesNotContain(loaded.BuildWarnings, w => w.Contains("ran with the mods"));
        Assert.True(loaded.MatchSettings.Get<bool>("refined.fieldBlessing"));                // recorded none: the default

        // the command log of the session, in its format and in the format 5 before it
        host.FinishLog();
        using var stream = new MemoryStream();
        host.Log.Write(stream, catalog.Commands);
        var log = CommandLog.Read(stream.ToArray(), catalog.Commands);
        Assert.Empty(log.Identity.Compare(world.Identity, "the log"));
        Assert.Equal(Mods, log.Identity.Mods);
        Assert.NotEmpty(log.Identity.Compare(MatchIdentity.Of(newer, MatchKit.Registry), "the log"));
        var five = CommandLog.Read(AsFormat5(stream.ToArray(), host.Log), catalog.Commands);
        Assert.Equal(Mods, five.Identity.Mods);
        Assert.Null(five.Identity.Systems);
        Assert.Equal(RuleSet.FingerprintOf(log.Identity.Rules!), RuleSet.FingerprintOf(five.Identity.Rules!));
        Assert.Equal(log.Commands, five.Commands);
        Assert.Equal(log.Setup, five.Setup);
    }

    /// <summary>
    /// The save with its remake part in version 2: the tag, the registry checksum, the systems, the rules in the save's form,
    /// then the rest of version 3 after its identity block (the footer's offset stays the remake part's).
    /// </summary>
    static byte[] AsVersion2(byte[] bytes, SaveGame save)
    {
        int at = save.RemakeOffset;
        int identityLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 12));
        var w = new SaveWriter();
        w.Bytes(bytes.AsSpan(0, at));
        w.Section("Remake Save", 2);
        var id = save.Identity!;
        w.String(id.RegistryChecksum);
        w.Count(id.Systems!.Count);
        foreach (var (sid, owner) in id.Systems) { w.String(sid); w.String(owner); }
        w.Count(id.Rules!.Count);
        foreach (var (name, layers) in id.Rules)
        {
            w.String(name);
            w.Count(layers.Count);
            foreach (var l in layers) { w.String(l.Owner); w.String(l.Implementation); }
        }
        w.Bytes(bytes.AsSpan(at + 16 + identityLength));
        return w.ToArray();
    }

    /// <summary>
    /// The log with its header in format 5: the registry checksum, the mods, the setup, the rules; the rest unchanged.
    /// </summary>
    static byte[] AsFormat5(byte[] bytes, CommandLog log)
    {
        var r = new SimBinaryReader(bytes, 10, bytes.Length - 10);
        r.Block();
        var header = new SimBinaryWriter();
        header.String(log.Identity.RegistryChecksum);
        header.VarUInt((ulong)log.Identity.Mods!.Count);
        foreach (var (id, version) in log.Identity.Mods) { header.String(id); header.String(version); }
        // the setup in form 4: form 5 without its chosen victory condition (none here, one byte)
        Assert.Null(log.Setup.Victory);
        var setup = new SimBinaryWriter();
        log.Setup.Write(setup);
        header.Bytes(setup.Written.ToArray().AsSpan(..^1));
        header.VarUInt((ulong)log.Identity.Rules!.Count);
        foreach (var (name, layers) in log.Identity.Rules)
        {
            header.String(name);
            header.VarUInt((ulong)layers.Count);
            foreach (var l in layers) { header.String(l.Owner); header.String(l.Implementation); }
        }
        var w = new SimBinaryWriter();
        w.Bytes(bytes.AsSpan(0, 8));
        w.UInt16(5);
        w.Block(header.Written);
        w.Bytes(bytes.AsSpan(r.Position));
        return w.ToArray();
    }
}

