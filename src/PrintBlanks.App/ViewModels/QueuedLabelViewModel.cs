using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintBlanks.Core;

namespace PrintBlanks.App;

/// <summary>A label queued to print: its fields, and a live Labelary preview.</summary>
public sealed class QueuedLabelViewModel : ViewModelBase
{
    private const string SampleCode = "M4K";

    public string Name { get; }
    public DesignedLabel Label { get; }
    /// <summary>The raw DesignedLabelBag JSON from Rock, kept so the label can be persisted and restored.</summary>
    public string Content { get; }
    public ObservableCollection<FieldStateViewModel> Fields { get; }
    public int Dpi { get; set; } = 203;

    // Step-2 preview: field config applied, with a fixed placeholder code (the real code
    // format isn't chosen until step 3, so step 2 shows "M4K" like the step-1 design preview).
    private ImageSource? _preview;
    public ImageSource? Preview { get => _preview; private set => Set(ref _preview, value); }

    // Step-4 preview: same field config, but with a sample of the actual configured code.
    private ImageSource? _configuredPreview;
    public ImageSource? ConfiguredPreview { get => _configuredPreview; private set => Set(ref _configuredPreview, value); }

    // The label as designed — every field shown — for the step-1 thumbnails and preview.
    private ImageSource? _fullPreview;
    public ImageSource? FullPreview { get => _fullPreview; private set => Set(ref _fullPreview, value); }

    // Empty unless a render fails (shown under the preview); keeps a failed preview from looking blank.
    private string _previewStatus = "";
    public string PreviewStatus { get => _previewStatus; private set => Set(ref _previewStatus, value); }

    public QueuedLabelViewModel(string name, string content, DesignedLabel label, IEnumerable<FieldState> states, Action onFieldChanged)
    {
        Name = name;
        Content = content;
        Label = label;
        // Re-raise Meta on this label whenever one of its fields changes, then bubble up.
        Fields = new ObservableCollection<FieldStateViewModel>(
            states.Select(s => new FieldStateViewModel(s, () => { OnPropertyChanged(nameof(Meta)); onFieldChanged(); })));
        FieldStates = Fields.Select(f => f.Model).ToList();   // the field set is fixed after construction
    }

    public IReadOnlyList<FieldState> FieldStates { get; }

    /// <summary>Row summary shown in the step-1 queue, e.g. "8 fields · 2 coded · 2 static".</summary>
    public string Meta
    {
        get
        {
            int coded = 0, stat = 0;
            foreach (var f in Fields)
            {
                if (!f.IsConfigurable) continue;
                if (f.SelectedBehavior == FieldBehavior.SecurityCode) coded++;
                else if (f.SelectedBehavior == FieldBehavior.StaticText) stat++;
            }
            return $"{Fields.Count} field{(Fields.Count == 1 ? "" : "s")} · {coded} coded · {stat} static";
        }
    }

    private int _previewSeq;

    /// <summary>Step-2 preview: the field config with the "M4K" placeholder code.</summary>
    public async Task RefreshPreviewAsync()
    {
        var seq = ++_previewSeq;   // only the most recent request may apply its result
        try
        {
            PreviewStatus = "Rendering preview…";
            var png = await RenderConfiguredAsync(SampleCode);
            if (seq != _previewSeq) return;   // a newer refresh superseded this one
            Preview = ToImageSource(png);
            PreviewStatus = "";
        }
        catch (Exception ex)
        {
            if (seq != _previewSeq) return;
            Preview = null;
            PreviewStatus = "Preview unavailable: " + ex.Message;
        }
    }

    private int _configSeq;

    /// <summary>
    /// Step-4 preview: the same field config, but with <paramref name="code"/> — a sample from
    /// the same generator the print job uses — so it reflects the configured code format
    /// (sequential/random, length, character classes).
    /// </summary>
    public async Task RefreshConfiguredPreviewAsync(string code)
    {
        var seq = ++_configSeq;
        try
        {
            PreviewStatus = "Rendering preview…";
            var png = await RenderConfiguredAsync(code);
            if (seq != _configSeq) return;
            ConfiguredPreview = ToImageSource(png);
            PreviewStatus = "";
        }
        catch (Exception ex)
        {
            if (seq != _configSeq) return;
            ConfiguredPreview = null;
            PreviewStatus = "Preview unavailable: " + ex.Message;
        }
    }

    // Render the label with the operator's field configuration, substituting the given code
    // into any security-code fields, and return the Labelary PNG.
    private async Task<byte[]> RenderConfiguredAsync(string code)
    {
        var zpl = new ZplRenderer(Dpi).Render(Label, new FieldValueProvider(FieldStates, code));
        return await Labelary.RenderAsync(zpl, Label.Width, Label.Height);
    }

    private int _fullSeq;

    /// <summary>Render the full designed label (nothing hidden/conditional) for step 1.</summary>
    public async Task RefreshFullPreviewAsync()
    {
        var seq = ++_fullSeq;
        try
        {
            var zpl = new ZplRenderer(Dpi).Render(Label, new DesignValueProvider(SampleCode));
            var png = await Labelary.RenderAsync(zpl, Label.Width, Label.Height);
            if (seq != _fullSeq) return;
            FullPreview = ToImageSource(png);
        }
        catch
        {
            if (seq == _fullSeq) FullPreview = null;
        }
    }

    private static ImageSource ToImageSource(byte[] png)
    {
        var bmp = new BitmapImage();
        using var ms = new MemoryStream(png);
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
}
