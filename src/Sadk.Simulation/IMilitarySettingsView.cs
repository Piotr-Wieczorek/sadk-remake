namespace Core.Game;

/// <summary>
/// What the presentation reads of a player's military settings.
/// </summary>
public interface IMilitarySettingsView
{
    float FarFactor { get; }
    float MediumFactor { get; }
    float NearFactor { get; }
    float DefenseFactor { get; }
    bool IgnoresDistanceTo(int other);
}
