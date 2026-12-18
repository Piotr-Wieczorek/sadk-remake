using Sadk.Convert;
using Sadk.Engine;

namespace Sadk.Headless;

/// <summary>
/// Command-line runner without Godot (docs/remake/sim-boundary.md §3).
/// <code><![CDATA[
/// convert [--install=<game folder>] [--out=<folder>] [--full] [--jobs=<n>]
///     start check, then the conversion of what is stale (everything with --full)
/// check   [--install=...] [--out=...]      the start check alone
/// verify  [--install=...] [--out=...] [--game-folder=<folder>]
///     loads every converted asset through the virtual file system, then parses every map package's world part
///     with the base game's registry (doodad lifetimes, type ids)
/// compare <folder a> <folder b>            compares two conversions output by output (determinism)
/// validate-mods [--install=...] [--out=...] [--game-folder=<folder>] [--mod-dir=<a>;<b>] [--enable=<id>,<id>] [--setting=<name>=<value>;...] [--mod=<id>]
///     loads a mod set like the game (without client code): load order, patch report, settings, data stage,
///     registry checksum, the game rules with their layers, the intent table (declarations, listeners, routes; ids of mods whose client code is not
///     loaded are not checked); then unloads it and checks that every mod's code was released (mods.md §11); --mod shows only that mod's problems (catalog, load order, load errors, registry warnings)
/// reference --install=<original> --name=<id> [--drm-free=<exe>] --out=<file.json.gz>
///     the fingerprint of an unmodified installation (every file's hash), for Sadk.Convert/Reference
/// replay --log=<file.sadkreplay> [--ticks=<n>] [--install=...] [--out=...] [--game-folder=...] [--mod-dir=...] [--enable=...] [--setting=...]
///     builds the log's world with the mod set it names (or --enable's; a warning when its game rules differ from the log's) and, for a world from a map, the map its setup names
///     (refused when the map's bytes differ), runs its commands at their ticks for n ticks (by default as many as the logged
///     session ran), compares every net tick's checksum with the log's and prints the checksum at the end (sim-boundary.md
///     §2, §4); exit code 1 when a checksum differs
/// world --map=<name> [--slots=<list>] [--resources=<0..3>] [--reveal] [--win=<0..3>] [--victory=<name>] [--seed=<n>] [--god[=<slots>]] [--commands=<file>] [--ticks=<n>]
///       [--log=<file.sadkreplay>] [--save=<file.aav>] [--install=...] [--out=...] [--game-folder=...] [--mod-dir=...] [--enable=...]
///       [--setting=<name>=<value>;...]
///     builds the world of a free game on a map package with the mod set (the built-in core.game and the mods --enable names,
///     e.g. --enable=builderprofession; --setting gives the mods' settings values as the profile would,
///     --enable=builderprofession --setting=builderprofession.builderUsesBuildingProfession=false): the
///     map's own slots, changed by --slots (human:bavarians,computer:egyptians::2,closed); prints the map, the unique id
///     counter, the entities by kind, the players, the build's warnings, the checksum that opens net tick 0 and the hash of
///     the whole state; --commands runs a scripted session (one command per line: tick, command id, fields as JSON), with
///     --ticks runs that many ticks offline after it and prints the checksum then (a script's milestones and its end
///     summary cover those ticks too; each player message says whether the message list adds it or refreshes a listed one,
///     and the summary counts both per key); --log writes the session, which replay runs again; --save writes the world at the
///     end as a save (the original's .aav container); --god makes the local human a god (the remake's debug god mode:
///     buildings placed complete, depots full, the map seen), --god=0,2 the named slots; --navy prints the sea routes and the
///     ships at the end; without --commands the --ticks run lists the buildings placed and completed, the attacks
///     ("!You are under attack!"), the territory buildings removed and every destroy countdown started (a computer player
///     burning a building it expects to lose), then each player's buildings and stock, and the time of the ticks (mean, p99,
///     the slowest with the part of the lockstep's check in turn); --hash-cost[=<repeats>] prints at the end what the state
///     hash and each part of the net tick's check cost; --no-check leaves the checks out (each empty), to measure the
///     simulation alone; --slow=<ms> prints, for each tick slower than that, its systems' times above 1 ms
/// world --load=<file.aav> [--commands=<file>] [--ticks=<n>] [--save=<file.aav>] [--navy] [--hash-cost[=<repeats>]] [--no-check] [--slow=<ms>] [--census]
///     builds the world from a save instead of a map and runs on as above (a script's commands from the save's tick on)
/// world --map=<name> --roundtrip=<tick>,<tick> [--ticks=<end>] [--commands=<file>] [--save=<folder>]
///     the save and load check: saves at each tick, loads, saves again (bytes equal?) and runs to the end tick, comparing the
///     checksum and the state hash after every tick with the uninterrupted run; --save keeps the saves in a folder
/// host --map=<name> --slots=<list> [--port=<n>] [--password=<text>] [--name=<text>] [--seed=<n>] [--commands=<file>] [--ticks=<n>] [--desync-at=<tick>[:<part>]]
///      [--ping=<s>] [--stall-timeout=<s>] [--wait=<s>] [--install=...] [--out=...] [--game-folder=...] [--mod-dir=...] [--enable=...] [--setting=...]
/// join [--port=<n>] [--password=<text>] [--name=<text>] [--commands=<file>] [--ticks=<n>] [--desync-at=<tick>[:<part>]] [--stall-timeout=<s>] [--wait=<s>] [...]
///     a network match in lockstep between two or more processes over TCP on 127.0.0.1 (network-session.md §3): host opens the
///     session on a map (port 5479 by default; the --slots entries "remote" are the joiners' slots, the computers play as
///     usual) and starts it when every human slot is filled; join connects and is refused by the gates (protocol version,
///     content hash of the mod set and rules, password) with the original's kick reasons; each side runs --ticks ticks with
///     its own --commands script as its player, then the sides exchange their per-system state hashes and print a summary;
///     --desync-at changes one unit of this side's stock at a tick (a test switch) and the desync report names the system; with
///     :<part> (a part of the net tick's check, World.CheckParts, or random, ids) this side's check and state hashes differ in that
///     part from the tick on, until a resync (how soon a part's difference is seen);
///     --ping sets the host's ping and net tick length period (0: none), --stall-timeout the seconds before a silent peer is
///     dropped (0: wait); exit code 0 in sync and equal, 3 a desync, 1 an error or a refusal
///     every command on a map (world, replay, host, join --map=<name>, verify --map=<name>) loads the mods the map brings and needs
///     (docs/remake/map-editor.md §6.1), a save's and a log's too; --map is a map of the installation or of the user folder's maps/ by
///     its name, or a package's file; a map with code of its author's needs --map-code=allow (run it) or --map-code=without
/// audit [--repo=<folder>] [--out=<file>] [--format=md|json]
///     the accessibility audit (mods.md §14.4) over the repository's sources: cross-system non-public calls, closed
///     dispatch over content, sealed and static extension points, entity state a mod cannot set, fixed limits, unmarked
///     members the repository's mods use, the events with their emitters and handlers; the repository is the one above
///     the program unless --repo names another (its projects built once)
/// ]]></code>
/// <para>
/// <c>convert</c> and <c>check</c> compare the installation with the original and list the differences; <c>--accept-differences</c>
/// records that the player accepts them (the game asks instead).
/// </para>
/// <para>
/// Without --out the conversion goes to the game's default folder (<c>UserData.DefaultConversionFolder/&lt;install id&gt;</c>);
/// a game that was told another folder at its first start keeps it in its <c>settings.xml</c>.
/// </para>
/// </summary>
static partial class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 0) return Usage();
        var opts = args.Skip(1).Where(a => a.StartsWith("--")).Select(a => a[2..].Split('=', 2))
                       .ToDictionary(kv => kv[0], kv => kv.Length > 1 ? kv[1] : "");
        var positional = args.Skip(1).Where(a => !a.StartsWith("--")).ToList();
        try
        {
            return args[0] switch
            {
                "convert" => ConvertCommand(opts),
                "check" => CheckCommand(opts),
                "verify" => VerifyCommand(opts),
                "compare" when positional.Count == 2 => CompareCommand(positional[0], positional[1]),
                "reference" => ReferenceCommand(opts),
                "validate-mods" => ValidateModsCommand(opts),
                "replay" => ReplayCommand(opts),
                "world" => WorldCommand(opts),
                "host" => HostCommand(opts),
                "join" => JoinCommand(opts),
                "audit" => AuditCommand(opts),
                "defs" => DefsCommand(opts),
                _ => Usage(),
            };
        }
        catch (Sadk.Engine.Simulation.MissingTribeException e)
        {
            Console.Error.WriteLine($"error: {e.Message}: the map's tribe is of a mod that is not loaded; --slots gives the player another");
            return 1;
        }
        catch (Exception e) when (e is DirectoryNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    static int Usage()
    {
        Console.Error.WriteLine($"game {Sadk.Engine.Mods.EngineInfo.Version}, lockstep build {Sadk.Session.LockstepBuild.Short}");
        Console.Error.WriteLine("usage: Sadk.Headless convert|check [--install=<game folder>] [--out=<folder>] [--full] [--jobs=<n>] [--accept-differences]");
        Console.Error.WriteLine("       Sadk.Headless verify [--install=<game folder>] [--out=<folder>] [--game-folder=<folder>]");
        Console.Error.WriteLine("       Sadk.Headless verify --map=<name or file.sadkmap> [--map-code=allow|without] [--enable=<id>,<id>]");
        Console.Error.WriteLine("       Sadk.Headless compare <conversion a> <conversion b>");
        Console.Error.WriteLine("       Sadk.Headless reference --install=<original> --name=<id> [--exe-kind=<kind>] [--drm-free=<exe>] [--description=<text>] --out=<file.json.gz>");
        Console.Error.WriteLine("       Sadk.Headless validate-mods [--game-folder=<folder>] [--mod-dir=<a>;<b>] [--enable=<id>,<id>] [--profile=<name>] [--setting=<name>=<value>;...] [--mod=<id>]");
        Console.Error.WriteLine("       Sadk.Headless replay --log=<file.sadkreplay> [--ticks=<n>] [--game-folder=<folder>] [--mod-dir=<a>;<b>] [--enable=<id>,<id>] [--setting=<name>=<value>;...]");
        Console.Error.WriteLine("       Sadk.Headless world --map=<name> [--slots=<list>] [--resources=<0..3>] [--reveal] [--win=<0..3>] [--victory=<name>] [--seed=<n>] [--god[=<slots>]] [--commands=<file>] [--enable=<id>,<id>] [--setting=<name>=<value>;...] [--ticks=<n>] [--log=<file>] [--save=<file.aav>] [--navy]");
        Console.Error.WriteLine("       Sadk.Headless world --load=<file.aav> [--commands=<file>] [--ticks=<n>] [--save=<file.aav>] [--navy] [--slow=<ms>] [--census]");
        Console.Error.WriteLine("       Sadk.Headless world --map=<name> --roundtrip=<tick>,<tick> [--ticks=<end>] [--commands=<file>] [--save=<folder>]");
        Console.Error.WriteLine("       Sadk.Headless host --map=<name> --slots=<list with remote slots> [--port=<n>] [--password=<text>] [--name=<text>] [--seed=<n>] [--commands=<file>] [--ticks=<n>] [--desync-at=<tick>[:<part>]] [--ping=<s>] [--stall-timeout=<s>] [--wait=<s>]");
        Console.Error.WriteLine("       Sadk.Headless join [--port=<n>] [--password=<text>] [--name=<text>] [--commands=<file>] [--ticks=<n>] [--desync-at=<tick>[:<part>]] [--stall-timeout=<s>] [--wait=<s>]");
        Console.Error.WriteLine("       a map's own mods are loaded with it (world, replay, host, join); --map-code=allow|without says whether its code runs");
        Console.Error.WriteLine("       Sadk.Headless audit [--repo=<folder>] [--out=<file>] [--format=md|json]");
        Console.Error.WriteLine("       Sadk.Headless defs [--to=<folder>] [--install=<game folder>] [--out=<conversion>] [--game-folder=<folder>] [--mod-dir=<a>;<b>] [--enable=<id>,<id>]");
        Console.Error.WriteLine("       Sadk.Headless defs --guide=<file.md>");
        return 2;
    }

    static (Installation install, string output) Locate(Dictionary<string, string> opts)
    {
        var install = Installation.Find(opts.GetValueOrDefault("install"))
                      ?? throw new DirectoryNotFoundException("no installation found: pass --install=<folder that holds data>");
        var output = opts.GetValueOrDefault("out") is { Length: > 0 } o ? o : Path.Combine(UserData.DefaultConversionFolder, install.InstallId);
        Console.WriteLine($"installation {install.Root}: {install.Identity}{(install.Identity.IsKnown ? "" : " (not the known build)")}");
        Console.WriteLine($"conversion   {output}");
        return (install, output);
    }
}
