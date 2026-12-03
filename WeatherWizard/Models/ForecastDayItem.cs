using Microsoft.UI.Xaml;
using WeatherWizard.Services;

namespace WeatherWizard.Models;

public sealed class ForecastDayItem
{
    public DateOnly Date { get; init; }

    public string DayLabel { get; init; } = "";

    /// <summary>First line in the Period column (e.g. Tonight, Today, Thu).</summary>
    public string PeriodTitle { get; init; } = "";

    /// <summary>Second line under the period (e.g. May 15th).</summary>
    public string DateSubtitle { get; init; } = "";

    /// <summary>Plain-language conditions for the grid.</summary>
    public string ConditionsDisplay { get; init; } = "";

    /// <summary>Emoji for the weather-code column (same family as current conditions).</summary>
    public string ConditionEmoji { get; init; } = "";

    /// <summary>Hi/Lo column text (e.g. H 72° / L 54°).</summary>
    public string HiLoDisplay { get; init; } = "";

    /// <summary>Precip column (e.g. 40% or —).</summary>
    public string PrecipPercentDisplay { get; init; } = "";

    public int WeatherCode { get; init; }

    public string Summary { get; init; } = "";

    public double HighF { get; init; }

    public double LowF { get; init; }

    public int? PrecipChance { get; init; }

    public string PrecipDisplay =>
        PrecipChance is int p ? $"{p}% precip" : "";

    /// <summary>
    /// The current daytime period opens the Next 12 hours window.
    /// NWS names that row "This Afternoon" or "Today", so it is marked explicitly.
    /// </summary>
    public bool OpensHourlyForecast { get; set; }

    /// <summary>1 for the clickable current-day row, 0 for every other row.</summary>
    public double TodayOutlineOpacity => OpensHourlyForecast ? 1 : 0;

    /// <summary>Space between the Today label and its outline. Other rows stay flush.</summary>
    public Thickness HourlyChipPadding =>
        OpensHourlyForecast ? new Thickness(8, 5, 8, 5) : new Thickness(0);

    /// <summary>Extra room above and below the Today chip so it clears the row text and divider.</summary>
    public Thickness HourlyChipMargin =>
        OpensHourlyForecast ? new Thickness(0, 4, 4, 4) : new Thickness(0);

    public Thickness HourlyChipBorderThickness =>
        OpensHourlyForecast ? new Thickness(1.5) : new Thickness(0);

    /// <summary>
    /// Marks the first forecast period (Today, This Afternoon, or Tonight) so its click
    /// opens the Next 12 hours window. The first row is always the current period.
    /// </summary>
    public static void MarkHourlyForecastRow(IEnumerable<ForecastDayItem> days)
    {
        foreach (var day in days)
        {
            day.OpensHourlyForecast = true;
            return;
        }
    }

    public string HighLowLine =>
        HiLoDisplay.Length > 0 ? HiLoDisplay : $"H {Math.Round(HighF)}° / L {Math.Round(LowF)}°";

    public string? SunriseText { get; init; }

    public string? SunsetText { get; init; }

    public DateTimeOffset? SunriseAt { get; init; }

    public DateTimeOffset? SunsetAt { get; init; }

    /// <summary>Night period (e.g. Tonight) — use moon icon for clear skies.</summary>
    public bool IsNightPeriod { get; init; }

    public DateTimeOffset? MoonPhaseAt { get; init; }

    public string SunLine
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(SunriseText))
                parts.Add($"↑ {SunriseText}");
            if (!string.IsNullOrWhiteSpace(SunsetText))
                parts.Add($"↓ {SunsetText}");
            return parts.Count == 0 ? string.Empty : string.Join("  ", parts);
        }
    }

    /// <summary>Legacy compact line (e.g. logging / diagnostics).</summary>
    public string CompactLine =>
        $"{PeriodTitle}  {ConditionEmoji}  {HiLoDisplay}  {WeatherCodeInterpreter.Short(WeatherCode, IsNightPeriod)}  {PrecipPercentDisplay}";
}
