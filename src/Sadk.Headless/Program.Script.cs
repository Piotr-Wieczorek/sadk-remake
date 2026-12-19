using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// <c>--commands=&lt;file&gt;</c>: a scripted session, one command per line, <c>&lt;tick&gt; &lt;command id&gt; &lt;fields as JSON&gt;</c>
    /// (<c>12 core.game.createflag {"X": 40, "Y": 52}</c>; <c>#</c> starts a comment), submitted as the local player when the
    /// world has run up to that tick, and one tick after the last; prints each command's result and the milestones of those
    /// ticks (<see cref="PrintMilestones"/>). The caller prints the milestones of the <c>--ticks</c> run after it and then the
    /// end summary (<see cref="PrintScriptSummary(Sadk.Engine.Simulation.World, MessageTally)"/>).
    /// Returns the last tick run, −1 on an error.
    /// </summary>
    static int RunScript(string path, Sadk.Engine.Mods.ModSet set, Sadk.Session.SimHost host, Sadk.Engine.Simulation.World world, MessageTally messages)
    {
        List<(int Tick, Sadk.Engine.Simulation.IGameCommand Command)> commands;
        try { commands = ReadScript(path, set); }
        catch (InvalidOperationException e)
        {
            Console.WriteLine($"error: {e.Message}");
            return -1;
        }
        foreach (var (tick, command) in commands)
        {
            if (tick > world.Tick) PrintMilestones(host.Step(tick - world.Tick), messages);
            var queued = host.Submit(command, force: true);
            if (!queued.Queued) Console.WriteLine($"  tick {world.Tick}: {set.Simulation!.Commands.Of(command).Id} not queued: {queued.Reason}");
        }
        PrintMilestones(host.Step(1), messages);
        return world.Tick;
    }

    /// <summary>
    /// A map script's events of one tick (−1: the build): the quest slots that changed, the player messages, the presentation
    /// requests (letters, tutorial and cinematic pages, book pages; the rest counted), the host's reports.
    /// </summary>
    static void PrintScriptEvents(int tick, IEnumerable<Sadk.Engine.Simulation.SimEvent> events)
    {
        string at = tick < 0 ? "build" : $"tick {tick}";
        foreach (var e in events)
            switch (e)
            {
                case Sadk.Engine.Simulation.QuestChanged q:
                    Console.WriteLine($"  {at}: quest {q.Slot} {(q.Kind == 2 ? "freed" : q.Kind == 0 ? "main" : "sub")} \"{q.Id}\"" +
                                      $"{(q.Finished ? " finished" : "")}{(q.Failed ? " failed" : "")}{(q.Visible ? "" : " hidden")}" +
                                      $"{(q.Marker.IsNone ? "" : $" at {q.Marker}")}{(q.Text.Length > 0 ? $": {q.Text}" : "")}");
                    break;
                // the recurring warnings of the 22-tick recount (!low resources, !low soldiers) are left out
                case Sadk.Engine.Simulation.MessagePosted { Refresh: false } m:
                    Console.WriteLine($"  {at}: message {m.MessageKey} (type {m.Type}) for player {m.Player}{(m.Cell.IsNone ? "" : $" at {m.Cell}")}" +
                                      (m.Args.Count > 0 ? $": {string.Join(", ", m.Args)}" : ""));
                    break;
                case Sadk.Engine.Simulation.ScriptUi u when u.Function is not ("ui.createPicture" or "ui.createLabel" or "ui.show" or "menu.addMinimapSymbol"
                                                                              or "menu.removeMinimapSymbol" or "menu.addCutsceneDebugName"):
                    Console.WriteLine($"  {at}: {u.Function}({string.Join(", ", Enumerable.Range(0, u.Args.Count).Select(u.Text))})" +
                                      (u.Player >= 0 ? $" for player {u.Player}" : ""));
                    break;
                case Sadk.Engine.Simulation.ScriptReport r:
                    Console.WriteLine($"  {at}: script report: {r.Message}");
                    break;
                case Sadk.Engine.Simulation.BuildingAdded { Reason: not Sadk.Engine.Simulation.AddReason.Loaded } b:
                    Console.WriteLine($"  {at}: building {b.Id} added ({b.Reason}): {b.Type?.Key} of player {b.Owner} at {b.Cell}");
                    break;
                case Sadk.Engine.Simulation.BuildingRemoved b:
                    Console.WriteLine($"  {at}: building {b.Id} removed ({b.Reason}): {b.Type?.Key} of player {b.Owner}");
                    break;
                case Sadk.Engine.Simulation.MatchDecided d:
                    Console.WriteLine($"  {at}: match decided for player {d.Declared}: winners {string.Join(",", d.Winners)}");
                    break;
            }
    }

    /// <summary>
    /// A map script's ticks one at a time, its events printed, and every cinematic it starts finished at once, as a
    /// presentation that skips it would (lua.md §4.3: the command <c>core.game.cinematicfinished</c>). Returns the cinematics
    /// finished. A world loaded while a cinematic played (its pause is saved) has it finished before the first tick, as the game's
    /// match does.
    /// </summary>
    static int RunScriptTicks(Sadk.Engine.Mods.ModSet set, Sadk.Session.SimHost host, Sadk.Engine.Simulation.World world, int ticks)
    {
        set.Simulation!.Commands.TryGet("core.game.cinematicfinished", out var finished);
        int cinematics = 0;
        if (finished is not null && world.LoadedFromSave && world.View<Sadk.Engine.Simulation.ISacrificesView>() is { Paused: true })
        {
            host.Submit((Sadk.Engine.Simulation.IGameCommand)Activator.CreateInstance(finished.Type)!, force: true);
            cinematics++;
        }
        for (int i = 0; i < ticks; i++)
            foreach (var r in host.Step(1).Records)
            {
                var events = r.Events.ToArray();
                PrintScriptEvents(r.Tick, events);
                if (finished is not null && events.Any(e => e is Sadk.Engine.Simulation.ScriptUi { Function: "menu.startCinematic" }))
                {
                    host.Submit((Sadk.Engine.Simulation.IGameCommand)Activator.CreateInstance(finished.Type)!, force: true);
                    cinematics++;
                }
            }
        return cinematics;
    }

    /// <summary>
    /// The end of a map script's run: the store, the quest slots in use, the reports, the error count.
    /// </summary>
    static void PrintScriptSummary(Sadk.Engine.Simulation.World world, int cinematics, IReadOnlyList<string> log)
    {
        if (world.View<Sadk.Engine.Simulation.IMapScriptView>() is not { } script) return;
        Console.WriteLine($"map script: {cinematics} cinematics finished, {script.ErrorCount} Lua errors, {log.Count} log lines");
        foreach (var (key, value) in script.ScriptData) Console.WriteLine($"  sd {key} = {value}");
        foreach (var line in script.Reports) Console.WriteLine($"  report: {line}");
    }
    /// <summary>
    /// The milestones of a scripted session's ticks with their ticks: each command's result, the settlers made, the buildings
    /// added, removed, upgraded and completed, the player messages (added to the players' lists or refreshing a listed one,
    /// <see cref="MessageTally"/>), the ships and harbours, the packages made and taken off
    /// the map, the deposits harvested, the military's garrisons, fights, strikes and deaths, the eliminations and the winner.
    /// </summary>
    static void PrintMilestones(Sadk.Session.FrameTicks frame, MessageTally messages)
    {
        foreach (var r in frame.Records)
        {
            // the message lists first, as the match takes a tick off its messages before the tick's posts
            if (r.Tick >= 0) messages.Tick();
            foreach (var e in r.Events.ToArray())
                switch (e)
                {
                    case Sadk.Engine.Simulation.CommandResolved c:
                        Console.WriteLine($"  {c.Command}: {c.Result}");
                        break;
                    // the economy's milestones: settlers made, buildings completed, player messages
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "settler" } a:
                        Console.WriteLine($"  tick {r.Tick}: settler {a.Id} ({a.Type?.Key}) of player {a.Owner} at {a.Cell}");
                        break;
                    case Sadk.Engine.Simulation.BuildingAdded a:
                        Console.WriteLine($"  tick {r.Tick}: building {a.Id} added ({a.Reason}): {a.Type?.Key} of player {a.Owner} at {a.Cell}");
                        break;
                    case Sadk.Engine.Simulation.BuildingRemoved b:
                        Console.WriteLine($"  tick {r.Tick}: building {b.Id} removed ({b.Reason}{(b.Destroyed ? ", destroyed" : "")}): {b.Type?.Key} of player {b.Owner}");
                        break;
                    case Sadk.Engine.Simulation.UpgradeStarted u:
                        Console.WriteLine($"  tick {r.Tick}: building {u.Id} upgrade to {u.Target?.Key} started");
                        break;
                    case Sadk.Engine.Simulation.UpgradeCancelled u:
                        Console.WriteLine($"  tick {r.Tick}: building {u.Id} upgrade cancelled");
                        break;
                    case Sadk.Engine.Simulation.BuildingCompleted b:
                        Console.WriteLine($"  tick {r.Tick}: building {b.Id} completed");
                        break;
                    // the streets' upgrades (a busy street of a tribe with a second carrier)
                    case Sadk.Engine.Simulation.StreetUpgraded su:
                        Console.WriteLine($"  tick {r.Tick}: street {su.Street} of player {su.Owner} upgraded");
                        break;
                    case Sadk.Engine.Simulation.MessagePosted m:
                        // whether the message list adds it or refreshes a listed one (MessageTally)
                        var refreshed = messages.Note(m);
                        Console.WriteLine($"  tick {r.Tick}: message {m.MessageKey}{(m.Args.Count > 0 && m.Args[0].Length > 0 ? $" ({m.Args[0]})" : "")} " +
                                          $"for player {m.Player} at {m.Cell}: {(refreshed is null ? "added" : $"refreshes the one at {refreshed.Cell}")}");
                        break;
                    // the navy: ships made and gone, harbours linked to their flags
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "ship" } sa:
                        Console.WriteLine($"  tick {r.Tick}: ship {sa.Id} of player {sa.Owner} at {sa.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "ship" } sr:
                        Console.WriteLine($"  tick {r.Tick}: ship {sr.Id} gone ({sr.Reason}) at {sr.Cell}");
                        break;
                    case Sadk.Engine.Simulation.HarbourLinked hl:
                        Console.WriteLine($"  tick {r.Tick}: harbour {hl.Harbour} {(hl.Flag.IsValid ? $"linked to flag {hl.Flag}, player {hl.Owner}" : "lost its flag")}");
                        break;
                    // the goods: packages made and taken off the map, deposits harvested
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "package" } p:
                        Console.WriteLine($"  tick {r.Tick}: package {p.Id} ({p.Type?.Key}) of player {p.Owner} at {p.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "package" } p:
                        Console.WriteLine($"  tick {r.Tick}: package {p.Id} gone ({p.Reason}) at {p.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "deposit" } d:
                        Console.WriteLine($"  tick {r.Tick}: deposit {d.Id} ({d.Type?.Key}) gone ({d.Reason}) at {d.Cell}");
                        break;
                    // the military's milestones: garrisons, fights, strikes, deaths, ownership changes
                    case Sadk.Engine.Simulation.GarrisonChanged g:
                        Console.WriteLine($"  tick {r.Tick}: building {g.Building} garrison: {g.FlagSoldiers} present, zone {g.Zone}");
                        break;
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "fight" } fa:
                        Console.WriteLine($"  tick {r.Tick}: fight {fa.Id} of player {fa.Owner} started");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "fight" } fr:
                        Console.WriteLine($"  tick {r.Tick}: fight {fr.Id} ended");
                        break;
                    case Sadk.Engine.Simulation.StrikeLanded st:
                        Console.WriteLine($"  tick {r.Tick}: strike {st.Attacker} → {st.Target}, {st.Damage} life points");
                        break;
                    case Sadk.Engine.Simulation.EntityRemoved { Kind.Name: "settler", Reason: Sadk.Engine.Simulation.RemoveReason.Died } died:
                        Console.WriteLine($"  tick {r.Tick}: settler {died.Id} ({died.Type?.Key}) of player {died.Owner} died at {died.Cell}");
                        break;
                    case Sadk.Engine.Simulation.EntityAdded { Kind.Name: "building", Reason: Sadk.Engine.Simulation.AddReason.Transferred } ba:
                        Console.WriteLine($"  tick {r.Tick}: building {ba.Id} ({ba.Type?.Key}) now of player {ba.Owner}");
                        break;
                    // the outcome: eliminations of players (not of the unused slots) and the declared winner
                    case Sadk.Engine.Simulation.PlayerDefeated { WasActive: true } d:
                        Console.WriteLine($"  tick {r.Tick}: player {d.Index} eliminated");
                        break;
                    case Sadk.Engine.Simulation.MatchDecided d:
                        Console.WriteLine($"  tick {r.Tick}: won by player {d.Declared} (side {string.Join(", ", d.Winners)}; lost {string.Join(", ", d.Losers)})");
                        break;
                }
        }
    }

    /// <summary>
    /// The end summary of a scripted session: the stores' stocks, the attached streets and the flags per player, the
    /// buildings under construction, upgrading or holding inputs, and per message key the posts and the messages they added.
    /// </summary>
    static void PrintScriptSummary(Sadk.Engine.Simulation.World world, MessageTally messages)
    {
        // the stores' stocks at the end
        var ids = new List<Sadk.Engine.Simulation.EntityId>();
        if (world.Map is { } map)
            world.Query(Sadk.Engine.Simulation.EntityKind.Building, Sadk.Engine.Simulation.GridRect.All(map.Width, map.Height), ids);
        foreach (var id in ids)
            if (world.TryGet<Sadk.Engine.Simulation.IBuildingView>(id, out var b) && b.Type?.Definition is Sadk.Engine.Content.BuildingDef { Depot: true })
                Console.WriteLine($"  building {id} ({b.Type.Key}) of player {b.Owner}: " +
                                  string.Join(", ", b.OutputStock.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key.Key} {kv.Value}")));
        if (world.View<Sadk.Engine.Simulation.IStreetNetView>() is { } net)
            for (int p = 0; p < 8; p++)
                if (net.FlagsOf(p).Count > 0 || net.StreetsOf(p).Count > 0)
                    Console.WriteLine($"  player {p}: {net.FlagsOf(p).Count} flags, {net.StreetsOf(p).Count(s => s.Attached)} streets" +
                                      string.Concat(net.StreetsOf(p).Where(s => s.Attached).Select(s => $"; street {s.Id}: {s.Path[0]} to {s.Path[^1]}, {s.Path.Count} cells, length {s.Length}" +
                                          (s.StreetType == Sadk.Engine.Simulation.StreetType.Land ? "" : $", {s.StreetType}") +
                                          (s.SecondCarrier.IsValid ? $", second carrier {s.SecondCarrier}" : ""))));
        // the buildings still under construction or upgrading, or holding inputs: their fractions, site stock and input stock
        static string Goods(IEnumerable<KeyValuePair<Sadk.Engine.Registry.RegistryEntry, int>> s) => string.Join(" ", s.Select(e => $"{e.Key.Key} {e.Value}"));
        foreach (var id in ids)
            if (world.TryGet<Sadk.Engine.Simulation.IBuildingView>(id, out var b) && (b.UnderConstruction || b.Upgrading || b.InputStock.Any()))
                Console.WriteLine($"  building {id} ({b.Type?.Key}): " + (b.Upgrading
                    ? $"upgrading to {b.UpgradeTarget?.Key}, {b.UpgradeRemainingA}/{b.UpgradeRemainingB}"
                    : b.UnderConstruction ? $"site {b.RemainingA}/{b.RemainingB}" : "finished") +
                    $"{(b.Paused ? ", paused" : "")}; site stock [{Goods(b.SiteStock)}], input [{Goods(b.InputStock)}], hit points {b.HitpointRatio}");
        // the player messages: posted, and added to the message lists (the rest refreshed a listed one)
        foreach (var (key, posted, added) in messages.Counts)
            Console.WriteLine($"  messages {key}: {posted} posted, {added} added to the lists");
    }

    /// <summary>
    /// Per player after a run: the buildings by type (finished and sites), the flags and attached streets, and the goods of its
    /// depots (the stock a computer player plans with).
    /// </summary>
    static void PrintPlayerSummary(Sadk.Engine.Simulation.World world)
    {
        if (world.Map is not { } map) return;
        var ids = new List<Sadk.Engine.Simulation.EntityId>();
        world.Query(Sadk.Engine.Simulation.EntityKind.Building, Sadk.Engine.Simulation.GridRect.All(map.Width, map.Height), ids);
        var buildings = new List<Sadk.Engine.Simulation.IBuildingView>();
        foreach (var id in ids)
            if (world.TryGet<Sadk.Engine.Simulation.IBuildingView>(id, out var b)) buildings.Add(b);
        var net = world.View<Sadk.Engine.Simulation.IStreetNetView>();
        foreach (int owner in buildings.Select(b => b.Owner).Distinct().Order())
        {
            var own = buildings.Where(b => b.Owner == owner).ToList();
            Console.WriteLine($"player {owner}: {own.Count} buildings, {own.Count(b => b.UnderConstruction)} sites" +
                              (net is null ? "" : $", {net.FlagsOf(owner).Count} flags, {net.StreetsOf(owner).Count(s => s.Attached)} streets" +
                                                  $" ({net.StreetsOf(owner).Count(s => s.Attached && s.StreetType == Sadk.Engine.Simulation.StreetType.Upgraded)} upgraded," +
                                                  $" {net.StreetsOf(owner).Count(s => s.Attached && s.SecondCarrier.IsValid)} with a second carrier)"));
            foreach (var g in own.GroupBy(b => b.Type?.Key ?? "?").OrderBy(g => g.Key, StringComparer.Ordinal))
                Console.WriteLine($"  {g.Key}: {g.Count(b => !b.UnderConstruction)} finished, {g.Count(b => b.UnderConstruction)} sites");
            var stock = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var b in own.Where(b => b.Type?.Definition is Sadk.Engine.Content.BuildingDef { Depot: true }))
                foreach (var kv in b.OutputStock)
                    if (kv.Value > 0) stock[kv.Key.Key] = stock.GetValueOrDefault(kv.Key.Key) + kv.Value;
            Console.WriteLine($"  depot stock: {string.Join(", ", stock.Select(kv => $"{kv.Key} {kv.Value}"))}");
        }
    }

    /// <summary>
    /// A command script (<c>RunScript</c>'s format) as (tick, command) pairs in file order.
    /// </summary>
    static List<(int Tick, IGameCommand Command)> ReadScript(string path, Sadk.Engine.Mods.ModSet set)
    {
        var registry = set.Simulation!.Commands;
        var json = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var result = new List<(int, IGameCommand)>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], out int tick) || !registry.TryGet(parts[1], out var type))
                throw new InvalidOperationException($"{path}: cannot read \"{line}\"");
            result.Add((tick, (IGameCommand)(System.Text.Json.JsonSerializer.Deserialize(parts.Length > 2 ? parts[2] : "{}", type.Type, json)
                ?? throw new InvalidDataException($"{path}: no fields for {parts[1]}"))));
        }
        return result;
    }

    /// <summary>
    /// Runs a session tick by tick to <paramref name="end"/>: at every tick reached (the gap after it) <paramref name="atTick"/>
    /// first, then the commands of that tick (as <c>RunScript</c> submits them), then the next tick.
    /// </summary>
    static void Drive(SimHost host, World world, List<(int Tick, IGameCommand Command)> commands, int end, Action<int>? atTick, Func<bool>? stop = null)
    {
        int next = 0;
        while (next < commands.Count && commands[next].Tick < world.Tick) next++;
        while (true)
        {
            atTick?.Invoke(world.Tick);
            if (stop?.Invoke() == true) return;
            while (next < commands.Count && commands[next].Tick <= world.Tick) host.Submit(commands[next++].Command, force: true);
            if (world.Tick >= end) return;
            host.Step(1);
        }
    }
}
