namespace WeatherWizard.Models;

/// <summary>One hour in the next-12-hours window opened from Today.</summary>
public sealed record HourlyForecastSlot(
    DateTimeOffset Time,
    string TimeLabel,
    string Conditions,
    string TempDisplay,
    string PrecipDisplay,
    string Emoji);
