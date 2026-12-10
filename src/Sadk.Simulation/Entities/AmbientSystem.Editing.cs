using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// An ambient sound source was put on the map (<c>NLogic::Ambients::Add</c> S 00536f40 calls its observer's first slot).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record AmbientAdded(int Sound, MapPos Cell) : SimEvent;

/// <summary>
/// An ambient sound source was taken off the map (<c>NLogic::Ambients::RemoveAt</c> S 00536970 calls its observer's second slot).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record AmbientRemoved(int Sound, MapPos Cell) : SimEvent;

/// <remarks>
/// <para>
/// The original editor's ambient tool (map-editor-devtools.md §2.3 mode 13, §3.4): <c>NLogic::Ambients::FindAt</c> S 00536590,
/// <c>Add</c> S 00536f40 and <c>RemoveAt</c> S 00536970, which only the editor calls, and the map editor's undo
/// (docs/remake/map-editor.md §5): an ambient put back at its place in the list.
/// </para>
/// </remarks>
public sealed partial class AmbientSystem
{
    /// <summary>
    /// <c>NLogic::Ambients::FindAt</c> S 00536590: the index of the first ambient on the cell, or −1.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int FindAt(MapPos cell)
    {
        for (int i = 0; i < ambients.Count; i++)
            if (ambients[i].Cell == cell) return i;
        return -1;
    }

    /// <summary>
    /// <c>NLogic::Ambients::Add</c> S 00536f40: an ambient of a sound appended, no test whether the cell has one (the editor's
    /// rule, map-editor-devtools.md §3.10, is the caller's); announced (<see cref="AmbientAdded"/>, the observer's call).
    /// </summary>
    [ModApi(Since = "0.3")]
    public void Add(int sound, MapPos cell) => Insert(ambients.Count, new Ambient(sound, cell));

    /// <summary>
    /// <c>NLogic::Ambients::RemoveAt</c> S 00536970: the first ambient on the cell announced (<see cref="AmbientRemoved"/>) and
    /// erased in order; returns its index, −1 when the cell has none.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int RemoveAt(MapPos cell)
    {
        int index = FindAt(cell);
        if (index >= 0) RemoveIndex(index);
        return index;
    }

    /// <summary>
    /// The ambient at an index taken out and announced (the map editor's undo of an <see cref="Add"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public void RemoveIndex(int index)
    {
        var a = ambients[index];
        World.Emit(new AmbientRemoved(a.Sound, a.Cell));
        ambients.RemoveAt(index);
    }

    /// <summary>
    /// An ambient put in at an index and announced (the map editor's undo of a <see cref="RemoveAt"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public void Insert(int index, Ambient a)
    {
        ambients.Insert(Math.Clamp(index, 0, ambients.Count), a);
        World.Emit(new AmbientAdded(a.Sound, a.Cell));
    }
}
