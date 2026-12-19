using System.Buffers.Binary;
using System.Security.Cryptography;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The match identity (<see cref="MatchIdentity"/>; docs/remake/mods.md §10, §14 item 7): a save and a command log record the
/// registry checksum, the mods with their versions, the systems, the rules and the startup settings, and from form 4 on the mods'
/// content hashes and the patches on simulation code (mod-surface.md §3.2 P8), written only when there are any; a load or replay
/// with a mod set that differs warns of each part that differs; the formats before it are still read. A world's patches and a
/// mod set's content hashes are in <c>PatchIdentityTests</c>.
/// </summary>
public sealed class MatchIdentityTests
{
    static readonly (string, string)[] Mods = { ("core.game", "1.0.0"), ("rulelayers", "1.0.0") };

    static MatchIdentity Sample => new()
    {
        RegistryChecksum = "0123456789abcdef0123",
        Mods = Mods,
        Systems = new[] { ("core.game.players", "core.game"), ("rulelayers.x", "rulelayers") },
        Rules = new (string, IReadOnlyList<RuleLayer>)[] { ("a.rule", new[] { new RuleLayer("core.game", "A"), new RuleLayer("rulelayers", "B") }) },
        StartupSettings = new[] { ("rulelayers.doubleHarvest", "True") },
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
                { ("a.rule", new[] { new RuleLayer("core.game", "A") }), ("b.rule", new[] { new RuleLayer("core.game", "B"), new RuleLayer("rulelayers", "C") }) },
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
            Mods = new[] { ("core.game", "1.0.0"), ("rulelayers", "1.1.0") },
            Systems = new[] { ("core.game.players", "core.game") },
            Rules = new (string, IReadOnlyList<RuleLayer>)[] { ("a.rule", new[] { new RuleLayer("core.game", "A") }) },
            StartupSettings = new[] { ("rulelayers.doubleHarvest", "False") },
        };
        var warnings = Sample.Compare(other, "the log");
        Assert.Equal(5, warnings.Count);
        Assert.Contains(warnings, x => x.StartsWith("the log's registry checksum 0123456789abcdef… differs"));
        Assert.Contains("the log ran with the mods core.game 1.0.0, rulelayers 1.0.0; this mod set's are core.game 1.0.0, rulelayers 1.1.0", warnings);
        Assert.Contains("the log's systems differ from this mod set's: rulelayers.x missing, none added", warnings);
        Assert.Contains(warnings, x => x.StartsWith("the log ran by the rules"));
        Assert.Contains("the log ran with the startup settings rulelayers.doubleHarvest=True; this mod set's are rulelayers.doubleHarvest=False", warnings);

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

    /// <summary>
    /// An identity as a world of today writes it: every part of form 3.
    /// </summary>
    static MatchIdentity Current => Sample with
    {
        Named = new[] { ("work:work.mining", "core.game:Core.Game.Mining") },
        EngineVersion = "0.2.0",
        MatchSettings = new[] { ("rulelayers.doubleHarvest", "True") },
    };

    static readonly (string, string, string)[] Patched = { ("Sadk.Simulation.Military.SoldierUpgrade.Finish()", "promo", "prefix") };

    static byte[] Bytes(MatchIdentity identity)
    {
        var w = new SimBinaryWriter();
        identity.Write(w);
        return w.ToArray();
    }

