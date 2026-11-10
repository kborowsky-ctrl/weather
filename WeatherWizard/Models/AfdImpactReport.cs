namespace WeatherWizard.Models;

public enum AfdImpactKind
{
    Storm,
    Winter,
    Flood,
    Wind,
    Heat,
    Cold,
}

/// <summary>Impactful KEY MESSAGE bullets from the local NWS Area Forecast Discussion.</summary>
public sealed record AfdImpactReport(
    string Office,
    DateTimeOffset? Issued,
    IReadOnlyList<string> Messages,
    AfdImpactKind Kind)
{
    public string BadgeText
    {
        get
        {
            if (Messages.Count == 0)
                return "";

            var raw = Messages[0].Replace('\n', ' ').Trim();
            while (raw.Contains("  ", StringComparison.Ordinal))
                raw = raw.Replace("  ", " ", StringComparison.Ordinal);

            // Prefer a short lead-in; fall back to a truncated first sentence.
            if (raw.StartsWith("Monitoring ", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("Watching ", StringComparison.OrdinalIgnoreCase))
            {
                var cut = raw.IndexOf(',');
                if (cut is > 20 and < 72)
                    return raw[..cut];
            }

            if (raw.Length <= 64)
                return raw;

            var period = raw.IndexOf('.');
            if (period is > 24 and <= 64)
                return raw[..period];

            return raw[..61].TrimEnd() + "…";
        }
    }
}
