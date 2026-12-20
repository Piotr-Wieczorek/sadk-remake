using Core.Game.MapScript;

namespace Core.Game.Sacrifices;

/// <remarks>
/// <para>
/// The sacrifices stand still while a cinematic's screen is open (<see cref="ICinematicPause"/>: <see cref="BeginCinematic"/>,
/// <see cref="EndCinematic"/>).
/// </para>
/// </remarks>
public sealed partial class SacrificeSystem : ICinematicPause;