    /// <summary>
    /// The identity in form 3 as it was written before form 4 existed: the form, the registry checksum, the mods, the systems,
    /// the rules, the startup settings, the named implementations, the engine's version, the match settings.
    /// </summary>
    static byte[] Form3(MatchIdentity id)
    {
        var w = new SimBinaryWriter();
        void Pairs(IReadOnlyList<(string, string)>? pairs)
        {
            if (pairs is null) { w.VarUInt(0); return; }
            w.VarUInt((ulong)pairs.Count + 1);
            foreach (var (a, b) in pairs) { w.String(a); w.String(b); }
        }
        w.VarUInt(3);
        w.String(id.RegistryChecksum);
        Pairs(id.Mods);
        Pairs(id.Systems);
        w.VarUInt((ulong)id.Rules!.Count + 1);
        foreach (var (name, layers) in id.Rules)
        {
            w.String(name);
            w.VarUInt((ulong)layers.Count);
            foreach (var l in layers) { w.String(l.Owner); w.String(l.Implementation); }
        }
        Pairs(id.StartupSettings);
        Pairs(id.Named);
        w.String(id.EngineVersion);
        Pairs(id.MatchSettings);
        return w.ToArray();
    }

    [Fact]
    public void WithoutPatchesOrContentHashesTheIdentityKeepsItsBytes()
    {
        var form3 = Form3(Current);
        // the join hash of today: the identity's bytes with the match settings' values left out, then the lockstep build
        var blank = Current with { MatchSettings = Current.MatchSettings!.Select(m => (m.Name, "")).ToList() };
        int joinHash = BitConverter.ToInt32(SHA256.HashData([.. Form3(blank), .. System.Text.Encoding.UTF8.GetBytes(LockstepBuild.Id)]), 0);
        foreach (var none in new[]
                 {
                     Current,
                     Current with { Patches = Array.Empty<(string, string, string)>(), ContentHashes = Array.Empty<(string, string)>() },
                 })
        {
            Assert.Equal(form3, Bytes(none));
            Assert.Equal(joinHash, NetSession.ContentHash(none));
        }
        // the parts are null when not written, and a world without patches records none (MatchIdentity.PatchesOf)
        var back = MatchIdentity.Read(new SimBinaryReader(form3));
        Assert.Null(back.Patches);
        Assert.Null(back.ContentHashes);
        Assert.Null(MatchIdentity.PatchesOf(Array.Empty<Sadk.Engine.Mods.ModPatch>()));
    }

    [Fact]
    public void PatchesAndContentHashesWriteForm4AfterTheForm3Parts()
    {
        var modded = Current with
        {
            ContentHashes = new[] { ("rulelayers", "0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0") },
            Patches = Patched.Append(("Sadk.Simulation.Military.SoldierUpgrade.Finish()", "promo", "postfix")).ToList(),
        };
        var bytes = Bytes(modded);
        var form3 = Form3(Current);
        Assert.Equal(4, bytes[0]);
        Assert.Equal(form3[1..], bytes[1..form3.Length]);               // the parts of form 3 as they were, the new ones after
        var r = new SimBinaryReader(bytes);
        var back = MatchIdentity.Read(r);
        Assert.True(r.AtEnd);
        Assert.Equal(modded.ContentHashes, back.ContentHashes!);
        Assert.Equal(modded.Patches, back.Patches!);
        Assert.Empty(back.Compare(modded, "the save"));

        // either part alone is form 4; the other then reads as not recorded
        var onlyPatches = MatchIdentity.Read(new SimBinaryReader(Bytes(Current with { Patches = Patched })));
        Assert.Equal(Patched, onlyPatches.Patches!);
        Assert.Null(onlyPatches.ContentHashes);
        var onlyHashes = MatchIdentity.Read(new SimBinaryReader(Bytes(Current with { ContentHashes = modded.ContentHashes })));
        Assert.Equal(modded.ContentHashes, onlyHashes.ContentHashes!);
        Assert.Null(onlyHashes.Patches);
    }

