using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Data;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// <c>defs</c>: the reference for modders (<see cref="ModdingReference"/>) of the installation with the enabled mods, into
    /// <c>--to</c> (the user folder's <c>reference/</c> without it); with <c>--guide=&lt;file&gt;</c> only the guide to the
    /// fields of the engine's and core.game's definitions, which needs no installation: <c>src/Sdk/definitions.md</c>.
    /// </summary>
    static int DefsCommand(Dictionary<string, string> opts)
    {
        if (opts.GetValueOrDefault("guide") is { Length: > 0 } guide)
        {
            File.WriteAllText(guide, BaseGuide());
            Console.WriteLine($"written: {guide}");
            return 0;
        }
        var (_, output) = Locate(opts);
        var enabled = (opts.GetValueOrDefault("enable") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (LoadModSet(opts, output, enabled) is not { } loaded) return 1;
        using var vfs = loaded.Vfs;
        var folder = opts.GetValueOrDefault("to") is { Length: > 0 } to ? to : Path.Combine(UserData.Root, ModdingReference.FolderName);
        var result = ModdingReference.Write(loaded.Set.Registry, vfs, loaded.Set.Documents!, folder);
        foreach (var p in result.Problems) Console.WriteLine($"warning: {p}");
        Console.WriteLine($"written: {result.Entries} entries, {result.Documents} documents into {result.Folder}");
        return 0;
    }

    /// <summary>
    /// The guide to the fields of the engine's and core.game's definitions.
    /// </summary>
    public static string BaseGuide()
    {
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        return new DefinitionGuide(registry, [typeof(TribeDef).Assembly, typeof(Core.Game.Logic.GoodRulesDef).Assembly]).Write(ModdingReference.GuideIntroduction);
    }
}
