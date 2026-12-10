using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <remarks>
/// <para>
/// The map editor's undo (docs/remake/map-editor.md §5): a doodad put back on the map as the same object, with its id, after
/// <see cref="Remove"/> took it off. A remake addition for a world in set-up mode (<see cref="Editing.MapEditing"/>).
/// </para>
/// </remarks>
public sealed partial class DoodadSystem
{
    /// <summary>
    /// Puts a doodad that <see cref="Remove"/> took off back on the map: into its class and, static or blocking, into the index
    /// of its vertex; a blocking one sets grid bit 0x400 on its cell again; announced again.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void Reattach(Doodad d)
    {
        var held = classes[(int)d.Class];
        if (held.ContainsKey(d.Id)) throw new ArgumentException($"{d} is on the map already", nameof(d));
        held[d.Id] = d;
        var map = World.System<MapSystem>();
        int key = d.FinePos.Y * map.VertexWidth + d.FinePos.X;
        if (d.Class == DoodadClass.Static) staticAt[key] = d;
        else if (d.Class == DoodadClass.Blocking)
        {
            blockingAt[key] = d;
            if (map.InMap(d.Cell)) map.SetBits(d.Cell, GridBits.LogicObject);
        }
        World.Emit(d.Added(AddReason.Placed));
    }
}
