using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace CombatDemo;

/// <summary>
/// The combat features of the accessibility pass's first round, set up for player 0 (a Bavarian god) against the computer
/// player 1 on MP_2P_steinfjord, as a player would do it, through the player's commands and the opened operations; each
/// step posts a message at its place (a click in the message list moves the camera there):
/// <list type="bullet">
/// <item><description>towers carry the territory to the enemy's border (a god's building stands at once, with its
/// territory);</description></item>
/// <item><description>a watchtower at the front is upgraded to the archery tower (archery), which shoots the enemy's
/// settlers in range, carriers above all; the demo reports the settlers it killed;</description></item>
/// <item><description>the Doctrine of the Human Wave (humanwave) is ordered and started at a temple, then the swordsmen
/// attack the enemy's nearest military building: their groups lose less to the dampening.</description></item>
/// </list>
/// </summary>
[SimSystem("democombat.showcase", After = "core.game.village")]
public sealed class CombatShowcase : GameSystem
{
    const int Me = 0, Enemy = 1;
    int tick, killed, lost, felled, fightLinks;
    bool attacking;
    Building? archer;

    public override void Start(MatchSetup setup)
    {
        On<SoldierFightLinkChanged>(e => { if (e.Entered) fightLinks++; });
        // the enemy's settlers the archery tower's arrows kill (any settler of the enemy dying near it)
        On<EntityRemoved>(e =>
        {
            if (e.Reason != RemoveReason.Died || e is BuildingRemoved) return;   // a handler of the base type gets buildings too
            if (archer is { } a && HexGrid.Distance(e.Cell, a.Cell) <= 10 && e.Owner == Enemy) killed++;
            if (attacking && e.Kind == EntityKind.Settler) { if (e.Owner == Me) lost++; else if (e.Owner == Enemy) felled++; }
        });
    }

    public override void Update()
    {
        tick++;
        if (tick == 2) SetUp();
        if (tick == 1900) StartDoctrine();
        if (tick == 2000) Attack();
        if (tick == 60 && archer is { } t) SendCarriersPast(t);
        if (tick == 3000 || tick == 4200) ReportAttack();
        if (tick % 1200 == 0 && archer is { } a) Say($"Demo: the archery tower has killed {killed} of the enemy's settlers", a.Cell);
    }

    Building? castle, enemyCastle, temple;

    void SetUp()
    {
        castle = Village.Buildings.FirstOrDefault(b => b.Owner == Me && VillageSystem.IsHeadquartersType(b.Definition));
        enemyCastle = Village.Buildings.FirstOrDefault(b => b.Owner == Enemy && VillageSystem.IsHeadquartersType(b.Definition));
        if (castle is null || enemyCastle is null)
        {
            Say("Demo: needs player 0 and a computer player 1 with their castles (MP_2P_steinfjord)", MapPos.None);
            return;
        }
        var map = World.System<MapSystem>();
        // the towers toward the enemy until the border is near its territory
        var towerType = World.Registry!.Get(BaseKinds.Building, "towerBav");
        int towers = 0;
        for (; towers < 10 && DistanceToEnemy(map, out _) > 9; towers++)
            if (PlaceNearestToEnemy(map, towerType) is null) break;
        Say($"Demo: {towers} towers carry the territory to the enemy's border", enemyCastle.Cell);
        // the archery tower: a watchtower at the front, upgraded (a god's upgrade completes in the next tick)
        if (PlaceNearestToEnemy(map, World.Registry!.Get(BaseKinds.Building, "watchTowerBav")) is { } watch)
        {
            var result = World.Execute(new StartUpgrade(watch.Id.Value), Me);
            archer = watch;
            Say(result.Accepted ? "Demo: the watchtower at the front becomes the archery tower; it shoots the enemy's carriers in range"
                : $"Demo: the watchtower's upgrade was refused ({result})", watch.Cell);
        }
        // the swordsmen's guard houses at the front (their garrisons walk in from the castle)
        var guard = World.Registry!.Get(BaseKinds.Building, "guardHouseBav");
        int guards = 0;
        for (int i = 0; i < 2; i++) if (PlaceNearestToEnemy(map, guard) is not null) guards++;
        for (int i = 0; i < 3; i++) if (PlaceNearestToEnemy(map, towerType) is not null) guards++;
        Say($"Demo: {guards} guard houses and towers at the front fill with swordsmen for the attack", enemyCastle.Cell);
        // the temple of the doctrine: the start territory has no large place, so a tower away from the enemy gains land first
        var away = new MapPos(Math.Clamp(2 * castle.Cell.X - enemyCastle.Cell.X, 0, map.Width - 1), Math.Clamp(2 * castle.Cell.Y - enemyCastle.Cell.Y, 0, map.Height - 1));
        for (int i = 0; i < 3 && temple is null; i++)
        {
            temple = Place("sacrificeBav", castle, 3, 40, quiet: true);
            if (temple is null) PlaceNearestTo(map, towerType, away);
        }
        if (temple is null) Say("Demo: no place for the temple", castle.Cell);
    }

    // the enemy's carriers keep to their own streets, out of the bow's range: three walk past the tower (the demo's shortcut)
    void SendCarriersPast(Building tower)
    {
        var carrier = World.Registry!.Entries(BaseKinds.Good).FirstOrDefault(e => e.Definition is GoodDef { SettlerType: SettlerType.Carrier });
        if (carrier is null) return;
        int sent = 0;
        foreach (var cell in HexGrid.Ring(tower.Cell, 4))
        {
            if (sent == 3) break;
            if (World.System<MapSystem>().InMap(cell) && World.System<SettlerSystem>().CreateSettler(Enemy, cell, carrier, false) is not null) sent++;
        }
        Say($"Demo: {sent} of the enemy's carriers walk past the archery tower (the demo's shortcut: the enemy's own keep out of range)", tower.Cell);
    }

