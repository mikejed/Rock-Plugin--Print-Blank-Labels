using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using PrintBlanks.Core;

namespace PrintBlanks.App;

public sealed class MainViewModel : ViewModelBase
{
    public const int StepCount = 4;

    private readonly Settings _settings;

    public MainViewModel()
    {
        _settings = Settings.Load();

        _isSequentialCode = _settings.SequentialCode;
        _prefix = _settings.CodePrefix;
        _length = _settings.CodeLength;
        _sequentialStart = _settings.SequentialStart < 1 ? 1 : _settings.SequentialStart;  // default/floor at 1
        _alphaNumericCount = _settings.CodeAlphaNumericCount;
        _alphaCount = _settings.CodeAlphaCount;
        _numericCount = _settings.CodeNumericCount;
        _useInstalledPrinter = _settings.UseInstalledPrinter;
        _networkAddress = _settings.NetworkAddress;
        _selectedPrinter = _settings.PrinterName;
        _sets = _settings.Sets;
        _serverAddress = _settings.ServerAddress;
        _username = _settings.Username;

        RemoveLabelCommand = new RelayCommand<object?>(p => RemoveLabel(p as QueuedLabelViewModel),
                                                       p => (p as QueuedLabelViewModel ?? SelectedLabel) is not null);
        RefreshPreviewCommand = new AsyncRelayCommand(RefreshPreviewAsync, () => SelectedLabel is not null);
        PrintCommand = new AsyncRelayCommand(PrintAsync, () => TotalLabels > 0 && HasPrinterTarget);
        LoadFromServerCommand = new RelayCommand(() => LoadFromServerRequested?.Invoke());
        RefreshPrintersCommand = new RelayCommand(LoadPrinters);

        NextCommand = new RelayCommand(Advance, () => CanAdvance);
        BackCommand = new RelayCommand(() => { if (CurrentStep > 1) CurrentStep--; }, () => CurrentStep > 1);
        GoToStepCommand = new RelayCommand<object?>(p => GoToStep(ToStep(p)), p => CanGoTo(ToStep(p)));

        Steps = new ObservableCollection<WizardStepViewModel>
        {
            new(1, "Choose labels",    "Pick check-in designs", GoToStepCommand),
            new(2, "Configure fields", "Set each field",        GoToStepCommand),
            new(3, "Code & printer",   "Set options",           GoToStepCommand),
            new(4, "Review & print",   "Make it happen",        GoToStepCommand),
        };
        RefreshSteps();
        _selectedStep = Steps[_currentStep - 1];
        RestoreLabels();
        LoadPrinters();
    }

    public int Dpi { get; } = 203;

    public ObservableCollection<QueuedLabelViewModel> QueuedLabels { get; } = new();

    private bool _suppressSelectionRefresh;   // true while bulk-loading, so the bulk pass owns rendering
    private QueuedLabelViewModel? _selectedLabel;
    public QueuedLabelViewModel? SelectedLabel
    {
        get => _selectedLabel;
        set { if (Set(ref _selectedLabel, value) && !_suppressSelectionRefresh) _ = _selectedLabel?.RefreshPreviewAsync(); }
    }

    // --- Wizard navigation ---
    private int _currentStep = 1;
    public int CurrentStep
    {
        get => _currentStep;
        private set
        {
            if (!Set(ref _currentStep, value)) return;
            OnPropertyChanged(nameof(NextLabel));
            OnPropertyChanged(nameof(IsStep1));
            OnPropertyChanged(nameof(IsStep2));
            OnPropertyChanged(nameof(IsStep3));
            OnPropertyChanged(nameof(IsStep4));
            OnPropertyChanged(nameof(ShowSidePreview));
            RefreshSteps();
            _selectedStep = Steps[value - 1];                 // keep the rail selection in step, no re-entry
            OnPropertyChanged(nameof(SelectedStep));
            RefreshSummaries();
            RaiseCanExecuteChanged();
            if (value == StepCount) _ = RefreshConfiguredPreviewsAsync();   // step 4 shows the real configured code
        }
    }

    public ObservableCollection<WizardStepViewModel> Steps { get; }

    // Two-way bound to the step rail (ListBox). Clicking a step navigates to it when allowed;
    // a disallowed click snaps the selection back to the current step.
    private WizardStepViewModel? _selectedStep;
    public WizardStepViewModel? SelectedStep
    {
        get => _selectedStep;
        set
        {
            if (!Set(ref _selectedStep, value) || value is null) return;
            if (CanGoTo(value.Number)) GoToStep(value.Number);
            else { _selectedStep = Steps[_currentStep - 1]; OnPropertyChanged(nameof(SelectedStep)); }
        }
    }

