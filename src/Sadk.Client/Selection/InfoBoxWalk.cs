using Godot;
using Core.Game.Debug;
using Core.Game.ReadModel.Queries;
using Core.Game.Rendering.BuildMode;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The kept boxes' walk (<c>core.game.infobox.walk</c>, docs/development.md "Game"): the local player's buildings selected in
/// turn, in the order of their ids (at most <c>per</c> of each box type, all with 0), then back, forward, … for its rounds, each
/// box checked against one built anew for the same object (<see cref="InfoBoxView.Check"/>) and pictured. Between two buildings
/// the selection is cleared for longer than the box's fade, so a building of a type shown before shows in its kept box; with
/// <c>direct</c> the next building is selected while the box still shows (the same type's box follows it, another type's
/// replaces it while the old one fades). With <c>furnish</c> (a god player) it first places one building of each type of the
/// tribe's build menu around the home building (complete at once; those that widen the territory first, towards the four
/// sides). With <c>site</c> it then places a site of a type it showed (production first, the first with room) beside the home
/// building with god mode off, joins the home building's flag to its flag by a street, checks the site's box, lets
/// it be built (god mode on for the materials, game speed 20) and checks the finished building's box.
/// </summary>
internal sealed partial class InfoBoxWalk : Node
{
    // a building of the local player: its type and whether it is finished, and its flag's cell
    sealed record Found(EntityId Id, MapPos Cell, int Type, BuildingDef? Def, bool Finished, bool Depot, MapPos Flag);

    enum Phase { Asking, Furnishing, Walking, SitePlacing, SiteStreet, Site, Building, Finished, Done, Measuring, Gone }

    readonly BuildController build = null!;
    readonly int rounds, wait, gap, per;
    readonly bool direct, site, measure, furnish;
    readonly string shots = "";
    QueryTicket<List<Found>>? asked;
    QueryTicket<MapPos?>? placeAsked;
    List<Found> all = new();
    readonly List<Found> chosen = new();
    readonly Dictionary<string, int> perType = new(StringComparer.Ordinal);
    readonly Dictionary<EntityId, string> boxOf = new();
    List<BuildMenuEntry> types = new();
    List<Found> siteTypes = new();
    int siteType;
    Phase phase = Phase.Asking;
    int round, index, frame, same, differ, reopened, waited, placed, pictures;
    bool checking, furnished;
    Found? home;
    MapPos siteCell = MapPos.None;

    public InfoBoxWalk() { }

    public InfoBoxWalk(BuildController build, BoxWalkParams p)
    {
        Name = "InfoBoxWalk";
        this.build = build;
        rounds = Math.Max(1, p.Rounds);
        wait = Math.Max(10, p.Wait);
        gap = Math.Max(1, p.Gap);
        per = Math.Max(0, p.Per);
        direct = p.Direct;
        site = p.Site;
        shots = p.Shots;
        measure = p.Measure;
        furnish = p.Furnish;
    }

    // the local player's buildings asked once no earlier walk runs (a walk asked while another runs waits for it)
    void Ask()
    {
        var parent = GetParent();
        for (int i = 0, me = GetIndex(); i < me; i++)
            if (parent.GetChild(i) is InfoBoxWalk earlier && !earlier.IsQueuedForDeletion()) return;
        int local = build.Local;
        asked = build.Host.Ask(WorldQuery.Of(world =>
        {
            var found = new List<Found>();
            if (world.Map is not { } map) return found;
            var ids = new List<EntityId>();
            world.Query(EntityKind.Building, new GridRect(0, 0, map.Width - 1, map.Height - 1), ids);
            ids.Sort((a, b) => a.Value.CompareTo(b.Value));
            foreach (var id in ids)
                if (world.TryGet<IBuildingView>(id, out var b) && b.Owner == local)
                {
                    var def = b.Type?.Definition as BuildingDef;
                    var flag = world.TryGet<IEntityView>(b.EntranceFlag, out var f) ? f.Cell : MapPos.None;
                    found.Add(new Found(id, b.Cell, b.Type?.Id ?? 0, def, b.RemainingA <= 0 && b.RemainingB <= 0, def?.Depot == true, flag));
                }
            return found;
        }));
    }

