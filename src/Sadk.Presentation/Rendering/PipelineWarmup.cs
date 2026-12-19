using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// Looks drawn once ahead of their first use (renderer.md §8.7): a mesh with its materials is put before the camera at a
/// size below a pixel for <see cref="Frames"/> frames, so that the graphics driver builds its pipelines while a world's first
/// picture is made (under the loading panel: <see cref="WorldRenderer.Preparing"/> is true while <see cref="Pending"/>),
/// not in the frame in which the look first appears in play.
/// <para>
/// The remake's own. Godot builds a surface's pipelines when the surface first joins the scene ("surface cache", counted by
/// <c>RenderingServer.RenderingInfo.PipelineCompilationsSurface</c>), and the first surface of a shader pays for the
/// shader: on the maintainer's rig the first crop of a match (the first use of the wheat shader) held a frame for 90 ms
/// (2026-12-19). A layer that knows looks its world does not show yet, but a match can bring, hands one mesh per shader
/// here in its <c>Show</c>.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PipelineWarmup
{
    /// <summary>
    /// How many frames a look is drawn.
    /// </summary>
    public const int Frames = 3;

    /// <summary>
    /// The scale a look is drawn at: a model of 50 units is half a pixel wide at <see cref="Distance"/>.
    /// </summary>
    public const float Scale = 1e-4f;

    /// <summary>
    /// How far before the camera a look is drawn, in world units (beyond the near plane).
    /// </summary>
    public const float Distance = 8f;

    sealed class Entry
    {
        public Rid Mesh, Multimesh, Instance;
        public uint Layers;
        public bool Batched;
        public int Left = Frames;
    }

    readonly List<Entry> entries = new();

    /// <summary>
    /// Whether looks are still to be drawn.
    /// </summary>
    public bool Pending => entries.Count > 0;

    /// <summary>
    /// How many looks were drawn since the object was made (for reports and tests).
    /// </summary>
    public int Drawn { get; private set; }

    /// <summary>
    /// Asks for a mesh to be drawn ahead of its use. The mesh and its surface materials stay the caller's and must live
    /// until <see cref="Pending"/> is false or the world is taken away.
    /// </summary>
    /// <param name="mesh">the rendering server's mesh, its surfaces with their materials</param>
    /// <param name="layers">the render layers its real instances are on (<see cref="RenderLayers"/>)</param>
    /// <param name="batched">whether the real instances are multimeshes (with colour and custom data): the look is then
    /// drawn as one, so the pipelines the engine optimizes in the background are the real ones'</param>
    public void Add(Rid mesh, uint layers, bool batched)
    {
        if (!mesh.IsValid) return;
        entries.Add(new Entry { Mesh = mesh, Layers = layers, Batched = batched });
    }

    /// <summary>
    /// The frame's step: the waiting looks join the scenario before the camera, those drawn for <see cref="Frames"/> frames
    /// leave it.
    /// </summary>
    public void Frame(Rid scenario, Camera3D camera)
    {
        if (entries.Count == 0) return;
        var view = camera.IsInsideTree() ? camera.GlobalTransform : camera.Transform;
        var place = new Transform3D(Basis.FromScale(new Vector3(Scale, Scale, Scale)), view.Origin - view.Basis.Z * Distance);
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (e.Left-- <= 0)
            {
                Free(e);
                entries.RemoveAt(i);
                Drawn++;
                continue;
            }
            if (!e.Instance.IsValid)
            {
                Rid drawn = e.Mesh;
                if (e.Batched)
                {
                    e.Multimesh = RenderingServer.MultimeshCreate();
                    RenderingServer.MultimeshSetMesh(e.Multimesh, e.Mesh);
                    RenderingServer.MultimeshAllocateData(e.Multimesh, 1, RenderingServer.MultimeshTransformFormat.Transform3D, true, true);
                    RenderingServer.MultimeshInstanceSetTransform(e.Multimesh, 0, Transform3D.Identity);
                    RenderingServer.MultimeshInstanceSetColor(e.Multimesh, 0, Colors.White);
                    drawn = e.Multimesh;
                }
                e.Instance = RenderingServer.InstanceCreate2(drawn, scenario);
                RenderingServer.InstanceSetLayerMask(e.Instance, e.Layers);
                // never culled by its size or by a box of its own shader's motion: the point is that it is drawn
                RenderingServer.InstanceSetIgnoreCulling(e.Instance, true);
            }
            RenderingServer.InstanceSetTransform(e.Instance, place);
        }
    }

    /// <summary>
    /// The world is taken away: nothing is drawn any more.
    /// </summary>
    public void Clear()
    {
        foreach (var e in entries) Free(e);
        entries.Clear();
    }

    static void Free(Entry e)
    {
        if (e.Instance.IsValid) RenderingServer.FreeRid(e.Instance);
        if (e.Multimesh.IsValid) RenderingServer.FreeRid(e.Multimesh);
        e.Instance = e.Multimesh = default;
    }
}