    // Step visibility, as plain bools (Avalonia binds IsVisible to a bool directly).
    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool IsStep3 => CurrentStep == 3;
    public bool IsStep4 => CurrentStep == 4;
    public bool ShowSidePreview => IsStep1 || IsStep4;   // the right-hand preview column (steps 1 & 4)
    public bool HasNoLabels => QueuedLabels.Count == 0;

    private static readonly string[] Titles = { "Choose labels", "Configure fields", "Code & printer", "Review & print" };
    // Next shows the following step's name; it's hidden on the last step, so clamp the index.
    public string NextLabel => $"Next · {Titles[Math.Min(CurrentStep, Titles.Length - 1)]}";

    private bool CanAdvance => CurrentStep < StepCount && (CurrentStep != 1 || QueuedLabels.Count > 0);

    private void Advance() { if (CanAdvance) CurrentStep++; }
    private bool CanGoTo(int n) => n is >= 1 and <= StepCount && (n == 1 || QueuedLabels.Count > 0);
    private void GoToStep(int n) { if (CanGoTo(n)) CurrentStep = n; }

    private static int ToStep(object? p) =>
        p is int i ? i : int.TryParse(p?.ToString(), out var n) ? n : 0;

    private void RefreshSteps() { foreach (var s in Steps) s.Refresh(CurrentStep); }

    // --- Security code settings ---
    private bool _isSequentialCode;
    public bool IsSequentialCode
    {
        get => _isSequentialCode;
        set { if (Set(ref _isSequentialCode, value)) { OnPropertyChanged(nameof(IsRandomCode)); OnCodeChanged(); } }
    }
    public bool IsRandomCode { get => !_isSequentialCode; set => IsSequentialCode = !value; }

    private string _prefix;
    public string Prefix { get => _prefix; set { if (Set(ref _prefix, value)) OnCodeChanged(); } }

    private int _length;
    public int Length { get => _length; set { if (Set(ref _length, value)) OnCodeChanged(); } }

    private long _sequentialStart;
    public long SequentialStart { get => _sequentialStart; set { if (Set(ref _sequentialStart, value)) OnCodeChanged(); } }

    // Random-mode character-class counts.
    private int _alphaNumericCount;
    public int AlphaNumericCount { get => _alphaNumericCount; set { if (Set(ref _alphaNumericCount, value)) OnCodeChanged(); } }

    private int _alphaCount;
    public int AlphaCount { get => _alphaCount; set { if (Set(ref _alphaCount, value)) OnCodeChanged(); } }

    private int _numericCount;
    public int NumericCount { get => _numericCount; set { if (Set(ref _numericCount, value)) OnCodeChanged(); } }

    /// <summary>A fresh sample code from the same generator the engine uses (no Labelary round-trip).</summary>
    public string CodeSample
    {
        get
        {
            var gen = new SecurityCodeGenerator
            {
                Mode = IsSequentialCode ? CodeMode.Sequential : CodeMode.Random,
                Prefix = Prefix ?? "",
                Length = Math.Max(1, Length),
                SequentialStart = SequentialStart,
                AlphaNumericCount = Math.Max(0, AlphaNumericCount),
                AlphaCount = Math.Max(0, AlphaCount),
                NumericCount = Math.Max(0, NumericCount),
            };
            return gen.Next();
        }
    }

    private void OnCodeChanged()
    {
        OnPropertyChanged(nameof(CodeSample));
        RefreshSummaries();
    }

    // --- Printer settings ---
    private bool _useInstalledPrinter;
    public bool IsInstalledPrinter
    {
        get => _useInstalledPrinter;
        set { if (Set(ref _useInstalledPrinter, value)) { OnPropertyChanged(nameof(IsNetworkPrinter)); OnPrinterChanged(); } }
    }
    public bool IsNetworkPrinter { get => !_useInstalledPrinter; set => IsInstalledPrinter = !value; }

    private string _networkAddress;
    public string NetworkAddress { get => _networkAddress; set { if (Set(ref _networkAddress, value)) OnPrinterChanged(); } }

    /// <summary>Printers the OS has installed, for the "Installed printer" dropdown.</summary>
    public ObservableCollection<string> InstalledPrinters { get; } = new();

