using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WeatherWizard.Models;
using Windows.UI;

namespace WeatherWizard.Services;

public static class AppTheme
{
    /// <summary>Soft charcoal — less harsh than pure black in dark mode.</summary>
    public static readonly Color DarkPageBackground = Color.FromArgb(255, 32, 32, 32);

    private static bool? _lastAppliedDark;

    /// <summary>
    /// Applies Light/Dark chrome. For Theme=Auto, uses sunrise/sunset on
    /// <see cref="App.ThemeSunrise"/> / <see cref="App.ThemeSunset"/> (night → dark).
    /// Returns true when the effective light/dark state changed.
    /// </summary>
    public static bool Apply(AppSettings settings)
    {
        var dark = IsDark(settings);
        var changed = _lastAppliedDark != dark;
        _lastAppliedDark = dark;

        if (App.Current.ThemeScope is FrameworkElement root)
        {
            root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
            root.InvalidateMeasure();
            root.InvalidateArrange();
        }

        // Mutate existing brush instances so controls that already resolved ThemeResource update.
        TrySetBrushColor(
            "AppPageBackgroundBrush",
            dark ? DarkPageBackground : Color.FromArgb(255, 255, 255, 255));
        TrySetBrushColor(
            "AppSectionBorderBrush",
            dark ? Color.FromArgb(255, 72, 72, 72) : Color.FromArgb(255, 189, 189, 189));
        TrySetBrushColor(
            "AppBodyTextBrush",
            dark ? Color.FromArgb(255, 236, 236, 236) : Color.FromArgb(255, 0, 0, 0));
        TrySetBrushColor(
            "AppMutedTextBrush",
            dark ? Color.FromArgb(255, 176, 176, 176) : Color.FromArgb(255, 92, 92, 92));

        if (App.Current.MainWindow is { } w)
        {
            try
            {
                var fg = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
                var tb = w.AppWindow.TitleBar;
                tb.ForegroundColor = fg;
                tb.ButtonForegroundColor = fg;
                tb.ButtonHoverForegroundColor = fg;
                tb.ButtonPressedForegroundColor = fg;
                tb.ButtonInactiveForegroundColor = dark ? Microsoft.UI.Colors.LightGray : Microsoft.UI.Colors.DimGray;
                tb.InactiveForegroundColor = dark ? Microsoft.UI.Colors.DarkGray : Microsoft.UI.Colors.Gray;
            }
            catch
            {
                // TitleBar color APIs can vary by OS/SDK; ignore if unsupported.
            }
        }

        return changed;
    }

    private static void TrySetBrushColor(string key, Color color)
    {
        var rd = Application.Current.Resources;
        if (rd.ContainsKey(key) && rd[key] is SolidColorBrush sb)
        {
            try
            {
                sb.Color = color;
                return;
            }
            catch
            {
                // Brush may be immutable in some cases; replace.
            }
        }

        rd[key] = new SolidColorBrush(color);
    }

    public static bool IsAuto(AppSettings settings) =>
        string.Equals(settings.Theme, "Auto", StringComparison.OrdinalIgnoreCase);

    public static bool IsDark(AppSettings settings)
    {
        if (IsAuto(settings))
        {
            return SolarTimeHelper.IsNight(
                DateTimeOffset.Now,
                App.Current.ThemeSunrise,
                App.Current.ThemeSunset);
        }

        return string.Equals(settings.Theme, "Dark", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Normalized theme token for settings UI: Light, Dark, or Auto.</summary>
    public static string NormalizeThemeValue(string? theme)
    {
        if (string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase))
            return "Dark";
        if (string.Equals(theme, "Auto", StringComparison.OrdinalIgnoreCase))
            return "Auto";
        return "Light";
    }
}
