using System.Reflection;
using System.Text;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A state of a mod's own in one of the base game's state machines (a ship's ferry, military mission or expedition, the
/// street carrier, a mod's settler class; docs/remake/mods.md §14.2 "Mod states by name"): its name and the number the
/// machine knows it by. The number is a function of the name alone (<see cref="ModStates.IdOf"/>), at or above
/// <see cref="ModStates.First"/>, so it is the same in every load order and every mod set, and a save that holds it means the
/// same state wherever it loads; the base game's states keep the original's numbers below it. Name a state with the mod's
/// id first (<c>"fleet.docked"</c>) and declare it once, as a static field of the piece or of a class beside it:
/// <code><![CDATA[
/// public static readonly ModState Docked = new("fleet.docked");
///
/// protected override void UpdateState(in FerryContext c, int state)
/// {
///     if (state != Docked) { base.UpdateState(c, state); return; }
///     …
/// }
/// ]]></code>
/// It converts to its number, so it compares with a state and enters one (<c>c.Enter(Docked)</c>) as a number does; a
/// <c>switch</c> over states tests it with <c>when</c> or an <c>if</c>, as it is not a constant. A remake addition.
/// </summary>
/// <param name="Name">the state's name, the mod's id first</param>
[ModApi(Since = "0.4")]
public readonly record struct ModState(string Name)
{
    /// <summary>
    /// The state's number (<see cref="ModStates.IdOf"/>).
    /// </summary>
    public int Id { get; } = ModStates.IdOf(Name);

    /// <summary>
    /// The state's number, for a comparison with a state and for entering it.
    /// </summary>
    public static implicit operator int(ModState state) => state.Id;

    public override string ToString() => $"{Name} ({Id:x})";
}

/// <summary>
/// The numbers of the mods' states (<see cref="ModState"/>): a function of the name, and the load's check that no two
/// states of a mod set share a number or a name.
/// </summary>
[ModApi(Since = "0.4")]
public static class ModStates
{
    /// <summary>
    /// The lowest number of a mod's state; the original's state machines number theirs below it (a settler's below 0x40, a
    /// ship's ferry, mission and expedition states below 0x10).
    /// </summary>
    public const int First = 0x100;

    /// <summary>
    /// The number of the state of a name: <see cref="First"/> plus the low 30 bits of the name's FNV-1a hash over its UTF-8
    /// bytes. The same on every machine and in every process.
    /// </summary>
    public static int IdOf(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        uint hash = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(name))
        {
            hash ^= b;
            hash *= 16777619;
        }
        return First + (int)(hash & 0x3FFF_FFFF);
    }

    /// <summary>
    /// Whether a state number is a mod's (at or above <see cref="First"/>).
    /// </summary>
    public static bool IsModState(int state) => state >= First;

    /// <summary>
    /// The load's check of a mod set's states (<see cref="SimulationCatalog"/>): every static <see cref="ModState"/> field
    /// declared by a type of a simulation source; a name that two mods declare, or two names with one number, is an error
    /// naming both. One mod may declare a name in more than one place (the same state).
    /// </summary>
    internal sealed class Check
    {
        readonly Dictionary<int, (string Name, string Owner)> byId = new();

        public void Add(string owner, Type type, Diagnostics diagnostics)
        {
            if (type.ContainsGenericParameters) return;
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType != typeof(ModState)) continue;
                ModState state;
                try { state = (ModState)field.GetValue(null)!; }
                catch (TypeInitializationException x)
                {
                    diagnostics.Error(owner, $"the mod state {type.FullName}.{field.Name} could not be read: {x.InnerException?.Message ?? x.Message}", type.FullName);
                    continue;
                }
                if (state.Name is null) continue;
                if (!byId.TryGetValue(state.Id, out var seen))
                {
                    byId[state.Id] = (state.Name, owner);
                    continue;
                }
                if (seen.Name != state.Name)
                    diagnostics.Error(owner, $"the mod states {seen.Name} ({seen.Owner}) and {state.Name} have the same number {state.Id:x}: rename one", $"{type.FullName}.{field.Name}");
                else if (seen.Owner != owner)
                    diagnostics.Error(owner, $"the mod state {state.Name} is declared by {seen.Owner} too: a state's name starts with its mod's id", $"{type.FullName}.{field.Name}");
            }
        }
    }
}