    private string? _selectedPrinter;
    public string? SelectedPrinter { get => _selectedPrinter; set { if (Set(ref _selectedPrinter, value)) OnPrinterChanged(); } }

    public bool HasPrinterTarget =>
        IsNetworkPrinter ? !string.IsNullOrWhiteSpace(NetworkAddress) : !string.IsNullOrWhiteSpace(SelectedPrinter);

    private void OnPrinterChanged()
    {
        OnPropertyChanged(nameof(HasPrinterTarget));
        RefreshSummaries();
        RaiseCanExecuteChanged();
    }

    // Re-enumerate the OS printers, preserving the current/saved selection.
    private void LoadPrinters()
    {
        var keep = _selectedPrinter;
        InstalledPrinters.Clear();
        foreach (var name in ZebraPrinter.ListInstalledPrinters())
            InstalledPrinters.Add(name);
        if (!string.IsNullOrWhiteSpace(keep) && !InstalledPrinters.Contains(keep))
            InstalledPrinters.Insert(0, keep);   // keep a saved printer that isn't enumerated right now
        SelectedPrinter = string.IsNullOrWhiteSpace(keep) ? null : keep;
    }

    // --- Batch ---
    private int _sets;
    public int Sets { get => _sets; set { if (Set(ref _sets, value)) { RefreshSummaries(); RaiseCanExecuteChanged(); } } }

    // --- Review summaries (step 4) ---
    public int TotalLabels => QueuedLabels.Count * Math.Max(0, Sets);
    public string RunSummary => $"{TotalLabels} label{(TotalLabels == 1 ? "" : "s")} will print";
    public string PrintButtonLabel => $"Print {TotalLabels} label{(TotalLabels == 1 ? "" : "s")}";
    public string RunDetail => $"{Sets} set{(Sets == 1 ? "" : "s")} × {QueuedLabels.Count} label{(QueuedLabels.Count == 1 ? "" : "s")}";
    public string LabelsSummary => QueuedLabels.Count == 0 ? "—" : string.Join(" · ", QueuedLabels.Select(q => q.Name));
    public string CodeSummary
    {
        get
        {
            var prefix = string.IsNullOrEmpty(Prefix) ? "no prefix" : $"prefix “{Prefix}”";
            if (IsSequentialCode)
                return $"Sequential · {Math.Max(1, Length)} digits · start {SequentialStart} · {prefix}";

            var parts = new List<string>();
            if (AlphaNumericCount > 0) parts.Add($"{AlphaNumericCount} alphanumeric");
            if (AlphaCount > 0) parts.Add($"{AlphaCount} alpha");
            if (NumericCount > 0) parts.Add($"{NumericCount} numeric");
            var composition = parts.Count > 0 ? string.Join(" + ", parts) : "empty";
            return $"Random · {composition} · {prefix}";
        }
    }
    public string PrinterSummary =>
        IsNetworkPrinter
            ? $"Network · {(string.IsNullOrWhiteSpace(NetworkAddress) ? "not set" : NetworkAddress)}"
            : $"Printer · {(string.IsNullOrWhiteSpace(SelectedPrinter) ? "not set" : SelectedPrinter)}";

    public string FieldsSummary
    {
        get
        {
            int coded = 0, stat = 0, hid = 0;
            foreach (var q in QueuedLabels)
                foreach (var f in q.Fields)
                {
                    if (!f.IsConfigurable) continue;
                    switch (f.SelectedBehavior)
                    {
                        case FieldBehavior.SecurityCode: coded++; break;
                        case FieldBehavior.StaticText: stat++; break;
                        case FieldBehavior.Hide: hid++; break;
                        // Show (icons) is visible content, not coded/static/hidden — left untallied.
                    }
                }
            return $"{coded} coded · {stat} static · {hid} hidden";
        }
    }

    private void RefreshSummaries()
    {
        OnPropertyChanged(nameof(TotalLabels));
        OnPropertyChanged(nameof(RunSummary));
        OnPropertyChanged(nameof(PrintButtonLabel));
        OnPropertyChanged(nameof(RunDetail));
        OnPropertyChanged(nameof(LabelsSummary));
        OnPropertyChanged(nameof(CodeSummary));
        OnPropertyChanged(nameof(PrinterSummary));
        OnPropertyChanged(nameof(FieldsSummary));
        OnPropertyChanged(nameof(HasNoLabels));
    }