    List<Found> Round => round == 0 ? all : chosen;

    Found At => round % 2 == 0 ? Round[index] : Round[Round.Count - 1 - index];

    public override void _Process(double delta)
    {
        switch (phase)
        {
            case Phase.Asking:
                if (asked is null) Ask();
                if (asked is not { } ticket || !ticket.TryGet(out var buildings)) return;
                asked = null;
                all = buildings;
                home = all.FirstOrDefault(b => b.Depot && b.Finished) ?? all.FirstOrDefault();
                if (furnish && !furnished && home is not null && build.LocalTribe is { } tribe)
                {
                    // one building of each type the menu offers, the first of its kind; the ones that widen the territory
                    // first, so the others find room
                    var seen = new HashSet<BuildingDef>();
                    types = BuildMenuModel.For(tribe, 0).Where(e => e.Enabled && seen.Add(e.Building))
                        .OrderByDescending(e => e.Building.Military.TerritoryRange).ToList();
                    GD.Print($"core.game.infobox.walk: furnishing: {types.Count} types around {home.Cell}");
                    phase = Phase.Furnishing;
                    frame = 0;
                    return;
                }
                GD.Print($"core.game.infobox.walk: {all.Count} buildings of the local player, {rounds} rounds, at most {(per == 0 ? "all" : per.ToString(System.Globalization.CultureInfo.InvariantCulture))} of each box type");
                phase = all.Count > 0 ? Phase.Walking : Phase.Done;
                return;
            case Phase.Furnishing:
                Furnish();
                return;
            case Phase.Walking:
                Walk();
                return;
            case Phase.SitePlacing:
                PlaceSite();
                return;
            case Phase.SiteStreet:
                SiteStreet();
                return;
            case Phase.Site:
                // the site selected and checked; then built with the god's materials at speed 20
                if (frame == 0) build.Click(siteCell);
                else if (frame == wait) StartCheck("site");
                else if (frame == wait + 8)
                {
                    Count("site");
                    GD.Print($"core.game.infobox.walk: site: god mode {build.Host.Submit(new DebugGodMode(build.Local, true))}, speed {build.Host.Submit(new SetGameSpeed(20))}");
                    phase = Phase.Building;
                    waited = 0;
                }
                frame++;
                return;
            case Phase.Building:
                // the site's box until the building stands; the finished building's box follows the selection
                if (build.Box.Part?.Box.Name is { } shown && shown != SelectionKind.Construction)
                {
                    GD.Print($"core.game.infobox.walk: site: finished after {waited} frames, box {shown}");
                    phase = Phase.Finished;
                    frame = 0;
                }
                else if (++waited > 7200)
                {
                    GD.Print($"core.game.infobox.walk: site: not finished in 7200 frames (box {build.Box.Part?.Box.Name ?? "none"})");
                    EndSite();
                }
                return;
            case Phase.Finished:
                if (frame == wait) StartCheck("finished");
                else if (frame == wait + 8)
                {
                    Count("finished");
                    EndSite();
                }
                frame++;
                return;
            case Phase.Done:
                GD.Print($"core.game.infobox.walk: done: {same} boxes as built anew, {differ} with differences, {reopened} of them kept boxes shown again; " +
                         $"kept {build.Box.KeptCount} boxes with {build.Box.KeptNodes()} controls");
                if (measure)
                {
                    // the kept boxes' memory: twice with them (the noise), then twice after they were dropped
                    Measure("kept");
                    phase = Phase.Measuring;
                    frame = 0;
                    return;
                }
                QueueFree();
                phase = Phase.Gone;
                return;
            case Phase.Measuring:
                frame++;
                if (frame == 30) Measure("kept, 30 frames later");
                else if (frame == 31) build.Box.DropKept();
                else if (frame == 61) Measure("dropped");
                else if (frame == 91)
                {
                    Measure("dropped, 30 frames later");
                    QueueFree();
                    phase = Phase.Gone;
                }
                return;
        }
    }

