using System.Drawing.Imaging;
using Sd = System.Drawing;

namespace WeatherWizard.Services;

/// <summary>
/// Recolors baked-white NWS RIDGE standard GIFs for dark mode: map fill/chrome go dark,
/// dark labels go light, saturated radar return colors stay as-is.
/// </summary>
public static class NwsRadarDarkRecolor
{
    private const float SaturationCutoff = 0.20f;

    public static byte[] Recolor(byte[] imageBytes)
    {
        using var input = new MemoryStream(imageBytes);
        using var src = Sd.Image.FromStream(input);
        using var bmp = new Sd.Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Sd.Graphics.FromImage(bmp))
        {
            g.Clear(Sd.Color.Transparent);
            g.DrawImage(src, 0, 0, src.Width, src.Height);
        }

        for (var y = 0; y < bmp.Height; y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (c.A < 8)
                    continue;

                var max = Math.Max(c.R, Math.Max(c.G, c.B));
                var min = Math.Min(c.R, Math.Min(c.G, c.B));
                var sat = max == 0 ? 0f : (max - min) / (float)max;
                if (sat >= SaturationCutoff)
                    continue; // keep radar / colored overlays

                var lum = (c.R + c.G + c.B) / 3f;
                Sd.Color mapped;
                // Match AppTheme.DarkPageBackground (soft charcoal, not pure black).
                if (lum >= 200)
                    mapped = Sd.Color.FromArgb(c.A, 32, 32, 32);
                else if (lum >= 140)
                    mapped = Sd.Color.FromArgb(c.A, 40, 40, 40);
                else if (lum <= 40)
                    mapped = Sd.Color.FromArgb(c.A, 230, 230, 230);      // black text → light
                else if (lum <= 100)
                    mapped = Sd.Color.FromArgb(c.A, 180, 180, 180);      // dark gray lines → mid light
                else
                    mapped = Sd.Color.FromArgb(c.A, 60, 60, 60);         // mid gray → dark gray

                bmp.SetPixel(x, y, mapped);
            }
        }

        using var output = new MemoryStream();
        bmp.Save(output, ImageFormat.Png);
        return output.ToArray();
    }
}
