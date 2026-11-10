using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WeatherWizard.Models;
using Windows.Graphics;

namespace WeatherWizard.Views;

/// <summary>Shows impactful KEY MESSAGES from the local NWS Area Forecast Discussion.</summary>
public sealed class AfdImpactWindow : Window
{
    public AfdImpactWindow(AfdImpactReport report, string? locationLabel = null)
    {
        Title = string.IsNullOrWhiteSpace(locationLabel)
            ? $"NWS {report.Office} discussion"
            : $"NWS {report.Office} discussion — {locationLabel}";

        var sb = new StringBuilder();
        sb.AppendLine($"Area Forecast Discussion — NWS {report.Office}");
        if (report.Issued is { } issued)
            sb.AppendLine($"Issued {issued.ToLocalTime():ddd MMM d h:mm tt}");
        sb.AppendLine();
        sb.AppendLine("Impact-related key messages:");
        sb.AppendLine();
        foreach (var msg in report.Messages)
        {
            sb.AppendLine($"• {msg}");
            sb.AppendLine();
        }

        sb.Append("Routine forecast notes (dry, seasonable, quiet weather) are omitted. Source: NWS Area Forecast Discussion.");

        var text = new TextBlock
        {
            Text = sb.ToString(),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.WrapWholeWords,
            FontSize = 13,
            LineHeight = 20,
        };

        var scroll = new ScrollViewer
        {
            Padding = new Thickness(16),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = text,
        };

        Content = new Border { Child = scroll };

        Activated += (_, _) =>
        {
            try
            {
                if (Application.Current.Resources.TryGetValue("AppPageBackgroundBrush", out var bg) && bg is Brush bgBrush)
                    ((Border)Content).Background = bgBrush;
                if (Application.Current.Resources.TryGetValue("AppBodyTextBrush", out var fg) && fg is Brush fgBrush)
                    text.Foreground = fgBrush;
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