    // one type at a time: the placeable cell nearest to the home building asked, the building placed (a god's is complete at
    // once), the next asked after the tick that placed it
    void Furnish()
    {
        if (placeAsked is { } ask)
        {
            if (!ask.TryGet(out var cell)) return;
            placeAsked = null;
            var t = types[placed];
            if (cell is { } at) GD.Print($"core.game.infobox.walk: furnishing: {t.Entry.Key} at {at}: {build.Host.Submit(new PlaceBuilding(t.Entry.Id, at.X, at.Y))}");
            else GD.Print($"core.game.infobox.walk: furnishing: {t.Entry.Key}: no cell");
            placed++;
            frame = 0;
            return;
        }
        if (++frame < 20) return;
        if (placed >= types.Count)
        {
            furnished = true;
            phase = Phase.Asking;
            return;
        }
        // a territory's building towards one of the four sides in turn, any other beside the home building
        var next = types[placed];
        var around = home!.Cell;
        if (next.Building.Military.TerritoryRange > 0)
            around = (placed % 4) switch
            {
                0 => new MapPos(around.X + 12, around.Y),
                1 => new MapPos(around.X - 12, around.Y),
                2 => new MapPos(around.X, around.Y + 12),
                _ => new MapPos(around.X, around.Y - 12),
            };
        placeAsked = build.Host.Ask(new NearestPlaceableCell(build.Local, next.Building, around, 30));
    }

    // a site beside the home building, placed with god mode off (a god's building would stand complete): of the types the walk
    // showed, production first, the first with room
    void PlaceSite()
    {
        if (placeAsked is { } ask)
        {
            if (!ask.TryGet(out var cell)) return;
            placeAsked = null;
            var type = siteTypes[siteType];
            if (cell is not { } at)
            {
                if (++siteType < siteTypes.Count) frame = 19;
                else
                {
                    GD.Print("core.game.infobox.walk: site: no room for any type");
                    phase = Phase.Done;
                }
                return;
            }
            siteCell = at;
            GD.Print($"core.game.infobox.walk: site: {type.Def!.Name} at {at}: {build.Host.Submit(new PlaceBuilding(type.Type, at.X, at.Y))}");
            phase = Phase.SiteStreet;
            frame = 0;
            asked = null;
            return;
        }
        if (frame == 0)
        {
            GD.Print($"core.game.infobox.walk: site: god mode {build.Host.Submit(new DebugGodMode(build.Local, false))}");
            siteTypes = chosen.Where(f => f.Finished && f.Def is { Depot: false } && f.Def.Military.TerritoryRange == 0)
                .OrderBy(f => boxOf.GetValueOrDefault(f.Id) == SelectionKind.Production ? 0 : 1).ToList();
            siteType = 0;
        }
        if (++frame < 20) return;
        if (siteType >= siteTypes.Count || home is null)
        {
            GD.Print("core.game.infobox.walk: site: no type");
            phase = Phase.Done;
            return;
        }
        placeAsked = build.Host.Ask(new NearestPlaceableCell(build.Local, siteTypes[siteType].Def!, new MapPos(home.Cell.X + 3, home.Cell.Y + 3), 30));
    }

