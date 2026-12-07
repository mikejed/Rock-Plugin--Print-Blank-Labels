using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using PrintBlanks.Core;

namespace PrintBlanks.App;

/// <summary>A field's remembered behavior within a saved label.</summary>
public sealed class SavedField
{
    public string Key { get; set; } = "";
    public FieldBehavior Behavior { get; set; }
    public string StaticText { get; set; } = "";
}

/// <summary>A label from the last session: its name, raw DesignedLabelBag JSON, and per-field config.</summary>
public sealed class SavedLabel
{
    public string Name { get; set; } = "";
    public string Content { get; set; } = "";
    public List<SavedField> Fields { get; set; } = new();
}

/// <summary>Remembered settings (spec §11), stored as JSON under %AppData%\PrintNextGenBlanks.</summary>
public sealed class Settings
{
    public string ServerAddress { get; set; } = "rockrmsdemo.com";
    public string Username { get; set; } = "";
    public bool SequentialCode { get; set; }
    public string CodePrefix { get; set; } = "M";
    public long SequentialStart { get; set; } = 1;

    // Random-mode character-class counts (mirrors Rock's core config).
    public int CodeAlphaNumericCount { get; set; } = 2;
    public int CodeAlphaCount { get; set; }
    public int CodeNumericCount { get; set; }

    // Sequential-mode: number of digits to pad to.
    public int CodeLength { get; set; } = 4;
    public bool SharePrinter { get; set; }
    public string NetworkAddress { get; set; } = "192.168.0.20";
    public string SharePath { get; set; } = @"\\localhost\zpl";
    public int Sets { get; set; } = 10;

    /// <summary>The most recently loaded set of labels and their field configuration.</summary>
    public List<SavedLabel> RecentLabels { get; set; } = new();

    // Own per-user folder, independent of any older PrintBlanks build sharing the machine.
    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintNextGenBlanks");
    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { /* fall through to defaults */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* best effort */ }
    }
}
