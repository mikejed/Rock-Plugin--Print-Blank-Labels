namespace PrintBlanks.Core;

/// <summary>What the operator chooses for a field's content on a blank label.</summary>
public enum FieldBehavior { Hide, SecurityCode, StaticText, NotSupported, Show }

/// <summary>Per-field operator configuration, bound to the UI field cards.</summary>
public sealed class FieldState
{
    public required string Key { get; init; }           // the field's Guid
    public LabelFieldType Type { get; init; }
    public bool IsConfigurable { get; init; }           // false => selector shows "Not supported"
    public FieldBehavior Behavior { get; set; }
    public string StaticText { get; set; } = "";
    public string DisplayLabel { get; init; } = "";     // what the card shows as the field's identity
    public string Note { get; init; } = "";             // secondary line; when empty the card shows the field type
    public IReadOnlyList<FieldBehavior> Options { get; init; } = DefaultOptions;  // choices in the behavior selector

    public static readonly FieldBehavior[] DefaultOptions =
        { FieldBehavior.Hide, FieldBehavior.SecurityCode, FieldBehavior.StaticText };
    public static readonly FieldBehavior[] ShowHideOptions =
        { FieldBehavior.Hide, FieldBehavior.Show };
}

/// <summary>Known Rock security-code data-source GUIDs (person / family / attendance).</summary>
public static class SecurityCodeSources
{
    public static readonly IReadOnlySet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "42961db8-eee8-401c-b8df-f13a20cac31b",
        "c62d2d38-4c0e-490d-81d9-4b2ac88d25ad",
        "b66a29e1-d84c-4c4e-9c39-e22cf4cc9b9c",
    };
}

public static class FieldStateFactory
{
    /// <summary>Builds the default per-field states shown in the configuration panel.</summary>
    public static List<FieldState> ForLabel(DesignedLabel label)
    {
        var list = new List<FieldState>();
        foreach (var f in label.Fields)
        {
            var cv = f.ConfigurationValues;
            switch (f.Type)
            {
                case LabelFieldType.Text:
                {
                    var src = cv.Str("sourceKey") ?? "";
                    FieldBehavior behavior;
                    string display;
                    string staticText = "";

                    if (SecurityCodeSources.Keys.Contains(src))
                    {
                        behavior = FieldBehavior.SecurityCode;
                        display = "Security Code";
                    }
                    else if (src.Length == 0)
                    {
                        if (cv.Bool("isDynamicText")) { behavior = FieldBehavior.Hide; display = "Dynamic text"; }
                        else { behavior = FieldBehavior.StaticText; staticText = cv.Str("staticText") ?? ""; display = "Static text"; }
                    }
                    else
                    {
                        behavior = FieldBehavior.Hide;                   // data-bound: blank by default on blanks
                        display = cv.Str("placeholderText") ?? src;
                    }

                    list.Add(new FieldState { Key = f.Guid ?? "", Type = f.Type, IsConfigurable = true, Behavior = behavior, StaticText = staticText, DisplayLabel = display, Note = f.IsConditional ? "Text · conditional" : "" });
                    break;
                }
                case LabelFieldType.Barcode:
                    list.Add(new FieldState { Key = f.Guid ?? "", Type = f.Type, IsConfigurable = true, Behavior = FieldBehavior.SecurityCode, DisplayLabel = "Barcode", Note = f.IsConditional ? "Barcode · conditional" : "" });
                    break;
                case LabelFieldType.Icon:
                {
                    var raw = cv.Str("icon");
                    var iconName = LabelIcons.NormalizeName(raw);
                    var display = iconName.Length > 0 ? iconName : "Icon";

                    if (!LabelIcons.TryGetGlyph(raw, out _))
                    {
                        // The glyph isn't in the embedded Solid font, so it can't be printed;
                        // still name it so the operator knows which icon the core label used.
                        var miss = iconName.Length > 0 ? $"Icon “{iconName}” not available" : "Icon not available";
                        list.Add(new FieldState { Key = f.Guid ?? "", Type = f.Type, IsConfigurable = false, Behavior = FieldBehavior.NotSupported, DisplayLabel = display, Note = miss });
                        break;
                    }

                    // A blank label has no attendee, so a conditional icon's condition can't be
                    // evaluated — default it off and let the operator force it on. A fixed icon
                    // (unconditional) is decoration like a logo, so default it on.
                    list.Add(new FieldState
                    {
                        Key = f.Guid ?? "", Type = f.Type, IsConfigurable = true,
                        Behavior = f.IsConditional ? FieldBehavior.Hide : FieldBehavior.Show,
                        DisplayLabel = display,
                        Note = f.IsConditional ? "Icon · conditional" : "Icon",
                        Options = FieldState.ShowHideOptions
                    });
                    break;
                }
                case LabelFieldType.Image:
                {
                    // A static image (e.g. a church logo) carries its own base64 bytes, which we
                    // send straight through as a ^GFA graphic — so it IS printable on a blank.
                    if (string.IsNullOrWhiteSpace(cv.Str("imageData")))
                    {
                        list.Add(new FieldState { Key = f.Guid ?? "", Type = f.Type, IsConfigurable = false, Behavior = FieldBehavior.NotSupported, DisplayLabel = "Image", Note = "Image has no data" });
                        break;
                    }
                    // Default it on (logos belong on every label). A conditional image can't be
                    // evaluated without an attendee, so default that off and let the operator force it.
                    list.Add(new FieldState
                    {
                        Key = f.Guid ?? "", Type = f.Type, IsConfigurable = true,
                        Behavior = f.IsConditional ? FieldBehavior.Hide : FieldBehavior.Show,
                        DisplayLabel = "Image",
                        Note = f.IsConditional ? "Image · conditional" : "Image",
                        Options = FieldState.ShowHideOptions
                    });
                    break;
                }
                case LabelFieldType.AttendeePhoto:
                    list.Add(new FieldState { Key = f.Guid ?? "", Type = f.Type, IsConfigurable = false, Behavior = FieldBehavior.NotSupported, DisplayLabel = "Attendee photo" });
                    break;
                // Line / Rectangle / Ellipse are decoration and not listed.
            }
        }
        return list;
    }
}
