using Core.Game.Rendering.Buildings;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Archery.Client;

/// <summary>
/// The archery mod's client part: its towers carry the bow flag.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx) => ctx.Own(BuildingFlags.Register(new ArcheryFlag()));
}

/// <summary>
/// The archery tower's military flag: it holds no soldiers, so the original's rule gives it none
/// (<c>HasMilitaryFlag</c> S 0055fd00 wants a soldier limit); it shows the bow flag without a count (mesh 12) once it stands.
/// </summary>
public sealed class ArcheryFlag : IMilitaryFlagProvider
{
    public bool HasFlag(BuildingDef type) => type.Entry?.Key.StartsWith("archery.tower", StringComparison.Ordinal) == true;

    public MilitaryFlagState? FlagOf(IWorldView world, EntityId building) =>
        world.TryGet<IBuildingView>(building, out var b)
            ? new MilitaryFlagState(Active: b.RemainingA <= 0 && b.RemainingB <= 0, Soldiers: 0, Bow: true, Military: false, Zone: 0)
            : null;
}
