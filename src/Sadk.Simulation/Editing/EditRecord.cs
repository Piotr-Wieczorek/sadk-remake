using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// A change of the edited world that is not a grid value or a tracked entity (<see cref="EditRecord"/>): a start position, an
/// ambient sound, a harbour's link. It undoes and redoes itself; <see cref="MapEditing.Note"/> adds it to the open edit after
/// it was made.
/// </summary>
[ModApi(Since = "0.3")]
public interface IEditChange
{
    /// <summary>
    /// Puts the world back as it was before the change.
    /// </summary>
    void Undo(World world);

    /// <summary>
    /// Makes the change again after <see cref="Undo"/>.
    /// </summary>
    void Redo(World world);

    /// <summary>
    /// About how much memory the change keeps, in bytes (the editor's history is bounded by memory, map-editor.md §5).
    /// </summary>
    long Bytes => 64;
}

/// <summary>
/// The values of a cell that an edit may change, kept by <see cref="EditRecord"/>: its pattern, its grid bits and its ground
/// resource. The object layers are not among them: the tracked entities set and clear their own.
/// </summary>
public readonly record struct CellValues(int Pattern, uint GridState, CellResource Resource);

/// <summary>
/// One edit of the map editor (docs/remake/map-editor.md §5: a brush stroke from press to release, one dialog's Apply), as
/// <see cref="MapEditing"/> recorded it: the heights and the cell values it touched, each before and after; the entities it
/// added and removed (<see cref="IEditObjectKind"/>), in the order it did; the other changes it noted (<see cref="IEditChange"/>).
/// <see cref="MapEditing.Undo"/> puts the world back as it was before, <see cref="MapEditing.Redo"/> as it was after.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditRecord
{
    internal readonly List<int> HeightIndex = new();
    internal readonly List<int> HeightBefore = new();
    internal readonly List<int> HeightAfter = new();
    internal readonly List<int> CellIndex = new();
    internal readonly List<CellValues> CellBefore = new();
    internal readonly List<CellValues> CellAfter = new();
    internal readonly List<Step> Steps = new();
    internal readonly HashSet<int> HeightSeen = new();
    internal readonly HashSet<int> CellSeen = new();

    internal EditRecord(string name) => Name = name;

    /// <summary>
    /// What the edit was, a text key or a plain name ("!core.mapeditor.mode.heights"); the editor shows it beside Undo and Redo.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The vertices whose heights the edit changed (empty: none).
    /// </summary>
    public GridRect Vertices { get; internal set; } = GridRect.Empty;

    /// <summary>
    /// The cells whose values the edit may have changed (empty: none).
    /// </summary>
    public GridRect Cells { get; internal set; } = GridRect.Empty;

    /// <summary>
    /// How many places the edit changed: the heights and cell values that differ after it, the entities it added or removed,
    /// and its other changes ("1,204 places changed", the status bar's message).
    /// </summary>
    public int Changed { get; internal set; }

    /// <summary>
    /// Whether the edit changed nothing; the editor keeps no history step for it.
    /// </summary>
    public bool IsEmpty => Changed == 0;

    /// <summary>
    /// About how much memory the record keeps, in bytes.
    /// </summary>
    public long Bytes
    {
        get
        {
            long bytes = 128 + HeightIndex.Count * 12L + CellIndex.Count * 32L;
            foreach (var s in Steps) bytes += s.Bytes;
            return bytes;
        }
    }

    /// <summary>
    /// A step of the edit besides the grid values: an entity added or removed, or a noted change; undone last first.
    /// </summary>
    internal abstract class Step
    {
        public abstract void Undo(World world);
        public abstract void Redo(World world);
        public abstract long Bytes { get; }
    }

    /// <summary>
    /// An entity the edit added (<c>added</c>) or removed, with the token its kind puts it back with: for a removed one the token
    /// read before the removal; for an added one the token read when the undo takes it off.
    /// </summary>
    internal sealed class ObjectStep(IEditObjectKind kind, EntityId id, bool added, object? token) : Step
    {
        object? token = token;

        /// <summary>
        /// The entity's kind.
        /// </summary>
        public EntityKind Kind => kind.Kind;

        /// <summary>
        /// The entity.
        /// </summary>
        public EntityId Id => id;

        /// <summary>
        /// The token it is put back with; null for an added one before an undo took it off.
        /// </summary>
        public object? Token => token;

        public override void Undo(World world)
        {
            if (added) TakeOff(world);
            else PutBack(world);
        }

        public override void Redo(World world)
        {
            if (added) PutBack(world);
            else TakeOff(world);
        }

        public override long Bytes => 48;

        void TakeOff(World world)
        {
            token = kind.Capture(world, id);
            if (token is not null) kind.Detach(world, token);
        }

        void PutBack(World world)
        {
            if (token is not null) kind.Reattach(world, token);
        }
    }

    /// <summary>
    /// A change noted with <see cref="MapEditing.Note"/>.
    /// </summary>
    internal sealed class ChangeStep(IEditChange change) : Step
    {
        public IEditChange Change => change;

        public override void Undo(World world) => change.Undo(world);
        public override void Redo(World world) => change.Redo(world);
        public override long Bytes => change.Bytes;
    }
}
