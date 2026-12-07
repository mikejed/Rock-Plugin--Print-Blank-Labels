using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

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
/// embedded in this assembly.
/// </summary>
[SupportedOSPlatform("windows")]
public static class IconRaster
{
    private static readonly PrivateFontCollection FontCollection = LoadFont();
    private static readonly FontFamily Family = FontCollection.Families[0];

    private static PrivateFontCollection LoadFont()
    {
        var pfc = new PrivateFontCollection();
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("fa-solid-900.ttf")
            ?? throw new InvalidOperationException("Embedded font fa-solid-900.ttf not found.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var ptr = Marshal.AllocCoTaskMem(bytes.Length);     // held for process lifetime
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        pfc.AddMemoryFont(ptr, bytes.Length);
        return pfc;
    }

    public static (byte[] Grf, int BytesPerRow) ToGrf(char glyph, int width, int height)
    {
        using var canvas = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var style = FontStyle.Regular;
            foreach (var s in new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic })
                if (Family.IsStyleAvailable(s)) { style = s; break; }

            using var path = new GraphicsPath();
            path.AddString(glyph.ToString(), Family, (int)style, height, PointF.Empty, StringFormat.GenericTypographic);

            var b = path.GetBounds();
            if (b.Width > 0 && b.Height > 0)
            {
                var scale = Math.Min(width / b.Width, height / b.Height) * 0.9f;
                var m = new Matrix();
                m.Translate((width - b.Width * scale) / 2f, (height - b.Height * scale) / 2f);
                m.Scale(scale, scale);
                m.Translate(-b.X, -b.Y);
                path.Transform(m);
                g.FillPath(Brushes.Black, path);
            }
        }
        return ImageRaster.PackGrf(canvas);
    }
}
