using System.Text;
using System.Text.RegularExpressions;
using WeatherWizard.Models;

namespace WeatherWizard.Services;

/// <summary>
/// Pulls AFD KEY MESSAGES and keeps only storm-system / extreme heat-cold / strong-wind wording.
/// Drops dry, seasonable, gusty-only, shower, and other routine forecast chatter.
/// </summary>
public static partial class AfdImpactParser
{
    private static readonly string[] StormPhrases =
    [
        "storminess", "storm track", "storm system", "storm strength", "storms",
        "winter storm", "ice storm", "severe thunderstorm", "severe weather",
        "tornado", "blizzard", "hurricane", "tropical storm", "nor'easter", "noreaster",
        "derecho", "thundersnow",
    ];

    private static readonly string[] HeatPhrases =
    [
        "excessive heat", "dangerous heat", "extreme heat", "record heat", "heat wave",
    ];

    private static readonly string[] ColdPhrases =
    [
        "dangerous cold", "extreme cold", "bitter cold", "arctic", "wind chill",
        "hard freeze", "killing freeze", "freeze warning", "frost advisory", "widespread freeze",
    ];

    private static readonly string[] WindPhrases =
    [
        "high wind", "high winds", "damaging wind", "damaging winds", "strong wind", "strong winds",
        "extreme wind", "extreme winds",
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
            if (TryReadBulletPrefix(trimmed, out var content))
            {
                FlushBullet(bullets, current);
                current.Append(content);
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

        return ClassifyText(t) is not null;
    }

    public static AfdImpactKind Classify(IReadOnlyList<string> messages)
    {
        var joined = Normalize(string.Join(' ', messages));
        return ClassifyText(joined) ?? AfdImpactKind.Storm;
    }

    private static AfdImpactKind? ClassifyText(string t)
    {
        if (HeatPhrases.Any(p => t.Contains(p, StringComparison.Ordinal))
            || (WordBoundary(t, "heat") && !ContainsAny(t, "storm", "storminess")))
            return AfdImpactKind.Heat;

        if (ColdPhrases.Any(p => t.Contains(p, StringComparison.Ordinal)))
            return AfdImpactKind.Cold;

        if (StormPhrases.Any(p => t.Contains(p, StringComparison.Ordinal))
            || WordBoundary(t, "storm"))
            return AfdImpactKind.Storm;

        // Strong/damaging/high winds only — not "gusty".
        if (WindPhrases.Any(p => t.Contains(p, StringComparison.Ordinal)))
            return AfdImpactKind.Wind;

        return null;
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

    /// <summary>Supports dash bullets (<c>- …</c>) and numbered KEY MESSAGES (<c>1) …</c> / <c>1. …</c>).</summary>
    private static bool TryReadBulletPrefix(string trimmed, out string content)
    {
        content = "";
        if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed == "-")
        {
            content = trimmed.Length >= 2 ? trimmed[2..].Trim() : "";
            return true;
        }

        var m = NumberedBulletRegex().Match(trimmed);
        if (!m.Success)
            return false;

        content = m.Groups[1].Value.Trim();
        return true;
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

    [GeneratedRegex(@"^\d+[\)\.]\s+(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberedBulletRegex();

    [GeneratedRegex(
        @"\.KEY MESSAGES\.\.\.\s*(.*?)(?:\n&&|\n\.(?:DISCUSSION|NEAR TERM|SHORT TERM|LONG TERM|AVIATION|MARINE|FIRE|HYDROLOGY|CLIMATE|PRELIMINARY POINT))",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex KeyMessagesSectionRegex();
}
