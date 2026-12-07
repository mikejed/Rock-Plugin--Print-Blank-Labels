using System.Text;

namespace PrintBlanks.Core;

/// <summary>
/// Reproduces the ZPL emission of Rock's internal ZplLabelRenderer for Text, Line,
/// Rectangle, Ellipse, Image, Font Awesome icons, and Code128/QR barcodes. On a blank
/// label the operator's per-field choice decides what each field prints; conditional
/// decoration is hidden (no attendee to evaluate against). Attendee photos are not
/// implemented and are reported as skipped.
/// </summary>
public sealed class ZplRenderer
{
    private readonly int _dpi;
    public ZplRenderer(int dpi = 203) => _dpi = dpi;

    public List<string> SkippedFieldTypes { get; } = new();

    public string Render(DesignedLabel label, IFieldValueProvider values)
    {
        var sb = new StringBuilder();
        sb.Append($"^XA^CI28^PW{(int)(_dpi * label.Width)}^LL{(int)(_dpi * label.Height)}\n");

        foreach (var f in label.Fields)
        {
            switch (f.Type)
            {
                // Text, Barcode and Icon carry an explicit operator choice, so the value
                // provider decides — even when the field is conditional (a blank has no
                // attendee, so Static Text / Security Code / Show must still print).
                case LabelFieldType.Icon:
                    if (values.IsVisible(f)) WriteIcon(sb, f);
                    break;
                case LabelFieldType.Text:
                    if (values.IsVisible(f)) WriteText(sb, f, values.ValueFor(f));
                    break;
                case LabelFieldType.Barcode:
                    if (values.IsVisible(f)) WriteBarcode(sb, f, values.ValueFor(f));
                    break;

                // Plain decoration has no operator control: shown unless conditional
                // (the provider decides — the design preview shows conditional graphics too).
                default:
                    if (!values.IsVisible(f)) break;        // conditional decoration: hidden on blanks
                    switch (f.Type)
                    {
                        case LabelFieldType.Rectangle: WriteRectangle(sb, f); break;
                        case LabelFieldType.Ellipse: WriteEllipse(sb, f); break;
                        case LabelFieldType.Line: WriteLine(sb, f); break;
                        case LabelFieldType.Image: WriteImage(sb, f); break;
                        default: SkippedFieldTypes.Add(f.Type.ToString()); break;   // AttendeePhoto
                    }
                    break;
            }
        }

        sb.Append("^XZ\n");
        return sb.ToString();
    }

    private int ToDots(double inches) => (int)Math.Floor(inches * _dpi);

    private int FontDotSize(double points)
    {
        if (points < 1) points = 12;
        return (int)Math.Floor(points / 72.0 * _dpi);      // 72pt = 1 inch
    }

    private static double FontSizePoints(int textLength, double baseSize, Dictionary<int, double>? adaptive)
    {
        if (adaptive is not null)
        {
            var match = adaptive.Where(a => textLength >= a.Key).OrderByDescending(a => a.Key)
                                 .Select(a => (double?)a.Value).FirstOrDefault();
            if (match is > 0) return match.Value;
        }
        return baseSize;
    }

    private void WriteText(StringBuilder sb, LabelField f, string text)
    {
        var cfg = f.ConfigurationValues;

        var maxLength = cfg.Int("maxLength");
        if (maxLength > 0 && text.Length > maxLength) text = text[..maxLength];

        var points = FontSizePoints(text.Length, cfg.Dbl("fontSize", 12), cfg.AdaptiveFontSize("adaptiveFontSize"));
        var fontSize = FontDotSize(points);
        var hFont = fontSize;

        double left = f.Left, top = f.Top;
        var lineCount = Math.Max(1, (int)Math.Round(ToDots(f.Height) / (double)fontSize));
        var rotation = "N";

        switch ((int)f.RotationAngle)
        {
            case 270: top = Math.Max(0, top - f.Width); rotation = "B"; break;
            case 180: left = Math.Max(0, left - f.Width); top = Math.Max(0, top - lineCount * fontSize / (double)_dpi); rotation = "I"; break;
            case 90: left = Math.Max(0, left - lineCount * fontSize / (double)_dpi); rotation = "R"; break;
        }

        sb.Append($"^FO{ToDots(left)},{ToDots(top)}");
        if (cfg.Bool("isColorInverted")) sb.Append("^FR");

        var alignment = cfg.EnumInt("horizontalAlignment", HorizontalTextAlignment.Left) switch
        {
            HorizontalTextAlignment.Center => "C",
            HorizontalTextAlignment.Right => "R",
            _ => "L"
        };
        if (alignment == "C") text += "\\&";

        if (cfg.Bool("isBold")) hFont = (int)Math.Floor(fontSize * 1.15);
        else if (cfg.Bool("isCondensed")) hFont = (int)Math.Floor(fontSize * 0.8);

        sb.Append($"^FB{ToDots(f.Width)},{lineCount},0,{alignment}^A0{rotation},{hFont},{fontSize}^FD{text}^FS\n");
    }

