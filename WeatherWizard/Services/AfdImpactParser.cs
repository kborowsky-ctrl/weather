using System.Text;
using System.Text.RegularExpressions;
using WeatherWizard.Models;

namespace WeatherWizard.Services;

/// <summary>
/// Pulls AFD KEY MESSAGES and keeps only storm / severe / flood / wind / extreme heat-cold wording.
/// Drops dry, seasonable, quiet, and other routine forecast chatter.
/// </summary>
public static partial class AfdImpactParser
{
    private static readonly string[] ImpactPhrases =
    [
        "storminess", "storm track", "winter storm", "ice storm", "severe thunderstorm",
        "severe weather", "flash flood", "freezing rain", "heavy snow", "heavy rain",
        "excessive heat", "dangerous heat", "extreme heat", "record heat",
        "dangerous cold", "extreme cold", "bitter cold", "arctic", "wind chill",
        "high wind", "damaging wind", "strong wind", "damaging winds", "strong winds",
        "tornado", "blizzard", "hurricane", "tropical storm", "nor'easter", "noreaster",
        "derecho", "thundersnow",
    ];

    private static readonly string[] ImpactWords =
    [
        "storm", "severe", "tornado", "thunder", "blizzard", "flood", "flooding",
        "hurricane", "typhoon", "heat", "frigid", "sleet", "ice", "wintry",
    ];

    /// <summary>Routine wording that must not raise a badge by itself.</summary>
    private static readonly string[] QuietPhrases =
    [
        "dry & seasonable", "dry and seasonable", "mainly dry", "seasonable weather",
        "quiet weather", "no significant", "gradually more sunshine", "more sunshine",
        "pleasant", "fair weather", "seasonable temperatures", "seasonable temps",
    ];

    public static IReadOnlyList<string> ExtractKeyMessages(string productText)
    {
        var text = productText.Replace("\r\n", "\n");
        var match = KeyMessagesSectionRegex().Match(text);
        if (!match.Success)
            return [];

        var body = match.Groups[1].Value;
        var bullets = new List<string>();
        var current = new StringBuilder();

        foreach (var rawLine in body.Split('\n'))
        {
            var line = rawLine.TrimEnd();
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed == "-")
            {
                FlushBullet(bullets, current);
                current.Append(trimmed.Length >= 2 ? trimmed[2..].Trim() : "");
                continue;
            }

            if (current.Length == 0)
                continue;

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                FlushBullet(bullets, current);
                continue;
            }

            if (current.Length > 0)
                current.Append(' ');
            current.Append(trimmed);
        }

        FlushBullet(bullets, current);
        return bullets;
    }

    public static IReadOnlyList<string> FilterImpactful(IEnumerable<string> messages) =>
        messages.Where(IsImpactful).ToList();

    public static bool IsImpactful(string message)
    {
        var t = Normalize(message);
        if (t.Length == 0)
            return false;

        if (QuietPhrases.Any(q => t.Contains(q, StringComparison.Ordinal)))
        {
            // Allow through only if a real hazard phrase is also present.
            if (!HasImpactSignal(t))
                return false;
        }

        return HasImpactSignal(t);
    }

    public static AfdImpactKind Classify(IReadOnlyList<string> messages)
    {
        var joined = Normalize(string.Join(' ', messages));
        if (ContainsAny(joined, "excessive heat", "dangerous heat", "extreme heat", "record heat", "heat wave")
            || (WordBoundary(joined, "heat") && !ContainsAny(joined, "storm", "storminess")))
            return AfdImpactKind.Heat;
        if (ContainsAny(joined, "frigid", "arctic", "wind chill", "bitter cold", "extreme cold", "dangerous cold"))
            return AfdImpactKind.Cold;
        // Storm / severe takes priority over incidental "wet snow" / "wintry" wording in the same bullet.
        if (ContainsAny(joined, "storminess", "storm track", "severe weather", "severe thunderstorm", "tornado", "derecho", "hurricane", "tropical storm", "nor'easter", "noreaster")
            || WordBoundary(joined, "storm"))
            return AfdImpactKind.Storm;
        if (ContainsAny(joined, "blizzard", "winter storm", "ice storm", "freezing rain", "heavy snow", "wintry", "sleet"))
            return AfdImpactKind.Winter;
        if (ContainsAny(joined, "flood", "flooding", "heavy rain"))
            return AfdImpactKind.Flood;
        if (ContainsAny(joined, "high wind", "damaging wind", "strong wind", "damaging winds", "strong winds"))
            return AfdImpactKind.Wind;
        return AfdImpactKind.Storm;
    }

    private static bool HasImpactSignal(string t)
    {
        if (ImpactPhrases.Any(p => t.Contains(p, StringComparison.Ordinal)))
            return true;

        foreach (var word in ImpactWords)
        {
            if (WordBoundary(t, word))
                return true;
        }

        // "freeze" / "frost" only when framed as a hazard, not a light frost mention in a quiet day.
        if ((WordBoundary(t, "freeze") || WordBoundary(t, "frost"))
            && ContainsAny(t, "hard freeze", "killing freeze", "freeze warning", "frost advisory", "widespread freeze", "freeze expected"))
            return true;

        // Watching/monitoring alone is not enough — need a hazard noun nearby.
        if (ContainsAny(t, "monitoring", "watching", "potential")
            && ContainsAny(t, "storm", "storminess", "severe", "blizzard", "flood", "ice", "snow", "heat", "cold", "wind"))
            return true;

        return false;
    }

    private static bool ContainsAny(string t, params string[] parts) =>
        parts.Any(p => t.Contains(p, StringComparison.Ordinal));

    private static bool WordBoundary(string t, string word)
    {
        var i = 0;
        while ((i = t.IndexOf(word, i, StringComparison.Ordinal)) >= 0)
        {
            var beforeOk = i == 0 || !char.IsLetterOrDigit(t[i - 1]);
            var after = i + word.Length;
            var afterOk = after >= t.Length || !char.IsLetterOrDigit(t[after]);
            if (beforeOk && afterOk)
                return true;
            i += word.Length;
        }

        return false;
    }

    private static string Normalize(string s)
    {
        var t = s.Replace('\n', ' ').Trim().ToLowerInvariant();
        while (t.Contains("  ", StringComparison.Ordinal))
            t = t.Replace("  ", " ", StringComparison.Ordinal);
        return t;
    }

    private static void FlushBullet(List<string> bullets, StringBuilder current)
    {
        if (current.Length == 0)
            return;
        var text = current.ToString().Trim();
        current.Clear();
        if (text.Length > 0)
            bullets.Add(text);
    }

    [GeneratedRegex(
        @"\.KEY MESSAGES\.\.\.\s*(.*?)(?:\n&&|\n\.(?:DISCUSSION|NEAR TERM|SHORT TERM|LONG TERM|AVIATION|MARINE|FIRE|HYDROLOGY|CLIMATE|PRELIMINARY POINT))",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex KeyMessagesSectionRegex();
}
