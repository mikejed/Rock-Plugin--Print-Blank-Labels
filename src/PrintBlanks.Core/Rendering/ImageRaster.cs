using System.Text;
using SkiaSharp;

namespace PrintBlanks.Core;

/// <summary>
/// Converts a bitmap into a ZPL ^GFA graphic, mirroring Rock's ZplImageHelper: 1 bit per
/// dot (MSB-first, rows padded to whole bytes), dark pixels set. Used for both embedded
/// images (logos) and rasterized icon glyphs. The renderer emits uncompressed ASCII-hex ^GFA.
///
/// Rasterization uses SkiaSharp (cross-platform). The 1-bit threshold absorbs the sub-pixel
/// anti-aliasing differences between GDI+ and Skia, so the printed result is unchanged at
/// 203/300 dpi.
/// </summary>
public static class ImageRaster
{
    /// <summary>Decode image bytes, fit-and-center on a white canvas of the field size, then pack to GRF.</summary>
    public static (byte[] Grf, int BytesPerRow) ToGrf(byte[] imageBytes, int width, int height, float brightness)
    {
        using var src = SKBitmap.Decode(imageBytes)
            ?? throw new InvalidOperationException("Could not decode image bytes.");
        using var canvas = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(canvas))
        {
            c.Clear(SKColors.White);
            var scale = Math.Min((double)width / src.Width, (double)height / src.Height);
            var dw = Math.Max(1, (int)Math.Round(src.Width * scale));
            var dh = Math.Max(1, (int)Math.Round(src.Height * scale));
            var dest = SKRect.Create((width - dw) / 2f, (height - dh) / 2f, dw, dh);
            using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
            c.DrawBitmap(src, dest, paint);
        }
        return PackGrf(canvas, brightness);
    }

    /// <summary>Pack a canvas to a 1-bit GRF: dark, opaque pixels become set bits.</summary>
    public static (byte[] Grf, int BytesPerRow) PackGrf(SKBitmap canvas, float brightness = 1f)
    {
        int width = canvas.Width, height = canvas.Height;
        var bytesPerRow = (width + 7) / 8;
        var grf = new byte[bytesPerRow * height];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = canvas.GetPixel(x, y);
                var lum = (0.299 * p.Red + 0.587 * p.Green + 0.114 * p.Blue) / 255.0 * brightness;
                if (p.Alpha >= 128 && lum < 0.5)
                    grf[y * bytesPerRow + (x >> 3)] |= (byte)(1 << (7 - (x & 7)));
            }
        }
        return (grf, bytesPerRow);
    }

    public static string ToHex(byte[] data)
    {
        var sb = new StringBuilder(data.Length * 2);
        foreach (var b in data) sb.Append(b.ToString("X2"));
        return sb.ToString();
    }
}
