using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The ruins of a building (<c>NVillage::Remains</c>, 0x48 bytes, ctor S 00564210; village-buildings.md §2.7, §3.17): the
/// remains type, the building type, its id (drawn by the constructor), the anchor, the burning ticks left, the footprint it
/// blocks (the dead building's size mask) and the tribe key of the building's variant.
/// </summary>
public sealed class Remains : MapEntity
{
    public override EntityKind Kind => EntityKind.Remains;

    /// <summary>
    /// The remains type (<c>rm_create</c>).
    /// </summary>
    public RemainsDef? Definition => Type?.Definition as RemainsDef;

    /// <summary>
    /// +0x08: the type of the building that left them.
    /// </summary>
    public RegistryEntry? BuildingType { get; internal set; }

    /// <summary>
    /// +0x28 <c>burnTicks</c>: from the remains type's burning time, one less per tick; gone below 1.
    /// </summary>
    public int BurnTicks { get; internal set; }

    /// <summary>
    /// +0x40: the tribe key of the building's variant (<c>variantKey</c>).
    /// </summary>
    public int VariantKey { get; internal set; } = -1;

    /// <summary>
    /// The size mask of the dead building (the <c>Blocking</c>'s).
    /// </summary>
    public int Size { get; internal set; }
}
