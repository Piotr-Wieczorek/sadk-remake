using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Declared grid layers for GridLayerTests (docs/remake/mod-api.md M7, api-15): a layer of the map, one per player, one on the
// vertices, and a system that writes the first two in its ticks.

/// <summary>
/// An int per cell of the map.
/// </summary>
[SlotImplementation(Name)]
public sealed class HeatLayer : GridLayerType<int>
{
    public const string Name = "gridtest.heat";
}

/// <summary>
/// A ushort per cell and player slot.
/// </summary>
[SlotImplementation(Name)]
public sealed class ScentLayer : GridLayerType<ushort>
{
    public const string Name = "gridtest.scent";
    public override bool PerPlayer => true;
}

/// <summary>
/// A byte per vertex of the height grid; nothing writes it.
/// </summary>
[SlotImplementation(Name)]
public sealed class WetLayer : GridLayerType<byte>
{
    public const string Name = "gridtest.wet";
    public override GridExtent Extent => GridExtent.Vertices;
}

/// <summary>
/// The object layer of the entity kind <c>gridtest.cart</c> (<see cref="MapLayer.ObjectsOf"/>).
/// </summary>
[SlotImplementation(Name)]
public sealed class CartObjects : GridLayerType<EntityId>
{
    public const string Name = "objects.gridtest.cart";
    public static EntityKind Kind => new("gridtest.cart");
}

/// <summary>
/// An object layer by its name that holds no entity ids: the catalog refuses it.
/// </summary>
[SlotImplementation("objects.gridtest.bad")]
public sealed class BadObjects : GridLayerType<int>;

/// <summary>
/// A layer that takes the name of the map's heights: the catalog refuses it.
/// </summary>
[SlotImplementation("heights")]
public sealed class HeightsAgain : GridLayerType<int>;

/// <summary>
/// A layer of a type with a reference inside: the catalog refuses it.
/// </summary>
[SlotImplementation("gridtest.managed")]
public sealed class ManagedLayer : IGridLayerType
{
    public Type ElementType => typeof(KeyValuePair<int, string>);
}

/// <summary>
/// Writes the heat and the scent every tick by the tick's number and the world's random generator: a cell each, a rectangle
/// filled every 50 ticks, a bulk write every 40, the scent of the players 0 and 1 in turn every third tick; a cart's id into
/// the carts' object layer every fifth tick, when the match declares it.
/// </summary>
[SimSystem("gridtest.writer")]
public sealed class GridWriter : SimSystem
{
    GridLayer<int>? heat;
    GridLayer<ushort>? scent;
    GridLayer<EntityId>? carts;

    public override void Update()
    {
        if (World.Map is not { Width: > 0, Height: > 0 } map) return;
        heat ??= World.GridLayers.Layer<int>(HeatLayer.Name);
        scent ??= World.GridLayers.Layer<ushort>(ScentLayer.Name);
        carts ??= World.GridLayers.ObjectsOf(CartObjects.Kind);
        int t = World.Tick, w = map.Width, h = map.Height;
        heat.Set((t * 7) % w, (t * 13) % h, t + 1);
        heat.Set((int)World.Random.Next((uint)w), (int)World.Random.Next((uint)h), heat.At(1, 1) + t);
        if (t % 5 == 0 && carts is not null) carts.Set((t * 3) % w, 2, new EntityId(1000 + t));
        if (t % 3 == 0) scent.Set((t * 5) % w, (t * 11) % h, (ushort)(t & 0xffff), player: t / 3 % 2);
        if (t % 50 == 25) heat.Fill(GridRect.Around(new MapPos((t * 3) % w, (t * 17) % h), 4), -t);
        if (t % 40 == 10)
        {
            var rect = new GridRect(2, 2, Math.Min(9, w - 1), Math.Min(5, h - 1));
            var plane = heat.Write(rect);
            for (int y = rect.Y0; y <= rect.Y1; y++)
                for (int x = rect.X0; x <= rect.X1; x++) plane[y * w + x] += x ^ y ^ t;
        }
    }
}
