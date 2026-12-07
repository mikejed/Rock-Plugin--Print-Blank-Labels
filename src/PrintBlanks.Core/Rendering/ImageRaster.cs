using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using System.Text;

namespace PrintBlanks.Core;

/// <summary>
/// Converts a bitmap into a ZPL ^GFA graphic, mirroring Rock's ZplImageHelper: 1 bit per
/// dot (MSB-first, rows padded to whole bytes), dark pixels set. Used for both embedded
/// images (logos) and rasterized icon glyphs. The renderer emits uncompressed ASCII-hex ^GFA.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ImageRaster
{
    /// <summary>Decode image bytes, fit-and-center on a white canvas of the field size, then pack to GRF.</summary>
    public static (byte[] Grf, int BytesPerRow) ToGrf(byte[] imageBytes, int width, int height, float brightness)
    {
        using var ms = new MemoryStream(imageBytes);
        using var src = (Bitmap)Image.FromStream(ms);
        using var canvas = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var scale = Math.Min((double)width / src.Width, (double)height / src.Height);
            var dw = Math.Max(1, (int)Math.Round(src.Width * scale));
            var dh = Math.Max(1, (int)Math.Round(src.Height * scale));
            g.DrawImage(src, (width - dw) / 2, (height - dh) / 2, dw, dh);
        }
        return PackGrf(canvas, brightness);
    }

    /// <summary>Pack an ARGB canvas to a 1-bit GRF: dark, opaque pixels become set bits.</summary>
    public static (byte[] Grf, int BytesPerRow) PackGrf(Bitmap canvas, float brightness = 1f)
    {
        int width = canvas.Width, height = canvas.Height;
        var bytesPerRow = (width + 7) / 8;
        var grf = new byte[bytesPerRow * height];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = canvas.GetPixel(x, y);
                var lum = (0.299 * p.R + 0.587 * p.G + 0.114 * p.B) / 255.0 * brightness;
                if (p.A >= 128 && lum < 0.5)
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
