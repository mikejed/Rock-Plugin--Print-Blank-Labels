using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrintBlanks.Core;

public enum LabelFieldType
{
    Text = 0, Line = 1, Rectangle = 2, Ellipse = 3,
    Icon = 4, Image = 5, AttendeePhoto = 6, Barcode = 7
}

public enum HorizontalTextAlignment { Left = 0, Center = 1, Right = 2 }
public enum BarcodeFormat { QRCode = 0, Code128 = 1 }
public enum LabelFormat { Designed = 0, Zpl = 1 }
public enum LabelType { Family = 0, Person = 1, Attendance = 2, Checkout = 3, PersonLocation = 4 }

/// <summary>Mirrors Rock's DesignedLabelBag (the JSON stored in CheckInLabel.Content).</summary>
public sealed class DesignedLabel
{
    public double Width { get; set; }
    public double Height { get; set; }
    public List<LabelField> Fields { get; set; } = new();

    public static DesignedLabel Parse(string contentJson)
        => JsonSerializer.Deserialize<DesignedLabel>(contentJson, JsonOpts)
           ?? throw new InvalidOperationException("Could not parse label Content.");

    public static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
}

public sealed class LabelField
{
    public string? Guid { get; set; }
    public int FieldType { get; set; }

    // Present-and-null = unconditional; a non-null object = conditional on attendee data.
    public JsonElement ConditionalVisibility { get; set; }

    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double RotationAngle { get; set; }

    public Dictionary<string, string?> ConfigurationValues { get; set; } = new();

    [JsonIgnore] public LabelFieldType Type => (LabelFieldType)FieldType;

    [JsonIgnore]
    public bool IsConditional =>
        ConditionalVisibility.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
}

/// <summary>Typed reads over the ConfigurationValues string dictionary.</summary>
public static class ConfigExtensions
{
    public static string? Str(this Dictionary<string, string?> d, string key)
        => d.TryGetValue(key, out var v) ? v : null;

    public static bool Bool(this Dictionary<string, string?> d, string key)
        => string.Equals(d.Str(key), "true", StringComparison.OrdinalIgnoreCase);

    public static double Dbl(this Dictionary<string, string?> d, string key, double fallback)
        => double.TryParse(d.Str(key), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public static int Int(this Dictionary<string, string?> d, string key, int fallback = 0)
        => int.TryParse(d.Str(key), out var v) ? v : fallback;

    public static T EnumInt<T>(this Dictionary<string, string?> d, string key, T fallback) where T : struct, Enum
        => int.TryParse(d.Str(key), out var v) && Enum.IsDefined(typeof(T), v) ? (T)(object)v : fallback;

    // Rock's adaptive font spec: "10=32;14=24" => {len>=10:32, len>=14:24}.
    public static Dictionary<int, double>? AdaptiveFontSize(this Dictionary<string, string?> d, string key)
    {
        var raw = d.Str(key);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var map = new Dictionary<int, double>();
        foreach (var pair in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=');
            if (kv.Length == 2 && int.TryParse(kv[0], out var len)
                && double.TryParse(kv[1], System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var size))
            {
                map[len] = size;
            }
        }
        return map.Count > 0 ? map : null;
    }
}