    // the site's flag joined to the home building's by a street: the street started on the home's flag, finished on the site's
    void SiteStreet()
    {
        frame++;
        if (frame == 20) Ask();
        if (frame < 20) return;
        if (asked is { } ticket)
        {
            if (!ticket.TryGet(out var buildings)) return;
            asked = null;
            all = buildings;
            frame = 30;
        }
        var site = all.FirstOrDefault(b => b.Cell == siteCell);
        if (site is null || home is null || site.Flag.IsNone || home.Flag.IsNone)
        {
            if (frame == 30) GD.Print($"core.game.infobox.walk: site: no site or flag at {siteCell}");
            phase = Phase.Done;
            return;
        }
        if (frame == 31)
        {
            build.RightClick();
            var s = build.Selection;
            build.Click(home.Flag, () =>
            {
                if (s.Kind == SelectionKind.Flag) s.Execute(GameActions.FlagBuildStreet);
                GD.Print($"core.game.infobox.walk: site: street from {home.Flag} ({s.Kind}): mode {s.Mode}");
            });
        }
        else if (frame == 60)
            build.Click(site.Flag, () => GD.Print($"core.game.infobox.walk: site: street to {site.Flag}: mode {build.Selection.Mode}"));
        // the street's route is asked of the simulation: placed when the selection is back in its first mode
        else if (frame > 60 && (build.Selection.Mode == 1 || frame >= 600))
        {
            GD.Print($"core.game.infobox.walk: site: street {(build.Selection.Mode == 1 ? "placed" : "not placed")} after {frame - 60} frames " +
                     $"(last click {build.Selection.LastStreetClick?.ToString() ?? "none"})");
            build.RightClick();
            phase = Phase.Site;
            frame = 0;
        }
    }

    void Measure(string when) =>
        GD.Print($"core.game.infobox.walk: {when}: {build.Box.KeptCount} boxes, {build.Box.KeptNodes()} controls; Godot's memory {OS.GetStaticMemoryUsage()} B, " +
                 $"{Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)} nodes, {Performance.GetMonitor(Performance.Monitor.ObjectCount)} objects, managed {GC.GetTotalMemory(true)} B");

    void EndSite()
    {
        GD.Print($"core.game.infobox.walk: site: speed {build.Host.Submit(new SetGameSpeed(1))}");
        build.RightClick();
        phase = Phase.Done;
    }

    // one building: selected; its box type read (a type shown `per` times already is passed by); checked; counted and pictured
    // (the box built anew freed and drawn without it); the selection cleared and the gap waited
    void Walk()
    {
        if (index >= Round.Count)
        {
            round++;
            index = 0;
            frame = 0;
            if (round < rounds) return;
            phase = site ? Phase.SitePlacing : Phase.Done;
            return;
        }
        var b = At;
        if (frame == 0) build.Click(b.Cell);
        else if (frame == 8 && round == 0)
        {
            string type = build.Box.Part?.Box.Name ?? "";
            int seen = perType.GetValueOrDefault(type);
            if (type.Length == 0 || per > 0 && seen >= per)
            {
                Next();
                return;
            }
            perType[type] = seen + 1;
            boxOf[b.Id] = type;
            chosen.Add(b);
        }
        else if (frame == wait) StartCheck($"{b.Id.Value}");
        else if (frame == wait + 8) Count($"{b.Id.Value}");
        else if (frame == wait + 9 && !direct) build.RightClick();
        else if (frame >= wait + 9 + gap)
        {
            Next();
            return;
        }
        frame++;
    }

    void Next()
    {
        index++;
        frame = 0;
    }

    void StartCheck(string what)
    {
        checking = build.Box.Check();
        if (!checking) GD.Print($"core.game.infobox.walk: {what}: no box shown");
    }

    void Count(string what)
    {
        if (checking && build.Box.LastCheck is { } last)
        {
            if (last.Differences.Count == 0) same++;
            else differ++;
            if (last.Reopened) reopened++;
        }
        if (shots.Length == 0) return;
        Directory.CreateDirectory(shots);
        string box = build.Box.Part?.Box.Name.Replace("core.game.", "", StringComparison.Ordinal) ?? "none";
        GetViewport().GetTexture().GetImage().SaveJpg(Path.Combine(shots, $"walk-{pictures++:000}-{box}-{what}.jpg"), 0.85f);
    }
}