    private void WriteRectangle(StringBuilder sb, LabelField f)
    {
        var cfg = f.ConfigurationValues;
        sb.Append($"^FO{ToDots(f.Left)},{ToDots(f.Top)}");
        sb.Append($"^GB{ToDots(f.Width)},{ToDots(f.Height)}");
        sb.Append(cfg.Bool("isFilled")
            ? $",{ToDots(Math.Min(f.Width, f.Height))}"
            : $",{cfg.Int("borderThickness")}");
        sb.Append(cfg.Bool("isBlack") ? ",B" : ",W");
        var corner = cfg.Int("cornerRadius", -1);
        if (corner >= 0) sb.Append($",{corner}");
        sb.Append("^FS\n");
    }

    private void WriteEllipse(StringBuilder sb, LabelField f)
    {
        var cfg = f.ConfigurationValues;
        sb.Append($"^FO{ToDots(f.Left)},{ToDots(f.Top)}");
        sb.Append($"^GE{ToDots(f.Width)},{ToDots(f.Height)}");
        sb.Append(cfg.Bool("isFilled") ? $",{ToDots(f.Height)}" : $",{cfg.Int("borderThickness")}");
        sb.Append(cfg.Bool("isBlack") ? ",B" : ",W");
        sb.Append("^FS\n");
    }

    private void WriteLine(StringBuilder sb, LabelField f)
    {
        var cfg = f.ConfigurationValues;
        var color = cfg.Bool("isBlack") ? "B" : "W";
        var thickness = cfg.Int("thickness", 1);

        if (f.Width == 0 || f.Height == 0)
        {
            sb.Append($"^FO{ToDots(f.Left)},{ToDots(f.Top)}");
            sb.Append(f.Width == 0
                ? $"^GB{thickness},{ToDots(f.Height)},{thickness},{color}"
                : $"^GB{ToDots(f.Width)},{thickness},{thickness},{color}");
            sb.Append("^FS\n");
            return;
        }

        sb.Append($"^FO{ToDots(f.Left)},{ToDots(f.Top)}");
        sb.Append($"^GD{ToDots(Math.Abs(f.Width))},{ToDots(Math.Abs(f.Height))},{thickness},{color},L");
        sb.Append("^FS\n");
    }

    private void WriteImage(StringBuilder sb, LabelField f)
    {
        var cfg = f.ConfigurationValues;
        var b64 = cfg.Str("imageData");
        if (string.IsNullOrWhiteSpace(b64)) { SkippedFieldTypes.Add("Image(no data)"); return; }

        byte[] bytes;
        try { bytes = Convert.FromBase64String(b64); }
        catch { SkippedFieldTypes.Add("Image(bad base64)"); return; }

        var width = ToDots(f.Width);
        var height = ToDots(f.Height);
        if (width <= 0 || height <= 0) { SkippedFieldTypes.Add("Image(zero size)"); return; }

        byte[] grf; int bytesPerRow;
        try { (grf, bytesPerRow) = ImageRaster.ToGrf(bytes, width, height, (float)cfg.Dbl("brightness", 1)); }
        catch { SkippedFieldTypes.Add("Image(decode failed)"); return; }

        sb.Append($"^FO{ToDots(f.Left)},{ToDots(f.Top)}");
        if (cfg.Bool("isColorInverted")) sb.Append("^FR");
        sb.Append($"^GFA,{grf.Length},{grf.Length},{bytesPerRow},");
        sb.Append(ImageRaster.ToHex(grf));
        sb.Append("^FS\n");
    }

    // Icon: a fixed Font Awesome Solid glyph, rasterized to a 1-bit ^GFA graphic.
    private void WriteIcon(StringBuilder sb, LabelField f)
    {
        var name = f.ConfigurationValues.Str("icon");
        if (!LabelIcons.TryGetGlyph(name, out var glyph)) { SkippedFieldTypes.Add($"Icon({name})"); return; }

        var width = ToDots(f.Width);
        var height = ToDots(f.Height);
        if (width <= 0 || height <= 0) { SkippedFieldTypes.Add("Icon(zero size)"); return; }

        byte[] grf; int bytesPerRow;
        try { (grf, bytesPerRow) = IconRaster.ToGrf(glyph, width, height); }
        catch { SkippedFieldTypes.Add("Icon(render failed)"); return; }

        sb.Append($"^FO{ToDots(f.Left)},{ToDots(f.Top)}");
        if (f.ConfigurationValues.Bool("isColorInverted")) sb.Append("^FR");
        sb.Append($"^GFA,{grf.Length},{grf.Length},{bytesPerRow},");
        sb.Append(ImageRaster.ToHex(grf));
        sb.Append("^FS\n");
    }

    private void WriteBarcode(StringBuilder sb, LabelField f, string content)
    {
        if (string.IsNullOrEmpty(content)) return;
        var fmt = f.ConfigurationValues.EnumInt("format", BarcodeFormat.QRCode);
        sb.Append($"^FO{ToDots(f.Left)},{ToDots(f.Top)}");
        if (fmt == BarcodeFormat.Code128)
        {
            // Native Code128 — the printer draws it.
            sb.Append($"^BY3^BCN,{ToDots(f.Height)},N^FD{content}^FS\n");
        }
        else
        {
            // Native QR (^BQ) — model 2, Q error correction, automatic input mode.
            // Magnification (dots per module) chosen to roughly fill the field.
            var mag = Math.Max(2, Math.Min(10, ToDots(Math.Min(f.Width, f.Height)) / 25));
            sb.Append($"^BQN,2,{mag}^FDQA,{content}^FS\n");
        }
    }
}
