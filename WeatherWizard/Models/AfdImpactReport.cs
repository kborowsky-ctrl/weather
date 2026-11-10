namespace WeatherWizard.Models;

/// <summary>Short badge categories only — storm, cold, heat, or wind.</summary>
public enum AfdImpactKind
{
    Storm,
    Cold,
    Heat,
    Wind,
}

/// <summary>Impactful KEY MESSAGE bullets from the local NWS Area Forecast Discussion.</summary>
public sealed record AfdImpactReport(
    string Office,
    DateTimeOffset? Issued,
    IReadOnlyList<string> Messages,
    AfdImpactKind Kind)
{
    public string BadgeText => Kind switch
    {
        AfdImpactKind.Storm => "Storm potential",
        AfdImpactKind.Cold => "Cold potential",
        AfdImpactKind.Heat => "Heat potential",
        AfdImpactKind.Wind => "Wind potential",
        _ => "Weather potential",
    };
}