    // ── the Doctrine of the Human Wave, then the attack ────────────────────────────────────────────────────────────────
    void StartDoctrine()
    {
        if (temple is not { } t) return;
        var sacrifices = World.System<SacrificeSystem>();
        var doctrine = World.Registry!.Get(BaseKinds.Sacrifice, "humanwave.doctrineBav");
        int refusal = sacrifices.CheckCanOrder(t, doctrine.Id);
        if (refusal == 4)
        {
            // the doctrine needs research (9000 ticks): done at once (the demo's shortcut)
            sacrifices.PlayerData(Me).Research.Researched[doctrine.Id] = 0;
            refusal = sacrifices.CheckCanOrder(t, doctrine.Id);
        }
        if (refusal != 0)
        {
            Say($"Demo: the temple cannot order the doctrine (reason {refusal})", t.Cell);
            return;
        }
        sacrifices.Order(t, doctrine.Id);
        // its costs delivered at once (the demo's shortcut), then started as the player's start button does
        foreach (var cost in ((SacrificeDef)doctrine.Definition!).Costs) t.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        if (sacrifices.CheckCanStart(t) == 0)
        {
            sacrifices.StartOrdered(t);
            var strikes = World.System<MilitarySystem>().StrikeRules;
            Say($"Demo: the Doctrine of the Human Wave runs: a group of three swordsmen strikes {1 + strikes.SuperiorityOf(Me, 3) * 2:0.0}× one soldier's net damage (the enemy's {1 + strikes.SuperiorityOf(Enemy, 3) * 2:0.0}×)", t.Cell);
        }
    }

    void Attack()
    {
        if (enemyCastle is null) return;
        // the enemy's military building nearest to the front (its castle without one)
        var front = archer?.Cell ?? enemyCastle.Cell;
        target = Village.Buildings.Where(b => b.Owner == Enemy && b.Finished && b.Definition.Military.SoldierLimit > 0)
            .OrderBy(b => HexGrid.Distance(b.Cell, front)).FirstOrDefault() ?? enemyCastle;
        var result = World.Execute(new StartAttack(target.Id.Value, 1f), Me);
        attacking = result.Accepted;
        Say(result.Accepted ? "Demo: the swordsmen attack under the doctrine" : $"Demo: the attack was refused ({result})", target.Cell);
    }

    Building? target;

    void ReportAttack()
    {
        if (target is not { } t) return;
        Say((World.Building(t.Id) is { } still ? $"Demo: the attacked building is player {still.Owner}'s now" : "Demo: the attacked building is gone")
            + $"; since the attack the enemy lost {felled} settlers, player 0 {lost}; {fightLinks} soldiers entered fights", t.Cell);
    }

    // ── helpers ────────────────────────────────────────────────────────────────────────────────────────────────────────

    // the distance from the player's territory to the enemy's (and the player's cell nearest it)
    int DistanceToEnemy(MapSystem map, out MapPos nearest)
    {
        nearest = MapPos.None;
        int best = int.MaxValue;
        var enemy = new List<MapPos>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.TerritoryAt(new MapPos(x, y)) == Enemy) enemy.Add(new MapPos(x, y));
        if (enemy.Count == 0) return best;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                if (map.TerritoryAt(c) != Me) continue;
                foreach (var e in enemy)
                    if (HexGrid.Distance(c, e) is var d && d < best)
                    {
                        best = d;
                        nearest = c;
                    }
            }
        return best;
    }

    Building? PlaceNearestToEnemy(MapSystem map, RegistryEntry type) => PlaceNearestTo(map, type, enemyCastle!.Cell);

    // a building of the type on the player's cell nearest the target where it can stand, by the player's command
    Building? PlaceNearestTo(MapSystem map, RegistryEntry type, MapPos target)
    {
        var def = (BuildingDef)type.Definition!;
        var cells = new List<MapPos>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.TerritoryAt(new MapPos(x, y)) == Me) cells.Add(new MapPos(x, y));
        foreach (var cell in cells.OrderBy(c => HexGrid.Distance(c, target)))
        {
            if (!def.CanPlaceAt(World, cell, Me)) continue;
            if (World.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), Me).Accepted && World.BuildingAt(cell) is { } b) return b;
        }
        return null;
    }

    Building? Place(string key, Building near, int from, int to, bool quiet = false)
    {
        var type = World.Registry!.Get(BaseKinds.Building, key);
        var def = (BuildingDef)type.Definition!;
        var map = World.System<MapSystem>();
        var own = new List<MapPos>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.TerritoryAt(new MapPos(x, y)) == Me && HexGrid.Distance(new MapPos(x, y), near.Cell) is var d && d >= from && d <= to) own.Add(new MapPos(x, y));
        foreach (var cell in own.OrderBy(c => HexGrid.Distance(c, near.Cell)))
        {
            if (!def.CanPlaceAt(World, cell, Me)) continue;
            if (World.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), Me).Accepted && World.BuildingAt(cell) is { } b) return b;
        }
        if (!quiet) Say($"Demo: no place for {key}", near.Cell);
        return null;
    }

    // in the message list (a click moves the camera to the cell) and on the console (a headless run)
    void Say(string text, MapPos cell)
    {
        World.Emit(new MessagePosted(Me, text, 3, cell));
        Console.WriteLine($"tick {tick}: {text} at ({cell.X}, {cell.Y})");
    }
}
