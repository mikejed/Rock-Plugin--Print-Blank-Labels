using System.Reflection;
using System.Text.Json;
using SkiaSharp;

namespace PrintBlanks.Core;

/// <summary>
/// Maps a Rock label-icon name to its Font Awesome glyph. The map is generated from
/// Font Awesome 6.5.1's <c>_variables.scss</c> and filtered to the glyphs that actually
/// exist in the embedded <c>fa-solid-900.ttf</c>, so every entry is renderable (see
/// <c>Assets/fa-solid-icons.json</c>).
///
/// Rock only emits icons from its own <c>CheckIn/v2/Labels/LabelIcon.cs</c>
/// <c>CreateStandardIcons()</c> list, all of which are Solid. Because the full Solid set is
/// mapped here, any icon Rock adds to that list resolves automatically with no code change.
/// A name not in the map (e.g. a future Regular/Brands icon, whose glyph is absent from the
/// Solid font) returns false and is skipped gracefully by the renderer. To extend beyond
/// Solid, embed that font family and regenerate against it.
/// </summary>
public static class LabelIcons
{
    private static readonly Dictionary<string, char> Glyphs = LoadGlyphs();

    private static Dictionary<string, char> LoadGlyphs()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("fa-solid-icons.json")
            ?? throw new InvalidOperationException("Embedded fa-solid-icons.json not found.");
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException("fa-solid-icons.json is empty or invalid.");
        var glyphs = new Dictionary<string, char>(map.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, hex) in map)
            glyphs[name] = (char)Convert.ToInt32(hex, 16);
        return glyphs;
    }

    /// <summary>
    /// The bare Font Awesome icon token, stripped of style prefixes — e.g. "fa-solid fa-star",
    /// "fas fa-star" and "fa-star" all normalize to "star". Empty/whitespace input returns "".
    /// </summary>
    public static string NormalizeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var tokens = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var token = tokens.LastOrDefault(t => t.StartsWith("fa-", StringComparison.OrdinalIgnoreCase)) ?? tokens[^1];
        return token.StartsWith("fa-", StringComparison.OrdinalIgnoreCase) ? token[3..] : token;
    }

    public static bool TryGetGlyph(string? name, out char glyph)
    {
        glyph = '\0';
        var key = NormalizeName(name);
        return key.Length > 0 && Glyphs.TryGetValue(key, out glyph);
    }
}

/// <summary>
/// Renders a Font Awesome Solid glyph to a 1-bit GRF bitmap that fits the field, so icons
/// go into the ZPL as a compact ^GFA graphic (reusing the image pipeline). The font is
/// embedded in this assembly. SkiaSharp is being used so this runs cross-platform.
/// </summary>
public static class IconRaster
{
    private static readonly SKTypeface Typeface = LoadFont();

    private static SKTypeface LoadFont()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("fa-solid-900.ttf")
            ?? throw new InvalidOperationException("Embedded font fa-solid-900.ttf not found.");
        return SKTypeface.FromStream(stream)
            ?? throw new InvalidOperationException("Could not load embedded font fa-solid-900.ttf.");
    }

    public static (byte[] Grf, int BytesPerRow) ToGrf(char glyph, int width, int height)
    {
        using var canvas = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(canvas))
        {
            c.Clear(SKColors.White);

            // Outline the glyph at em-size = height, then fit-and-center it like the GDI+ version.
            using var textPaint = new SKPaint
            {
                Typeface = Typeface,
                TextSize = height,
                TextEncoding = SKTextEncoding.Utf16,
                IsAntialias = true
            };
            using var path = textPaint.GetTextPath(glyph.ToString(), 0, 0);

            var b = path.Bounds;
            if (b.Width > 0 && b.Height > 0)
            {
                var scale = Math.Min(width / b.Width, height / b.Height) * 0.9f;
                // Shift the glyph's bounds origin to 0, scale, then center in the field.
                // Composed into one affine: x' = scale*x + (tx - scale*b.Left), same for y.
                var tx = (width - b.Width * scale) / 2f;
                var ty = (height - b.Height * scale) / 2f;
                var m = SKMatrix.CreateScaleTranslation(scale, scale, tx - scale * b.Left, ty - scale * b.Top);
                path.Transform(m);

                using var fill = new SKPaint { IsAntialias = true, Color = SKColors.Black, Style = SKPaintStyle.Fill };
                c.DrawPath(path, fill);
            }
        }
        return ImageRaster.PackGrf(canvas);
    }
}
