namespace PrintBlanks.Core;

/// <summary>Supplies the value for a Text/Barcode field, replacing Rock's attendee-data resolution.</summary>
public interface IFieldValueProvider
{
    string ValueFor(LabelField field);

    /// <summary>Whether a graphic field (e.g. an icon) should be drawn on the blank.</summary>
    bool IsVisible(LabelField field);
}

public sealed class FieldValueProvider : IFieldValueProvider
{
    private readonly Dictionary<string, FieldState> _states;
    private readonly string _code;

    public FieldValueProvider(IEnumerable<FieldState> states, string code)
    {
        _states = states.Where(s => s.Key.Length > 0)
                        .ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
        _code = code;
    }

    public string ValueFor(LabelField field)
    {
        if (field.Type is not (LabelFieldType.Text or LabelFieldType.Barcode)) return "";
        if (field.Guid is null || !_states.TryGetValue(field.Guid, out var st)) return "";
        return st.Behavior switch
        {
            FieldBehavior.SecurityCode => _code,
            FieldBehavior.StaticText => st.StaticText,
            _ => ""
        };
    }

    public bool IsVisible(LabelField field)
    {
        // The operator's choice wins when we have a state for the field. A blank has no
        // attendee, so even a *conditional* field prints whatever they set (Static Text,
        // Security Code, or Show); Hide / Not supported draw nothing.
        if (field.Guid is not null && _states.TryGetValue(field.Guid, out var st))
            return st.Behavior is not (FieldBehavior.Hide or FieldBehavior.NotSupported);

        // No state (plain decoration, or unknown): show unconditional, hide conditional.
        return !field.IsConditional;
    }
}

/// <summary>
/// Renders the label exactly as it was designed — every field shown (nothing hidden,
/// nothing dropped for being conditional), with sample/placeholder content. Used for the
/// step-1 preview so the operator sees the full label before configuring it.
/// </summary>
public sealed class DesignValueProvider : IFieldValueProvider
{
    private readonly string _code;
    public DesignValueProvider(string code) => _code = code;

    public bool IsVisible(LabelField field) => true;   // show everything

    public string ValueFor(LabelField field)
    {
        if (field.Type == LabelFieldType.Barcode) return _code;
        if (field.Type != LabelFieldType.Text) return "";

        var cv = field.ConfigurationValues;
        var src = cv.Str("sourceKey") ?? "";

        // Security code: show a sample code.
        if (SecurityCodeSources.Keys.Contains(src)) return _code;

        // Data-bound field: a blank has no attendee data, so show the field's name
        // (its designer placeholder, e.g. "Nick Name" / "Location Name" / "Wed").
        // Rock fills these fields' staticText with a generic "Text", so we skip that.
        if (src.Length > 0)
        {
            var ph = cv.Str("placeholderText");
            return !string.IsNullOrWhiteSpace(ph) ? ph : src;
        }

        // Genuinely static (or dynamic) text: show its actual content.
        var staticText = cv.Str("staticText");
        if (!string.IsNullOrEmpty(staticText)) return staticText;
        return cv.Str("placeholderText") ?? "";
    }
}