    [Fact]
    public void ALoadWarnsOfOtherPatchesAndOtherFiles()
    {
        var patched = Current with { Patches = Patched };
        Assert.Equal(new[] { "the save ran with the simulation patches promo: prefix Sadk.Simulation.Military.SoldierUpgrade.Finish(); this mod set's are none" },
            patched.Compare(Current, "the save"));
        // a file without the part (the base game, or one of before form 4) ran without patches
        Assert.Equal(new[] { "the log ran with the simulation patches none; this mod set's are promo: prefix Sadk.Simulation.Military.SoldierUpgrade.Finish()" },
            Current.Compare(patched, "the log"));
        Assert.Single(patched.Compare(Current with { Patches = new[] { ("Sadk.Simulation.Military.SoldierUpgrade.Finish()", "promo", "postfix") } }, "the save"));
        Assert.Empty(patched.Compare(patched with { }, "the save"));

        // a mod's content hash is compared where both record one
        var a = Current with { ContentHashes = new[] { ("rulelayers", new string('a', 64)) } };
        var b = Current with { ContentHashes = new[] { ("rulelayers", new string('b', 64)) } };
        Assert.Equal(new[] { "the save ran with other files of the mod rulelayers (aaaaaaaaaaaaaaaa…); this mod set's are bbbbbbbbbbbbbbbb…" },
            a.Compare(b, "the save"));
        Assert.Empty(Current.Compare(b, "the save"));
        Assert.Empty(a.Compare(Current with { ContentHashes = new[] { ("other", new string('b', 64)) } }, "the save"));
    }

    [Fact]
    public void TheJoinHashTakesPatchesAndContentHashes()
    {
        int none = NetSession.ContentHash(Current);
        int patched = NetSession.ContentHash(Current with { Patches = Patched });
        Assert.NotEqual(none, patched);
        Assert.NotEqual(patched, NetSession.ContentHash(Current with { Patches = new[] { ("Sadk.Simulation.Military.SoldierUpgrade.Finish()", "promo", "postfix") } }));
        Assert.NotEqual(patched, NetSession.ContentHash(Current with { Patches = new[] { ("Sadk.Simulation.Military.SoldierUpgrade.Finish()", "other", "prefix") } }));
        int hashed = NetSession.ContentHash(Current with { ContentHashes = new[] { ("rulelayers", new string('a', 64)) } });
        Assert.NotEqual(none, hashed);
        Assert.NotEqual(hashed, NetSession.ContentHash(Current with { ContentHashes = new[] { ("rulelayers", new string('b', 64)) } }));
    }

    static SimulationCatalog Catalog(IReadOnlyList<(string, string)> matchSet, params (string Name, string Value)[] settings)
    {
        var values = new Sadk.Engine.Mods.ModSettings();
        values.DeclareMod("rulelayers", new[] { typeof(global::RuleLayers.RuleLayersSettings).Assembly });
        values.SetValues(settings.Select(s => ($"rulelayers.{s.Name}", s.Value)));
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimKit.RuleLayers }, values, matchSet);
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
        var newer = Catalog(new[] { ("core.game", "1.0.0"), ("rulelayers", "1.1.0") }, ("doubleHarvest", "false"));
        var other = World.Load(newer, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Contains("the save ran with the mods core.game 1.0.0, rulelayers 1.0.0; this mod set's are core.game 1.0.0, rulelayers 1.1.0", other.BuildWarnings);
        Assert.True(other.MatchSettings.Get<bool>("rulelayers.doubleHarvest"));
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
        Assert.True(loaded.MatchSettings.Get<bool>("rulelayers.doubleHarvest"));                // recorded none: the default

        // the command log of the session, in its format and in the format 5 before it
        host.FinishLog();
        using var stream = new MemoryStream();
        host.Log.Write(stream, catalog.Commands);
        var log = CommandLog.Read(stream.ToArray(), catalog.Commands);
        Assert.Empty(log.Identity.Compare(world.Identity, "the log"));
        Assert.Equal(Mods, log.Identity.Mods);
        Assert.NotEmpty(log.Identity.Compare(MatchIdentity.Of(newer, MatchKit.Registry), "the log"));
        var five = CommandLog.Read(AsFormat5(SimKit.WithoutChecks(host.Log, catalog.Commands), host.Log), catalog.Commands);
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

