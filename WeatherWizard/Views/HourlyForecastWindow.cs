using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WeatherWizard.Models;
using Windows.Graphics;

namespace WeatherWizard.Views;

/// <summary>Next 12 hours of temperature, conditions, and precip chance.</summary>
public sealed class HourlyForecastWindow : Window
{
    public HourlyForecastWindow(IReadOnlyList<HourlyForecastSlot> hours, string? locationLabel = null)
    {
        Title = string.IsNullOrWhiteSpace(locationLabel)
            ? "Next 12 hours"
            : $"Next 12 hours — {locationLabel}";

        var stack = new StackPanel { Spacing = 0 };
        foreach (var hour in hours)
        {
            var line = new TextBlock
            {
                Text = $"{hour.TimeLabel}   {hour.Emoji}   {hour.TempDisplay}   {hour.Conditions}   {hour.PrecipDisplay}",
                FontSize = 14,
                TextWrapping = TextWrapping.WrapWholeWords,
                Margin = new Thickness(0, 0, 0, 8),
                IsTextSelectionEnabled = true,
            };
            stack.Children.Add(line);
        }

        if (hours.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Hourly forecast is not available right now.",
                FontSize = 14,
                TextWrapping = TextWrapping.WrapWholeWords,
            });
        }

        var scroll = new ScrollViewer
        {
            Padding = new Thickness(16),
            Content = stack,
        };
        Content = new Border { Child = scroll };

        var lines = stack.Children.OfType<TextBlock>().ToList();
        Activated += (_, _) =>
        {
            try
            {
                if (Application.Current.Resources.TryGetValue("AppPageBackgroundBrush", out var bg) && bg is Brush bgBrush)
                    ((Border)Content).Background = bgBrush;
                if (Application.Current.Resources.TryGetValue("AppBodyTextBrush", out var fg) && fg is Brush fgBrush)
                {
                    foreach (var line in lines)
                        line.Foreground = fgBrush;
                }
            }
            catch
            {
                // Fall back to system defaults.
            }
        };

        try
        {
            AppWindow.Resize(new SizeInt32(520, 480));
        }
        catch
        {
            // Ignore if AppWindow not ready.
        }
    }
}
