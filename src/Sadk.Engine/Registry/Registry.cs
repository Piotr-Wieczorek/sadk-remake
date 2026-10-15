namespace Sadk.Engine.Registry;

/// [stub, filled by the registry work] The one registry of the game's content (architecture §3, mods.md §6.3-§6.5):
/// entries by kind and key, filled in the data stage, frozen afterwards and checksummed for multiplayer.
public sealed partial class Registry
{
    public bool IsFrozen { get; private set; }

    /// Resolves references, assigns runtime indices, validates, computes the checksum; read-only afterwards.
    public void Freeze() => IsFrozen = true;

    /// Hash over every simulation-relevant field of every entry (mods.md §6.5); valid after `Freeze`.
    public string Checksum { get; private set; } = "";
}
