using WeatherWizard.Models;
using Windows.UI;

namespace WeatherWizard.Services;

public static class AfdImpactColors
{
    public static Color BackgroundFor(AfdImpactKind kind) => kind switch
    {
        AfdImpactKind.Storm => Color.FromArgb(255, 0xFF, 0x57, 0x22),
        AfdImpactKind.Winter => Color.FromArgb(255, 0xB3, 0xE5, 0xFC),
        AfdImpactKind.Flood => Color.FromArgb(255, 0x00, 0x89, 0x7B),
        AfdImpactKind.Wind => Color.FromArgb(255, 0x9E, 0x9E, 0x9E),
        AfdImpactKind.Heat => Color.FromArgb(255, 0xD3, 0x2F, 0x2F),
        AfdImpactKind.Cold => Color.FromArgb(255, 0x7E, 0x57, 0xC2),
        _ => Color.FromArgb(255, 0xF0, 0xF0, 0xF0),
    };

    public static Color ForegroundFor(AfdImpactKind kind) => kind switch
    {
        AfdImpactKind.Winter or AfdImpactKind.Wind => Color.FromArgb(255, 0, 0, 0),
        _ => Color.FromArgb(255, 255, 255, 255),
    };
}