    // --- Server (for the load dialog) ---
    private string _serverAddress;
    public string ServerAddress { get => _serverAddress; set => Set(ref _serverAddress, value); }

    private string _username;
    public string Username { get => _username; set => Set(ref _username, value); }

    private string _status = "Ready.";
    public string Status { get => _status; private set => Set(ref _status, value); }

    public IRelayCommand RemoveLabelCommand { get; }
    public IAsyncRelayCommand RefreshPreviewCommand { get; }
    public IAsyncRelayCommand PrintCommand { get; }
    public IRelayCommand LoadFromServerCommand { get; }
    public IRelayCommand RefreshPrintersCommand { get; }
    public IRelayCommand NextCommand { get; }
    public IRelayCommand BackCommand { get; }
    public IRelayCommand GoToStepCommand { get; }

    private void RaiseCanExecuteChanged()
    {
        // Avalonia has no global CommandManager requery; nudge the commands whose CanExecute
        // depends on mutable state (step, label count, printer target).
        NextCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
        GoToStepCommand.NotifyCanExecuteChanged();
        PrintCommand.NotifyCanExecuteChanged();
        RemoveLabelCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Raised when the user asks to load labels; the view shows the server dialog.</summary>
    public event Action? LoadFromServerRequested;

    /// <summary>Set by the view: confirm a print run (returns true to proceed) and show an error.</summary>
    public Func<string, Task<bool>>? ConfirmAsync;
    public Func<string, Task>? ShowErrorAsync;

    public void AddServerLabels(IEnumerable<(string Name, string Content, DesignedLabel Label, List<FieldState> States)> labels)
    {
        foreach (var (name, content, label, states) in labels)
            QueuedLabels.Add(new QueuedLabelViewModel(name, content, label, states, OnFieldChanged) { Dpi = Dpi });

        if (SelectedLabel is null && QueuedLabels.Count > 0)
        {
            _suppressSelectionRefresh = true;   // the bulk pass below renders every preview
            SelectedLabel = QueuedLabels[0];
            _suppressSelectionRefresh = false;
        }
        RefreshSummaries();
        RaiseCanExecuteChanged();
        _ = RefreshAllPreviewsAsync();   // populate step-1 thumbnails and the gallery
        Save();
    }

    /// <summary>Rebuilds the queue from the labels saved last session (raw JSON + per-field config).</summary>
    private void RestoreLabels()
    {
        foreach (var saved in _settings.RecentLabels)
        {
            try
            {
                var label = DesignedLabel.Parse(saved.Content);
                var states = FieldStateFactory.ForLabel(label);
                foreach (var st in states)                       // re-apply remembered choices onto fresh defaults
                {
                    var sf = saved.Fields.FirstOrDefault(f => f.Key == st.Key);
                    if (sf is not null && st.IsConfigurable)
                    {
                        st.Behavior = sf.Behavior;
                        st.StaticText = sf.StaticText ?? "";
                    }
                }
                QueuedLabels.Add(new QueuedLabelViewModel(saved.Name, saved.Content, label, states, OnFieldChanged) { Dpi = Dpi });
            }
            catch { /* skip a label whose saved JSON no longer parses */ }
        }
        if (QueuedLabels.Count > 0)
        {
            _suppressSelectionRefresh = true;   // the bulk pass below renders every preview
            SelectedLabel = QueuedLabels[0];
            _suppressSelectionRefresh = false;
        }
        RefreshSummaries();
        RaiseCanExecuteChanged();
        _ = RefreshAllPreviewsAsync();
    }

    private CancellationTokenSource? _previewDebounce;

    private void OnFieldChanged()
    {
        RefreshSummaries();                 // cheap, immediate
        SchedulePreviewRefresh();           // debounced: save + re-render once changes settle
    }

    // Coalesce rapid field edits (typing static text, toggling behaviors) into a single
    // save + Labelary call ~400 ms after the last change, so previews follow edits live
    // without tripping Labelary's rate limit.
    private void SchedulePreviewRefresh()
    {
        _previewDebounce?.Cancel();
        _previewDebounce = new CancellationTokenSource();
        var token = _previewDebounce.Token;
        _ = RunPreviewRefreshAsync(token);
    }

    private async Task RunPreviewRefreshAsync(CancellationToken token)
    {
        try { await Task.Delay(400, token); }
        catch (TaskCanceledException) { return; }
        if (token.IsCancellationRequested) return;

        Save();   // persist the settled field configuration
        if (SelectedLabel is not null) await SelectedLabel.RefreshPreviewAsync();
    }

    private void RemoveLabel(QueuedLabelViewModel? target)
    {
        target ??= SelectedLabel;
        if (target is null) return;
        var idx = QueuedLabels.IndexOf(target);
        QueuedLabels.Remove(target);
        if (ReferenceEquals(target, SelectedLabel))
            SelectedLabel = QueuedLabels.Count > 0 ? QueuedLabels[Math.Min(idx, QueuedLabels.Count - 1)] : null;
        RefreshSummaries();
        RaiseCanExecuteChanged();
        Save();   // persist the updated set
    }

    private Task RefreshPreviewAsync() => SelectedLabel?.RefreshPreviewAsync() ?? Task.CompletedTask;

    private async Task RefreshAllPreviewsAsync()
    {
        foreach (var q in QueuedLabels)
        {
            await q.RefreshFullPreviewAsync();   // step-1 thumbnails + full-label design preview
            await q.RefreshPreviewAsync();       // step-2 configured preview (M4K placeholder code)
        }
    }

    // Step 4 only: re-render each label with a sample of the actual configured security code.
    // One sample for the whole pass, so every label shows the same code (as in a real set).
    private async Task RefreshConfiguredPreviewsAsync()
    {
        var code = CodeSample;
        foreach (var q in QueuedLabels)
            await q.RefreshConfiguredPreviewAsync(code);
    }

    private async Task PrintAsync()
    {
        if (QueuedLabels.Count == 0) { Status = "No labels queued."; return; }
        if (Sets < 1) { Status = "Enter at least one set to print."; return; }

        if (ConfirmAsync is not null &&
            !await ConfirmAsync($"Print {Sets} set(s) of {QueuedLabels.Count} label(s)?"))
            return;

        var gen = new SecurityCodeGenerator
        {
            Mode = IsSequentialCode ? CodeMode.Sequential : CodeMode.Random,
            Prefix = Prefix,
            Length = Length,
            SequentialStart = SequentialStart,
            AlphaNumericCount = Math.Max(0, AlphaNumericCount),
            AlphaCount = Math.Max(0, AlphaCount),
            NumericCount = Math.Max(0, NumericCount)
        };

        var queued = QueuedLabels
            .Select(q => new QueuedLabel { Label = q.Label, Fields = q.FieldStates, Name = q.Name })
            .ToList();

        BatchResult result;
        try { result = BatchBuilder.Build(queued, Sets, gen, Dpi); }
        catch (Exception ex) { Status = "Render failed: " + ex.Message; return; }

        try
        {
            Status = "Sending to printer…";
            if (IsNetworkPrinter) await Task.Run(() => ZebraPrinter.SendTcp(NetworkAddress, result.Zpl));
            else await Task.Run(() => ZebraPrinter.SendToPrinter(SelectedPrinter!, result.Zpl));

            SequentialStart = gen.SequentialStart;   // persist the advanced sequential counter
            Save();

            var note = result.SkippedFieldTypes.Count > 0
                ? $" (skipped: {string.Join(", ", result.SkippedFieldTypes)})" : "";
            Status = $"Printed {Sets} set(s) × {QueuedLabels.Count} label(s){note}.";
        }
        catch (Exception ex)
        {
            Status = "Print failed: " + ex.Message;
            if (ShowErrorAsync is not null) await ShowErrorAsync(ex.Message);
        }
    }

    public void Save()
    {
        _settings.RecentLabels = QueuedLabels.Select(q => new SavedLabel
        {
            Name = q.Name,
            Content = q.Content,
            Fields = q.Fields.Select(f => new SavedField
            {
                Key = f.Model.Key,
                Behavior = f.Model.Behavior,
                StaticText = f.Model.StaticText
            }).ToList()
        }).ToList();

        _settings.ServerAddress = ServerAddress;
        _settings.Username = Username;
        _settings.SequentialCode = IsSequentialCode;
        _settings.CodePrefix = Prefix;
        _settings.CodeLength = Length;
        _settings.SequentialStart = SequentialStart;
        _settings.CodeAlphaNumericCount = AlphaNumericCount;
        _settings.CodeAlphaCount = AlphaCount;
        _settings.CodeNumericCount = NumericCount;
        _settings.UseInstalledPrinter = IsInstalledPrinter;
        _settings.NetworkAddress = NetworkAddress;
        _settings.PrinterName = SelectedPrinter ?? "";
        _settings.Sets = Sets;
        _settings.Save();
    }
}
