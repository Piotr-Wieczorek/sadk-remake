using System.Reflection;
using System.Runtime.Loader;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Settings;

/// <summary>
/// The match identity of a mod set with startup and match settings (mods.md §9.1; it is in every save and command log): the
/// shipped mods whose simulation declares settings, with core.game, as the mod set declares their settings, at the declared
/// defaults (the join hash's form) and in a match with values of its own, byte for byte (length and SHA-256) the kept file
/// <c>Settings/identity.txt</c>. A change of how settings are declared leaves it as it is. Run with
/// <c>SADK_IDENTITY_DUMP=&lt;file&gt;</c> it writes the lines to that file.
/// </summary>
public sealed class SettingsIdentityTests
{
    static readonly (string Id, string Assembly)[] Mods =
    {
        ("archery", "ArcheryMod"), ("builderprofession", "BuilderProfession"), ("fleet", "FleetMod"), ("highestfirst", "HighestFirstMod"),
        ("hill", "HillMod"), ("navalcombatfix", "NavalCombatFix"),
    };

    static byte[] Bytes(MatchIdentity identity)
    {
        var w = new SimBinaryWriter();
        identity.Write(w);
        return w.ToArray();
    }

    // the bytes' length and SHA-256: equal bytes, without keeping them
    static string Hash(byte[] bytes) => $"{bytes.Length} {System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))}";

    // the mod's settings as its load declares them
    static void Declare(ModSettings settings, string id, Assembly code) => settings.DeclareMod(id, new[] { code });

    static IReadOnlyList<string> Lines()
    {
        var context = new AssemblyLoadContext("settings-identity", isCollectible: true);
        try
        {
            var settings = new ModSettings();
            var sources = new List<SimulationSource> { SimKit.CoreGame };
            foreach (var (id, name) in Mods)
            {
                var built = Path.Combine(AppContext.BaseDirectory, "testmods", name, "bin", name + ".dll");
                var code = context.LoadFromAssemblyPath(File.Exists(built) ? built : Path.Combine(AppContext.BaseDirectory, name + ".dll"));
                settings.SetTitle(id, id);
                Declare(settings, id, code);
                sources.Add(new SimulationSource(id, new[] { code }));
            }
            settings.SetValues(new[] { ("archery.rangeBonus", "3"), ("navalcombatfix.landingReach", "7"), ("navalcombatfix.attackersBySea", "false") });
            var catalog = SimulationCatalog.Build(sources, settings, Mods.Select(m => (m.Id, "1.0.0")).Prepend(("core.game", EngineInfo.Version.ToString())).ToList());
            Assert.Empty(catalog.Diagnostics.Errors);
            var match = catalog.MatchSettings(defaults: true);
            Assert.Empty(match.Apply(new[] { ("navalcombatfix.landingReach", "5"), ("highestfirst.highestFirst", "false"), ("navalcombatfix.validRetreatHarbors", "All") }));
            var lines = new List<string>
            {
                "startup " + string.Join(",", catalog.StartupSettings.Select(s => $"{s.Name}={s.Value}")),
                "defaults " + Hash(Bytes(MatchIdentity.Of(catalog, null))),
                "match " + Hash(Bytes(MatchIdentity.Of(catalog, null, match))),
            };
            return lines;
        }
        finally { context.Unload(); }
    }

    [Fact]
    public void AModSetsIdentityWithSettingsIsTheKeptOne()
    {
        var lines = Lines();
        if (Environment.GetEnvironmentVariable("SADK_IDENTITY_DUMP") is { Length: > 0 } file) File.WriteAllLines(file, lines);
        Assert.Equal(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Settings", "identity.txt")), lines);
    }
}
